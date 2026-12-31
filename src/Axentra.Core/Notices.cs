using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;

namespace Axentra.Core;

/// <param name="App">Identificador del programa en Windows.</param>
/// <param name="Launch">Lo que pide el programa que se le diga al pulsarlo.</param>
/// <param name="IsLink"><paramref name="Launch"/> es una dirección para abrir.</param>
public sealed record Notice(long Id, string App, string AppName, string Title, string Text, DateTime At, string Tag, string Group, string Launch, bool IsLink)
{
    /// <summary>El número de los avisos de Axentra, que Windows no conoce.</summary>
    public const long Own = 0;
}

/// <summary>Lo que ya se ha quitado o visto desde Axentra.</summary>
public sealed class NoticeNotes
{
    public List<long> Hidden { get; set; } = [];
    public DateTime Seen { get; set; }
    /// <summary>Cuándo se usó por última vez cada programa que tenía notificaciones.</summary>
    public Dictionary<string, DateTime> Opened { get; set; } = [];
}

/// <summary>Las notificaciones sin ver de cada programa del dock.</summary>
public static class NoticeCounts
{
    /// <summary>El mismo nombre que da el dock al programa que la ha mandado.</summary>
    /// <param name="linkOf">El acceso del menú Inicio que lleva ese identificador: sin él, Windows no deja mandar notificaciones a un programa de escritorio.</param>
    public static string KeyOf(string app, Func<string, LinkInfo?> linkOf) =>
        (DockApps.FamilyOf(app) ?? (!DockApps.IsWebApp(app) && linkOf(app) is { } link ? DockApps.KeyOf(link) : app)).ToLowerInvariant();

    /// <param name="seen">Hasta cuándo se han visto todas, en el panel de notificaciones.</param>
    public static Dictionary<string, int> Count(IEnumerable<(string Key, DateTime At)> notices, DateTime seen, IReadOnlyDictionary<string, DateTime> opened) =>
        notices.Where(n => n.At > seen && (!opened.TryGetValue(n.Key, out var used) || n.At > used)).GroupBy(n => n.Key).ToDictionary(g => g.Key, g => g.Count());
}

/// <summary>
/// Las notificaciones pendientes de todos los programas. Windows no se las da a un programa de escritorio, pero las guarda en un archivo de la persona:
/// se lee sin escribir nada en él. Para quitarlas se usa la función de Windows.
/// </summary>
public static class Notices
{
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out nint database, int how, nint system);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close_v2(nint database);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_busy_timeout(nint database, int milliseconds);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_prepare_v2(nint database, [MarshalAs(UnmanagedType.LPUTF8Str)] string question, int length, out nint query, nint rest);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_step(nint query);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_finalize(nint query);
    [DllImport("winsqlite3.dll")] private static extern long sqlite3_column_int64(nint query, int column);
    [DllImport("winsqlite3.dll")] private static extern nint sqlite3_column_blob(nint query, int column);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_column_bytes(nint query, int column);

    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications");
    private static string Database => Path.Combine(Folder, "wpndatabase.db");

    /// <summary>Cambia cuando llega o se quita alguna: así no se vuelven a leer todas sin necesidad.</summary>
    public static (long, long) Stamp => Ask("SELECT count(*), coalesce(max(Id), 0) FROM Notification WHERE Type = 'toast'", query => (sqlite3_column_int64(query, 0), sqlite3_column_int64(query, 1)))?.FirstOrDefault() ?? default;

    /// <summary>Las más nuevas primero. null si este Windows no deja leerlas.</summary>
    public static IReadOnlyList<Notice>? Read()
    {
        const string question = """
            SELECT n.Id, h.PrimaryId, n.Payload, n.Tag, n."Group", n.ArrivalTime, n.ExpiryTime
            FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId
            WHERE n.Type = 'toast' ORDER BY n.ArrivalTime DESC LIMIT 60
            """;
        var now = DateTime.UtcNow.ToFileTimeUtc();
        return Ask<Notice?>(question, query =>
        {
            var (arrival, expiry) = (sqlite3_column_int64(query, 5), sqlite3_column_int64(query, 6));
            if (arrival <= 0 || expiry > 0 && expiry < now || Parse(Text(query, 2)) is not { } said) return null;
            var app = Text(query, 1);
            return new(sqlite3_column_int64(query, 0), app, NameOf(app), said.Title, said.Text, DateTime.FromFileTimeUtc(arrival).ToLocalTime(), Text(query, 3), Text(query, 4), said.Launch, said.IsLink);
        })?.OfType<Notice>().ToList();
    }

    // null si el archivo no está o no se deja leer.
    private static List<T>? Ask<T>(string question, Func<nint, T> read)
    {
        const int readOnly = 1, row = 100, done = 101;
        nint database = 0, query = 0;
        try
        {
            if (!File.Exists(Database) || sqlite3_open_v2(Database, out database, readOnly, 0) != 0) return null;
            sqlite3_busy_timeout(database, 500);
            if (sqlite3_prepare_v2(database, question, -1, out query, 0) != 0) return null;
            var found = new List<T>();
            int step;
            while ((step = sqlite3_step(query)) == row) found.Add(read(query));
            return step == done ? found : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { return null; }
        finally
        {
            if (query != 0) sqlite3_finalize(query);
            if (database != 0) sqlite3_close_v2(database);
        }
    }

    private static string Text(nint query, int column) => sqlite3_column_blob(query, column) is not 0 and var start ? Marshal.PtrToStringUTF8(start, sqlite3_column_bytes(query, column)) : "";

    /// <summary>Lo que se lee en la notificación. null si no dice nada.</summary>
    public static (string Title, string Text, string Launch, bool IsLink)? Parse(string payload)
    {
        try
        {
            var toast = XDocument.Parse(payload.Trim('\0', '\uFEFF', ' ')).Root;
            if (toast is null) return null;
            var binding = toast.Descendants("binding").FirstOrDefault();
            var lines = (binding?.Descendants("text") ?? []).Where(t => (string?)t.Attribute("placement") != "attribution").Select(t => t.Value.Trim())
                .Where(t => t.Length > 0 && !t.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)).ToList();
            if (lines.Count == 0) return null;
            return (lines[0], string.Join("\n", lines.Skip(1)), (string?)toast.Attribute("launch") ?? "", (string?)toast.Attribute("activationType") == "protocol");
        }
        catch (XmlException) { return null; }
    }

    /// <summary>Todos los programas que pueden mandar notificaciones.</summary>
    public static IReadOnlyList<string> Apps() => Ask("SELECT DISTINCT PrimaryId FROM NotificationHandler", query => Text(query, 0)) ?? [];

    /// <summary>Los que han mandado una llamada o una alarma, entre las que hay ahora.</summary>
    public static IReadOnlyList<string> Calls() => Ask("""
        SELECT DISTINCT h.PrimaryId FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId
        WHERE n.Type = 'toast' AND (CAST(n.Payload AS TEXT) LIKE '%scenario="incomingCall"%' OR CAST(n.Payload AS TEXT) LIKE '%scenario="alarm"%')
        """, query => Text(query, 0)) ?? [];

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string type, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int what, out int value, int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out ScreenRect area);

    /// <summary>Windows está enseñando la suya: dos iguales estorbarían.</summary>
    public static bool IsWindowsShowing()
    {
        const int cloaked = 14;
        for (nint window = 0; (window = FindWindowExW(0, window, "Windows.UI.Core.CoreWindow", null)) != 0;)
        {
            if (!IsWindowVisible(window) || DwmGetWindowAttribute(window, cloaked, out var hidden, 4) != 0 || hidden != 0 || !GetWindowRect(window, out var area) || area.Height is < 40 or > 700 || area.Width > 700) continue;
            GetWindowThreadProcessId(window, out var process);
            try { using var owner = Process.GetProcessById(process); if (owner.ProcessName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase)) return true; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        }
        return false;
    }

    private static readonly Dictionary<string, string> Names = [];

    private static string NameOf(string app)
    {
        lock (Names)
            return Names.TryGetValue(app, out var name) ? name : Names[app] = StoreApps.NameOf(app)
                ?? Registered(app, "DisplayName") ?? "Windows";
    }

    /// <summary>La imagen que registró el programa para sus notificaciones, si tiene una propia.</summary>
    public static string? PictureOf(string app) => Registered(app, "IconUri") is { } file && File.Exists(file) ? file : null;

    private static string? Registered(string app, string value)
    {
        var registry = new WindowsRegistryStore();
        foreach (var hive in new[] { Hive.User, Hive.Machine })
            if (registry.Get(hive, $@"Software\Classes\AppUserModelId\{app}", value) is string { Length: > 0 } text && text[0] != '@' && !text.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return Environment.ExpandEnvironmentVariables(text);
        return null;
    }

    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(in Guid folder, uint how, nint user, [MarshalAs(UnmanagedType.LPWStr)] out string? path);

    /// <summary>A los programas sin identificador propio Windows les pone su ruta, con la carpeta en clave: «{…}\Programa\programa.exe».</summary>
    public static string? FileOf(string app)
    {
        var end = app.IndexOf('\\');
        if (end < 0) return null;
        if (app[0] != '{') return Path.IsPathFullyQualified(app) ? app : null;
        try { return Guid.TryParse(app[..end], out var folder) && SHGetKnownFolderPath(folder, 0, 0, out var path) == 0 && path is not null ? path + app[end..] : null; }
        catch (DllNotFoundException) { return null; }
    }

    // Solo se nombra lo que se usa: lo demás guarda el sitio de cada función.
    [ComImport, Guid("7AB93C52-0E48-4750-BA9D-1A4113981847"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IManager
    {
        void Skip3(); void Skip4(); void Skip5();
        [PreserveSig] int GetHistory([MarshalAs(UnmanagedType.Interface)] out IHistory? history);
    }

    [ComImport, Guid("5CADDC63-01D3-4C97-986F-0533483FEE14"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IHistory
    {
        void Skip3(); void Skip4(); void Skip5(); void Skip6(); void Skip7();
        [PreserveSig] int Remove(nint tag, nint group, nint app);
        void Skip9(); void Skip10(); void Skip11();
        [PreserveSig] int Clear(nint app);
    }

    [ComImport, Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivator
    {
        [PreserveSig] int Activate([MarshalAs(UnmanagedType.LPWStr)] string app, [MarshalAs(UnmanagedType.LPWStr)] string arguments, nint answers, uint count);
    }

    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint type, in Guid wanted, [MarshalAs(UnmanagedType.Interface)] out IManager? manager);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out nint made);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid type, nint outer, uint context, in Guid wanted, [MarshalAs(UnmanagedType.Interface)] out IActivator? activator);
    [DllImport("ole32.dll")] private static extern int CoAllowSetForegroundWindow([MarshalAs(UnmanagedType.IUnknown)] object to, nint reserved);

    /// <summary>La quita también de Windows. Devuelve false si no se deja, como las que no llevan etiqueta.</summary>
    public static bool Remove(Notice notice) => notice.Tag.Length > 0 && WithHistory(history => With(notice.Tag, tag => With(notice.Group, group => With(notice.App, app => history.Remove(tag, group, app)))));

    /// <summary>Quita de Windows todas las de un programa.</summary>
    public static bool Clear(string app) => WithHistory(history => With(app, history.Clear));

    private static bool WithHistory(Func<IHistory, int> use)
    {
        try
        {
            IManager? manager = null;
            return With("Windows.UI.Notifications.ToastNotificationManager", type => RoGetActivationFactory(type, typeof(IManager).GUID, out manager)) == 0
                && manager is not null && manager.GetHistory(out var history) == 0 && history is not null && use(history) == 0;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    private static int With(string text, Func<nint, int> use)
    {
        if (WindowsCreateString(text, text.Length, out var made) is not 0 and var failed) return failed;
        try { return use(made); }
        finally { WindowsDeleteString(made); }
    }

    /// <summary>Hace lo mismo que al pulsarla en Windows: se lo dice al programa, o lo abre. Puede tardar.</summary>
    public static void Open(Notice notice)
    {
        const uint otherProcess = 4;
        if (notice.IsLink && Uri.TryCreate(notice.Launch, UriKind.Absolute, out _))
        {
            Process.Start(new ProcessStartInfo(notice.Launch) { UseShellExecute = true })?.Dispose();
            return;
        }
        try
        {
            if (StoreApps.ActivatorOf(notice.App) is { } type && CoCreateInstance(type, 0, otherProcess, typeof(IActivator).GUID, out var activator) == 0 && activator is not null)
            {
                CoAllowSetForegroundWindow(activator, 0);
                if (activator.Activate(notice.App, notice.Launch, 0, 0) == 0) return;
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        if (StoreApps.Start(notice.App, notice.Launch) || StoreApps.NameOf(notice.App) is null) return;
        Process.Start(new ProcessStartInfo("explorer.exe", StoreApps.Prefix + notice.App))?.Dispose();
    }
}
