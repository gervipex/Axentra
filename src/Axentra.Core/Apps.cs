using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Axentra.Core;

/// <summary>Distingue las apps de verdad de los accesos rotos y de lo que los programas dejan alrededor. Solo mira; no borra nada.</summary>
public static partial class Apps
{
    private const int StillThere = 122; // ERROR_INSUFFICIENT_BUFFER: hay paquetes y no caben en un hueco de cero

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, nint names, ref uint length, nint buffer);

    private static readonly ConcurrentDictionary<(string Path, DateTime Written), string> Targets = new();

    /// <summary>Programa que abre un acceso directo. Se recuerda mientras el acceso no cambie.</summary>
    public static string TargetOf(string path) => path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
        ? Targets.GetOrAdd((path, File.GetLastWriteTimeUtc(path)), key => ShellLink.Resolve(key.Path)) : path;

    /// <summary>La app se ha desinstalado. En la duda, por ejemplo si su disco está desconectado, se da por buena.</summary>
    public static bool IsGone(string path)
    {
        if (path.StartsWith(StoreApps.Prefix, StringComparison.OrdinalIgnoreCase)) return IsPackageGone(PackageFamily.Of(path)!);
        return IsMissing(path) || TargetOf(path) is var target && target != path && IsMissing(target);
    }

    private static bool IsPackageGone(string family)
    {
        uint count = 0, length = 0;
        try { return GetPackagesByPackageFamily(family, ref count, 0, ref length, 0) == 0 && count == 0; }
        catch (EntryPointNotFoundException) { return false; }
    }

    private static bool IsMissing(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || Path.Exists(path)) return false;
        // Windows a veces devuelve la otra carpeta de programas.
        if (Path.Exists(path.Replace(@"\Program Files (x86)\", @"\Program Files\", StringComparison.OrdinalIgnoreCase))) return false;
        return Path.GetPathRoot(path) is { Length: > 0 } root && Directory.Exists(root);
    }

    private static string TaskbarFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    /// <summary>
    /// Al desanclar una app de la barra, Windows borra el acceso que el dock copió de ahí aunque la app siga instalada.
    /// Devuelve el del menú Inicio, que dura lo mismo que la app; o la misma ruta si no viene de la barra o no hay otro.
    /// </summary>
    public static string Settle(string path, IReadOnlyList<LaunchItem> menu) =>
        path.StartsWith(TaskbarFolder, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path) is var name &&
        menu.FirstOrDefault(i => Path.GetFileName(i.Path).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } same ? same.Path : path;

    [GeneratedRegex(@"\b(uninstall(er)?|desinstala(r|dor)|read ?me|l[ée]eme|help|ayuda|manual|user'?s? guide|gu[ií]a de(l)? usuario|documentation|documentaci[oó]n|licen[sc]e|licencia|release notes|notas de la versi[oó]n|changelog|what'?s new|novedades|web ?site|sitio web|p[aá]gina web|home ?page|faqs?|samples?|ejemplos|command prompt|s[ií]mbolo del sistema|administrative tools|herramientas administrativas|windows tools|herramientas de windows|control panel|panel de control|registry editor|editor del registro|crash report\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Extras();

    [GeneratedRegex(@"\\(Administrative Tools|Herramientas administrativas|Windows Administrative Tools|Herramientas administrativas de Windows|Windows Kits|Windows PowerShell|Windows System|Sistema de Windows|Accessibility|Accesibilidad|System Tools|Herramientas del sistema|Maintenance|Mantenimiento)\\", RegexOptions.IgnoreCase)]
    private static partial Regex SystemFolders();

    private static readonly HashSet<string> Documents = new([".txt", ".htm", ".html", ".pdf", ".chm", ".rtf", ".md", ".log", ".ini", ".doc", ".docx", ".msc", ".hlp", ".xml"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Los juegos de Steam y Epic se guardan como direcciones propias.</summary>
    public static bool IsGame(LaunchItem item) => item.Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && !IsWebPage(item.Path);

    // Muchos programas dejan junto al suyo el acceso a su página o a una de sus carpetas.
    private static readonly ConcurrentDictionary<(string Path, DateTime Written), bool> WebPages = new();

    private static bool IsWebPage(string path) => path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && WebPages.GetOrAdd((path, File.GetLastWriteTimeUtc(path)), key =>
    {
        try { return File.ReadLines(key.Path).Any(l => l.StartsWith("URL=http", StringComparison.OrdinalIgnoreCase)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    });

    // Las que vienen con Windows y no se eligen: Configuración, Tienda, Recortes, Paint… Outlook, Office, Xbox y Edge no están, que hay quien trabaja con ellas.
    [GeneratedRegex(@"^(windows\.|microsoftwindows\.|microsoftcorporationii\.(quickassist|winappruntime)|microsoft\.(windows|screensketch|paint|gethelp|getstarted|people|mspaint|sechealthui|ui\.|vclibs|bing|zune|yourphone|mixedreality|microsoft3dviewer|powerautomatedesktop|desktopappinstaller|storepurchaseapp|wallet|549981c3f5f10|devhome|winget))", RegexOptions.IgnoreCase)]
    private static partial Regex SystemPackages();

    private static readonly Dictionary<string, SystemApp> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["explorer"] = SystemApp.Explorer, ["notepad"] = SystemApp.Notepad, ["calc"] = SystemApp.Calculator, ["mspaint"] = SystemApp.Paint, ["snippingtool"] = SystemApp.Snipping,
        ["taskmgr"] = SystemApp.TaskManager, ["cmd"] = SystemApp.Terminal, ["powershell"] = SystemApp.Terminal,
        ["windows.immersivecontrolpanel"] = SystemApp.Settings, ["Microsoft.WindowsCalculator"] = SystemApp.Calculator, ["Microsoft.WindowsNotepad"] = SystemApp.Notepad,
        ["Microsoft.Windows.Photos"] = SystemApp.Photos, ["Microsoft.WindowsStore"] = SystemApp.Store, ["Microsoft.WindowsTerminal"] = SystemApp.Terminal,
        ["Microsoft.Paint"] = SystemApp.Paint, ["Microsoft.MSPaint"] = SystemApp.Paint, ["Microsoft.WindowsCamera"] = SystemApp.Camera, ["Microsoft.WindowsAlarms"] = SystemApp.Clock,
        ["Microsoft.ScreenSketch"] = SystemApp.Snipping,
    };

    /// <summary>Qué app de Windows abre; null si es de otro o no tiene dibujo propio.</summary>
    public static SystemApp? WindowsAppOf(string path)
    {
        string name;
        if (PackageFamily.Of(path) is { } family) name = family.Split('_')[0];
        else
        {
            // El acceso a una carpeta no es el Explorador, aunque lo abra él.
            var target = TargetOf(path);
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (Path.GetFileName(path).Equals("File Explorer.lnk", StringComparison.OrdinalIgnoreCase)) return SystemApp.Explorer;
            if (windows.Length == 0 || !target.StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase) || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            name = Path.GetFileNameWithoutExtension(target);
        }
        return Known.TryGetValue(name, out var app) ? app : null;
    }

    public static bool IsSettings(LaunchItem item) => PackageFamily.Of(item.Path)?.StartsWith("windows.immersivecontrolpanel_", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Viene con Windows: no la ha instalado la persona.</summary>
    public static bool IsSystem(LaunchItem item)
    {
        if (PackageFamily.Of(item.Path) is { } family) return SystemPackages().IsMatch(family);
        if (SystemFolders().IsMatch(item.Path)) return true;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return windows.Length > 0 && TargetOf(item.Path).StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ayudas, licencias, páginas web y herramientas internas: están, pero no son lo que se busca al abrir el lanzador.</summary>
    public static bool IsExtra(LaunchItem item) =>
        Extras().IsMatch(item.Name) || SystemFolders().IsMatch(item.Path) || Documents.Contains(Path.GetExtension(TargetOf(item.Path))) || IsWebPage(TargetOf(item.Path)) || TargetOf(item.Path) is var target && target != item.Path && Directory.Exists(target);

    // Piezas que casi nadie abre a mano aunque no tengan al lado el programa principal.
    [GeneratedRegex(@"\b(distiller|telemetry|telemetr[ií]a|(database|spreadsheet) compare|language preferences|preferencias de idioma|recording manager|upload center|safe mode|modo seguro|updater|auto ?update|software update|actualizador|(check for|buscar) (updates|actualizaciones)|update (assistant|manager|center|service)|(?<!data |file |photo |partition )recovery|recuperaci[oó]n del sistema|rescue|bug report\w*|remove tool)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pieces();

    // Lo mismo por el nombre del programa que se abre: el acceso puede llamarse de cualquier manera.
    [GeneratedRegex(@"^(unins\w*|.*(updater?|updatecheck\w*|uninstall\w*|recovery|crash(report|handler|pad)\w*|bugreport\w*))(32|64|_x64|_x86)?\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PieceFiles();

    // Los usan muchas apps distintas para abrirse.
    [GeneratedRegex(@"^(.*_proxy|javaw?|pythonw?|cmd|powershell|pwsh|wscript|cscript|mshta|rundll32|msiexec|explorer|steam|update|electron|wsl|dosbox)\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Hosts();

    // Palabras de configuradores, actualizadores y reparadores. También las lleva alguna app de verdad: solo cuentan junto a otra del mismo programa.
    [GeneratedRegex(@"\b(settings|setup|config|configuration|configurator|configuraci[oó]n|configurador|preferences|preferencias|updates?|updater|actualizaci[oó]n|actualizador|install(er|ation)?|instalador|recovery|recuperaci[oó]n|restore|restaurar|backup|wizard|asistente|helper|utility|utilities|utilidades|about|acerca de|test|repair|reparar|reset|diagnostics?|diagn[oó]stico|troubleshoot\w*|support|soporte|register|activation|activaci[oó]n|feedback|debug\w*|profiler|console|consola|command line|module docs|error report\w*|benchmark)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ToolWords();

    /// <summary>
    /// De cada programa, lo que no es el programa: Acrobat Distiller junto a Acrobat, los comparadores de Office o el configurador de un juego.
    /// </summary>
    public static IReadOnlySet<LaunchItem> Tools(IReadOnlyList<LaunchItem> items)
    {
        // Son del mismo programa los que se abren desde la misma carpeta, y los que comparten carpeta propia en el menú Inicio.
        static string? FolderOf(string path) => path.LastIndexOf('\\') is > 0 and var end ? path[..end] : null;
        static bool IsShared(string folder) => folder.EndsWith(@"\Programs", StringComparison.OrdinalIgnoreCase) || folder.EndsWith(@"\Program Files", StringComparison.OrdinalIgnoreCase) || folder.EndsWith(@"\Program Files (x86)", StringComparison.OrdinalIgnoreCase);
        var families = items.Where(i => PackageFamily.Of(i.Path) is null)
            .SelectMany(i => new[] { FolderOf(TargetOf(i.Path)), FolderOf(i.Path) }.OfType<string>().Where(f => !IsShared(f)).Distinct(StringComparer.OrdinalIgnoreCase).Select(f => (Folder: f, Item: i)))
            .ToLookup(p => p.Folder, p => p.Item, StringComparer.OrdinalIgnoreCase);
        static string FileOf(string path) => path[(path.LastIndexOf('\\') + 1)..];
        // «Update.exe» abre de verdad muchas apps, como Discord: lo que cuenta es que el acceso se llame de otra forma.
        var tools = items.Where(i => Pieces().IsMatch(i.Name) || FileOf(TargetOf(i.Path)) is var file && !Hosts().IsMatch(file) && PieceFiles().IsMatch(file)).ToHashSet();
        foreach (var family in families)
        {
            var main = family.Where(i => !tools.Contains(i) && !IsExtra(i) && !ToolWords().IsMatch(i.Name)).ToList();
            foreach (var item in family)
                if (main.Any(m => m != item && (ToolWords().IsMatch(item.Name) || item.Name.StartsWith(m.Name + " ", StringComparison.OrdinalIgnoreCase)))) tools.Add(item);
        }
        // En la carpeta del fabricante hay varios programas: ahí solo sobran los que se llaman como herramientas.
        foreach (var maker in items.Where(i => PackageFamily.Of(i.Path) is null).ToLookup(i => MakerOf(TargetOf(i.Path)), StringComparer.OrdinalIgnoreCase))
        {
            if (maker.Key.Length == 0 || !maker.Any(i => !tools.Contains(i) && !IsExtra(i) && !ToolWords().IsMatch(i.Name))) continue;
            tools.UnionWith(maker.Where(i => ToolWords().IsMatch(i.Name)));
        }
        // Varios accesos al mismo programa: se queda el del nombre más corto.
        foreach (var same in items.Where(i => PackageFamily.Of(i.Path) is null && !tools.Contains(i) && !IsExtra(i))
            .GroupBy(i => (Target: TargetOf(i.Path).ToLowerInvariant(), Folder: FolderOf(i.Path)?.ToLowerInvariant())).Where(g => g.Count() > 1 && g.Key.Target.EndsWith(".exe", StringComparison.Ordinal) && !Hosts().IsMatch(FileOf(g.Key.Target))).ToList())
            tools.UnionWith(same.OrderBy(i => i.Name.Length).Skip(1));
        return tools;
    }

    // La carpeta propia dentro de las que comparten todos: «C:\Program Files\Adobe» o «…\AppData\Local\Programs\Editor». Vacío si está en otro sitio.
    private static string MakerOf(string target)
    {
        foreach (var shared in new[] { @"\Program Files\", @"\Program Files (x86)\", @"\AppData\Local\Programs\", @"\AppData\Local\", @"\AppData\Roaming\" })
        {
            var at = target.IndexOf(shared, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            var end = target.IndexOf('\\', at + shared.Length);
            return end < 0 || target[(at + shared.Length)..end] is "Microsoft" or "Common Files" ? "" : target[..end];
        }
        return "";
    }
}

/// <summary>Veces que se ha abierto cada app desde Axentra. No sale de este PC.</summary>
public sealed class AppUse
{
    public sealed record Entry(int Count, DateTime Last);
    public Dictionary<string, Entry> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void Add(string path, DateTime now)
    {
        var key = KeyOf(path);
        Apps[key] = new((Apps.GetValueOrDefault(key)?.Count ?? 0) + 1, now);
    }

    /// <summary>La misma app tiene el mismo nombre en el menú Inicio, en la barra y en el dock.</summary>
    public static string KeyOf(string path) => path.StartsWith(StoreApps.Prefix, StringComparison.OrdinalIgnoreCase)
        ? path[StoreApps.Prefix.Length..].ToLowerInvariant() : path[(path.LastIndexOf('\\') + 1)..].ToLowerInvariant();
}

/// <summary>Cuánto se usa cada app: lo que ya cuenta Windows para el menú Inicio, que solo se lee, y lo abierto desde Axentra.</summary>
public sealed class AppRanking
{
    private const string Root = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";
    private readonly Dictionary<string, double> _windows = new(StringComparer.OrdinalIgnoreCase), _axentra = new(StringComparer.OrdinalIgnoreCase);

    public AppRanking(IRegistryStore registry, AppUse own, DateTime now)
    {
        foreach (var group in registry.SubKeys(Hive.User, Root))
            foreach (var name in registry.ValueNames(Hive.User, $@"{Root}\{group}\Count"))
            {
                if (registry.Get(Hive.User, $@"{Root}\{group}\Count", name) is not byte[] { Length: >= 68 } data) continue;
                var (count, last) = (BitConverter.ToInt32(data, 4), BitConverter.ToInt64(data, 60));
                if (count <= 0 || last <= 0 || last > now.ToFileTimeUtc() + TimeSpan.TicksPerDay) continue;
                var key = Tail(Turn(name));
                _windows[key] = Math.Max(_windows.GetValueOrDefault(key), Score(count, DateTime.FromFileTimeUtc(last), now));
            }
        foreach (var (key, use) in own.Apps) _axentra[key] = Score(use.Count, use.Last, now);
    }

    /// <summary>0 si no se usa. Lo que se dejó de usar pierde la mitad de su peso cada mes.</summary>
    public double Of(LaunchItem item)
    {
        var target = Apps.TargetOf(item.Path);
        var exe = target != item.Path ? _windows.Where(w => w.Key.Contains('\\') && target.EndsWith(w.Key, StringComparison.OrdinalIgnoreCase)).Select(w => w.Value).DefaultIfEmpty().Max() : 0;
        var key = AppUse.KeyOf(item.Path);
        return Math.Max(exe, _windows.GetValueOrDefault(key)) + _axentra.GetValueOrDefault(key);
    }

    private static double Score(int count, DateTime last, DateTime now) => (now - last).TotalDays is var days && days > 120 ? 0 : count * Math.Pow(0.5, Math.Max(0, days) / 30);

    // Windows guarda los nombres con las letras corridas trece puestos.
    private static string Turn(string text) => string.Concat(text.Select(c =>
        c is >= 'a' and <= 'z' ? (char)('a' + (c - 'a' + 13) % 26) : c is >= 'A' and <= 'Z' ? (char)('A' + (c - 'A' + 13) % 26) : c));

    // Los accesos directos se guardan por su nombre; los programas, por su ruta sin la carpeta conocida ({6D80…}\Google\…\chrome.exe).
    private static string Tail(string name)
    {
        if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return AppUse.KeyOf(name);
        return name.StartsWith('{') && name.IndexOf('}') is > 0 and var end ? name[(end + 1)..] : name;
    }
}

public enum SystemApp { Explorer, Settings, Calculator, Notepad, Photos, Store, Terminal, Paint, Camera, Clock, Snipping, TaskManager }
