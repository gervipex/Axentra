using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Axentra.Core;

/// <param name="WindowsName">El que tiene puesto en Windows, si tiene.</param>
public sealed record VirtualDesktop(Guid Id, string WindowsName = "");

/// <summary>
/// Los escritorios de Windows. Para saber en cuál está cada ventana se usa lo que Windows ofrece a los programas; para crearlos, quitarlos y pasar de uno a otro,
/// sus propias teclas. La lista se lee de donde la guarda Windows, y ahí nunca se escribe.
/// </summary>
public static class VirtualDesktops
{
    [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")] private class ManagerObject;

    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint window, [MarshalAs(UnmanagedType.Bool)] out bool isHere);
        [PreserveSig] int GetWindowDesktopId(nint window, out Guid desktop);
        [PreserveSig] int MoveWindowToDesktop(nint window, in Guid desktop);
    }

    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int how);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);

    private const string Place = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
    private const byte Windows = 0x5B, Control = 0xA2, Left = 0x25, Right = 0x27, D = 0x44, F4 = 0x73;

    private static T Ask<T>(Func<IManager, T> ask, T otherwise)
    {
        try { return ask((IManager)new ManagerObject()); }
        catch (Exception e) when (e is COMException or InvalidCastException or PlatformNotSupportedException) { return otherwise; }
    }

    /// <summary>En cuál está; vacío si Windows no lo dice.</summary>
    public static Guid Of(nint window) => Ask(m => m.GetWindowDesktopId(window, out var id) == 0 ? id : default, default);

    /// <summary>Está en un escritorio que no es el que se ve.</summary>
    public static bool IsElsewhere(nint window) => Ask(m => m.IsWindowOnCurrentVirtualDesktop(window, out var isHere) == 0 && !isHere && m.GetWindowDesktopId(window, out var id) == 0 && id != Guid.Empty, false);

    /// <summary>Los identificadores van seguidos, de 16 en 16 bytes.</summary>
    public static IReadOnlyList<Guid> Split(byte[]? saved) => saved is null ? [] : [.. Enumerable.Range(0, saved.Length / 16).Select(i => new Guid(saved.AsSpan(i * 16, 16))).Where(g => g != Guid.Empty)];

    /// <summary>En el orden de Windows. Con uno solo que nunca se ha tocado puede no haber nada apuntado: queda uno, sin identificador.</summary>
    public static IReadOnlyList<VirtualDesktop> All()
    {
        var ids = Split(Read("VirtualDesktops", "VirtualDesktopIDs") as byte[]);
        if (ids.Count == 0) return [new(Guid.Empty)];
        return [.. ids.Select(id => new VirtualDesktop(id, Read($@"VirtualDesktops\Desktops\{id:B}", "Name") as string ?? ""))];
    }

    /// <summary>El que se ve.</summary>
    public static Guid Current
    {
        get
        {
            // Windows 11 lo apunta en un sitio, y Windows 10 en el de cada sesión.
            var saved = Read("VirtualDesktops", "CurrentVirtualDesktop") as byte[] ?? Read($@"SessionInfo\{Session.Value}\VirtualDesktops", "CurrentVirtualDesktop") as byte[];
            return Split(saved) is [var id, ..] ? id : All()[0].Id;
        }
    }

    private static readonly Lazy<int> Session = new(() => { using var own = System.Diagnostics.Process.GetCurrentProcess(); return own.SessionId; });

    private static object? Read(string key, string name)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var place = Registry.CurrentUser.OpenSubKey($@"{Place}\{key}");
        return place?.GetValue(name);
    }

    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetStyle(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetStyle(nint window, int index, nint value);

    private static bool Wait(Func<bool> isDone, int most = 1500)
    {
        for (var start = Environment.TickCount64; Environment.TickCount64 - start < most; Thread.Sleep(15)) if (isDone()) return true;
        return isDone();
    }

    /// <summary>Pasa a ese, de uno en uno. Se llama fuera del hilo de la ventana.</summary>
    public static bool GoTo(Guid id)
    {
        const int tries = 4, soon = 500;
        for (var (steps, failed) = (All().Count, 0); steps >= 0; steps--)
        {
            var (all, now) = (All().Select(d => d.Id).ToList(), Current);
            if (now == id) return true;
            var (from, to) = (all.IndexOf(now), all.IndexOf(id));
            if (from < 0 || to < 0) return false;
            Step(to > from);
            if (Wait(() => Current != now, soon)) continue;
            // Mientras enseña uno recién hecho, Windows no atiende: se insiste.
            if (++failed >= tries) return false;
            steps++;
        }
        return Current == id;
    }

    /// <summary>Al de al lado.</summary>
    public static void Step(bool isRight) => KeySender.Press(Windows, Control, isRight ? Right : Left);

    /// <summary>Crea uno al final y vuelve al que se estaba viendo.</summary>
    /// <returns>El nuevo, o vacío si Windows no lo ha creado.</returns>
    public static Guid Create()
    {
        var (before, now) = (All().Select(d => d.Id).ToHashSet(), Current);
        KeySender.Press(Windows, Control, D);
        Guid made = default;
        // Con uno solo sin apuntar, al crear el segundo aparecen los dos: el nuevo es el último.
        if (!Wait(() => (made = All() is { Count: > 1 } all && all.LastOrDefault(d => !before.Contains(d.Id)) is { } found ? found.Id : default) != default)) return default;
        Wait(() => Current == made);
        const int settles = 300;
        Thread.Sleep(settles);
        GoTo(now != default ? now : All()[0].Id);
        return made;
    }

    /// <summary>Lo quita. Windows pasa sus ventanas al de al lado.</summary>
    public static bool Remove(Guid id)
    {
        if (All().Count < 2) return false;
        var now = Current;
        if (!GoTo(id)) return false;
        KeySender.Press(Windows, Control, F4);
        if (!Wait(() => All().All(d => d.Id != id))) return false;
        if (now != id) GoTo(now);
        return true;
    }

    /// <summary>
    /// Lleva una ventana a otro escritorio. Windows solo deja mover las propias: las de otros programas se esconden, se pasa al otro escritorio y se vuelven a enseñar,
    /// que es donde las pone Windows. Si no sale, se queda donde estaba.
    /// </summary>
    public static bool Move(nint window, Guid to)
    {
        if (Ask(m => m.MoveWindowToDesktop(window, to), -1) == 0) return true;
        // A las que tienen permiso de administrador solo las mueve Axentra si también lo tiene.
        if (!Shell.IsAdmin && OpenWindows.IsProtected(window)) { LastMove = "tiene permiso de administrador"; return false; }
        if (Games.IsGame(window)) { LastMove = "es un juego"; return false; }
        if (IsHungAppWindow(window)) { LastMove = "no responde"; return false; }
        var from = Current;
        LastMove = "";
        try
        {
            if (CarryInSight(window, to)) return true;
            // Las de algunos programas se cierran si otro las esconde, y se perdería lo que hubiera en ellas: esas no se tocan.
            if (ClosesIfHidden(window)) { LastMove += "; se cerraría al esconderla"; return false; }
            return Carry(window, to, asTool: false) || Carry(window, to, asTool: true);
        }
        finally { GoTo(from); }
    }

    /// <summary>Lo que pasó la última vez, paso a paso, para el registro.</summary>
    public static string LastMove { get; private set; } = "";

    /// <summary>Los cuadros que dependen de otra ventana, y los de Windows Forms, que al esconderse se dan por contestados.</summary>
    private static bool ClosesIfHidden(nint window)
    {
        const uint owner = 4;
        return GetWindow(window, owner) != 0 || OpenWindows.ClassOf(window).StartsWith("WindowsForms", StringComparison.Ordinal);
    }

    // Sin esconderla: mientras se cambia de escritorio, Windows la toma por una paleta, que no es de ninguno.
    private static bool CarryInSight(nint window, Guid to)
    {
        const int extendedStyle = -20, settles = 150;
        const long toolWindow = 0x80, appWindow = 0x40000;
        var style = (long)GetStyle(window, extendedStyle);
        var isAtPlace = false;
        try
        {
            SetStyle(window, extendedStyle, (nint)(style & ~appWindow | toolWindow));
            Thread.Sleep(settles);
            isAtPlace = GoTo(to);
        }
        finally { SetStyle(window, extendedStyle, (nint)style); }
        var isThere = isAtPlace && Wait(() => Of(window) == to, 400);
        Note("sin esconderla", isAtPlace, window);
        return isThere;
    }

    private static void Note(string way, bool isAtPlace, nint window) =>
        LastMove += $"{(LastMove.Length > 0 ? "; " : "")}{way}: en el otro escritorio {isAtPlace}, está en {All().ToList().FindIndex(d => d.Id == Of(window)) + 1}";

    /// <param name="asTool">Mientras no se ve, se le dice a Windows que es una paleta: así olvida en qué escritorio estaba.</param>
    private static bool Carry(nint window, Guid to, bool asTool)
    {
        const int hide = 0, showQuietly = 8, showMinimized = 7, extendedStyle = -20;
        const long toolWindow = 0x80, appWindow = 0x40000;
        var (wasMinimized, style) = (OpenWindows.IsMinimized(window), (long)GetStyle(window, extendedStyle));
        var show = wasMinimized ? showMinimized : showQuietly;
        bool isHidden = false, isAtPlace = false;
        try
        {
            ShowWindowAsync(window, hide);
            isHidden = Wait(() => !IsWindowVisible(window), 800);
            if (isHidden && asTool) SetStyle(window, extendedStyle, (nint)(style & ~appWindow | toolWindow));
            isAtPlace = isHidden && GoTo(to);
            if (isAtPlace && asTool)
            {
                ShowWindowAsync(window, show);
                Wait(() => IsWindowVisible(window), 800);
                ShowWindowAsync(window, hide);
                Wait(() => !IsWindowVisible(window), 800);
            }
        }
        finally
        {
            if (isHidden && asTool) SetStyle(window, extendedStyle, (nint)style);
            ShowWindowAsync(window, show);
            Wait(() => IsWindowVisible(window), 800);
        }
        var isThere = isAtPlace && Wait(() => Of(window) == to, 600);
        Note(asTool ? "como paleta" : $"escondida {isHidden}", isAtPlace, window);
        return isThere;
    }
}

/// <summary>Lo que se elige en Mission Control. Los nombres de los escritorios son de Axentra: en Windows no cambian.</summary>
public sealed class MissionSettings
{
    public bool ShowsMinimized { get; set; } = true;
    public Dictionary<Guid, string> Names { get; set; } = [];

    public string NameOf(IReadOnlyList<VirtualDesktop> all, int index) =>
        Names.GetValueOrDefault(all[index].Id) is { Length: > 0 } own ? own : all[index].WindowsName is { Length: > 0 } given ? given : $"Escritorio {index + 1}";

    /// <summary>Vacío, vuelve al de antes.</summary>
    public void Rename(Guid id, string name)
    {
        const int longest = 40;
        name = name.Trim();
        if (name.Length == 0) Names.Remove(id); else Names[id] = name.Length > longest ? name[..longest] : name;
    }
}
