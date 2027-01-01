using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Axentra.Core;

[StructLayout(LayoutKind.Sequential)]
public struct ScreenRect
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

/// <summary>Una pantalla encendida, en píxeles del escritorio.</summary>
public sealed record Monitor(ScreenRect Area, double Scale, bool IsPrimary)
{
    /// <summary>Cómo la llama Windows, para volver a encontrar la elegida.</summary>
    public string Device { get; init; } = "";

    /// <summary>Lo que dejan libre las barras, en este momento.</summary>
    public ScreenRect Work
    {
        get
        {
            var info = new Info { Size = Marshal.SizeOf<Info>() };
            return GetMonitorInfoW(MonitorFromRect(Area, 0), ref info) ? info.Work : Area;
        }
    }

    [DllImport("user32.dll")] private static extern nint MonitorFromRect(in ScreenRect area, uint otherwise);
    [StructLayout(LayoutKind.Sequential)] private struct Info { public int Size; public ScreenRect Area, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct NamedInfo { public int Size; public ScreenRect Area, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] private static extern bool GetNamedInfo(nint monitor, ref NamedInfo info);
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    private delegate bool Visit(nint monitor, nint dc, nint area, nint param);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, Visit visit, nint param);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref Info info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    /// <summary>Dónde está el ratón, y si se está arrastrando algo.</summary>
    public static (int X, int Y, bool IsPressed) Pointer => (GetCursorPos(out var at) ? at.X : -1, at.Y, GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0);

    /// <summary>Todas las encendidas, con la principal delante. Dos que enseñan lo mismo cuentan como una.</summary>
    public static IReadOnlyList<Monitor> All()
    {
        var found = new List<Monitor>();
        EnumDisplayMonitors(0, 0, (handle, _, _, _) =>
        {
            var info = new NamedInfo { Size = Marshal.SizeOf<NamedInfo>() };
            if (GetNamedInfo(handle, ref info)) found.Add(new(info.Area, GetDpiForMonitor(handle, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1, (info.Flags & 1) != 0) { Device = info.Device });
            return true;
        }, 0);
        return found.DistinctBy(m => (m.Area.Left, m.Area.Top, m.Area.Right, m.Area.Bottom)).OrderByDescending(m => m.IsPrimary).ToList();
    }

    public bool Contains(int x, int y) => x >= Area.Left && x < Area.Right && y >= Area.Top && y < Area.Bottom;

    /// <summary>En la que está la mayor parte de una ventana.</summary>
    public bool Holds(ScreenRect window) => Contains((window.Left + window.Right) / 2, (window.Top + window.Bottom) / 2);

    /// <summary>En la que está el ratón.</summary>
    public static Monitor? WithPointer() => All() is var all && GetCursorPos(out var at) ? all.FirstOrDefault(m => m.Contains(at.X, at.Y)) ?? all.FirstOrDefault() : all.FirstOrDefault();
}

/// <summary>Sitio de una ventana al pasar de una pantalla a otra.</summary>
public static class ScreenPlace
{
    /// <returns>El mismo tamaño a la vista y el mismo sitio relativo, sin salirse.</returns>
    public static ScreenRect Between(ScreenRect window, Monitor from, Monitor to)
    {
        var ratio = to.Scale / from.Scale;
        var (width, height) = ((int)Math.Min(window.Width * ratio, to.Area.Width), (int)Math.Min(window.Height * ratio, to.Area.Height));
        static double Share(int start, int size, int first, int whole) => whole <= size ? 0.5 : Math.Clamp((double)(start - first) / (whole - size), 0, 1);
        var left = to.Area.Left + (int)Math.Round(Share(window.Left, window.Width, from.Area.Left, from.Area.Width) * (to.Area.Width - width));
        var top = to.Area.Top + (int)Math.Round(Share(window.Top, window.Height, from.Area.Top, from.Area.Height) * (to.Area.Height - height));
        return new() { Left = left, Top = top, Right = left + width, Bottom = top + height };
    }
}

/// <summary>La barra de tareas de Windows y las zonas reservadas de la pantalla.</summary>
public static class Taskbar
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BarData { public int Size; public nint Window; public uint Message, Edge; public ScreenRect Area; public nint Param; }

    [DllImport("shell32.dll")] private static extern nuint SHAppBarMessage(uint message, ref BarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string type, string? title);

    private const uint New = 0, Remove = 1, QueryPosition = 2, SetPosition = 3, GetState = 4, SetState = 10;
    public const uint Left = 0, Top = 1, Right = 2, Bottom = 3;

    private static BarData Data(nint window = 0) => new() { Size = Marshal.SizeOf<BarData>(), Window = window };

    /// <summary>La opción de Windows "Ocultar automáticamente la barra de tareas".</summary>
    public static bool AutoHide
    {
        get { var data = Data(); return (SHAppBarMessage(GetState, ref data) & 1) != 0; }
        set
        {
            var data = Data(FindWindowW("Shell_TrayWnd", null));
            data.Param = value ? 1 : 2;
            SHAppBarMessage(SetState, ref data);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string type, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);

    /// <summary>
    /// La barra de cada pantalla. Escondida del todo no sale al llevar el ratón al borde. No cambia ninguna opción de Windows:
    /// al cerrar sesión o reiniciar el Explorador vuelve sola.
    /// </summary>
    public static bool IsShown
    {
        get => Bars().Any(IsWindowVisible);
        set
        {
            const int hide = 0, showWithoutFocus = 8;
            foreach (var bar in Bars())
            {
                if (value) Unblank(bar);
                if (IsWindowVisible(bar) != value) ShowWindowAsync(bar, value ? showWithoutFocus : hide);
            }
            if (value) WindowsTray.Restore(); else Blank();
        }
    }

    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint window, nint region, bool redraw);
    [DllImport("user32.dll")] private static extern int GetWindowRgnBox(nint window, out ScreenRect box);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetStyle(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetStyle(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint color, byte opacity, uint what);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint window, out uint color, out byte opacity, out uint what);

    private const int ExtendedStyle = -20, EmptyRegion = 1;
    private const nint Layered = 0x80000, ClickThrough = 0x20;
    private const uint ByOpacity = 2;

    /// <summary>
    /// Deja las barras transparentes del todo y sin nada que pulsar. Con varias pantallas Windows las vuelve a sacar al abrir o cerrar ventanas:
    /// así no se ven aunque lo haga, y no hay que esconderlas una y otra vez. Se deshace al ponerlas a la vista.
    /// </summary>
    public static void Blank()
    {
        foreach (var bar in Bars())
        {
            // Con una pantalla debajo de otra, Windows recorta la barra a la suya cada vez que la saca, y borra nuestra zona vacía. La transparencia no la toca.
            var style = GetStyle(bar, ExtendedStyle);
            if ((style & (Layered | ClickThrough)) != (Layered | ClickThrough)) SetStyle(bar, ExtendedStyle, style | Layered | ClickThrough);
            if (!IsClear(bar)) SetLayeredWindowAttributes(bar, 0, 0, ByOpacity);
            if (GetWindowRgnBox(bar, out _) != EmptyRegion) SetWindowRgn(bar, CreateRectRgn(0, 0, 0, 0), true);
        }
    }

    private static bool IsClear(nint bar) => GetLayeredWindowAttributes(bar, out _, out var opacity, out var what) && (what & ByOpacity) != 0 && opacity == 0;

    private static void Unblank(nint bar)
    {
        if (GetWindowRgnBox(bar, out _) == EmptyRegion) SetWindowRgn(bar, 0, true);
        if (!IsClear(bar)) return;
        SetLayeredWindowAttributes(bar, 0, 255, ByOpacity);
        SetStyle(bar, ExtendedStyle, GetStyle(bar, ExtendedStyle) & ~(Layered | ClickThrough));
    }

    /// <summary>Deja una ventana de Windows sin que se vea, pero que se puede pulsar, o la devuelve a como estaba.</summary>
    internal static void Veil(nint window, bool on)
    {
        const byte almostNothing = 1; // con 0 los clics la atravesarían
        var style = GetStyle(window, ExtendedStyle);
        if (on == ((style & Layered) != 0)) return;
        if (on) SetStyle(window, ExtendedStyle, style | Layered);
        SetLayeredWindowAttributes(window, 0, on ? almostNothing : (byte)255, ByOpacity);
        if (!on) SetStyle(window, ExtendedStyle, style & ~Layered);
    }

    /// <summary>Cómo está cada barra, para el registro.</summary>
    public static string Describe() => string.Join("; ", Bars().Select(bar =>
        $"{(OpenWindows.AreaOf(bar) is { } at ? $"{at.Left},{at.Top} {at.Width}x{at.Height}" : "sin sitio")}, {(IsWindowVisible(bar) ? "sacada" : "escondida")}, {(IsClear(bar) ? "transparente" : "a la vista")}, zona {GetWindowRgnBox(bar, out _)}"));

    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint w, nint l);

    /// <summary>Baja todas las ventanas, o las devuelve. Se le pide al Explorador: las teclas no llegarían con una ventana con permisos delante.</summary>
    public static void ToggleDesktop()
    {
        const uint command = 0x111;
        const int toggleDesktop = 407;
        PostMessageW(Handle, command, toggleDesktop, 0);
    }

    /// <summary>La barra principal; 0 mientras el Explorador no está abierto.</summary>
    public static nint Handle => FindWindowW("Shell_TrayWnd", null);

    private static List<nint> Bars()
    {
        var bars = new List<nint>();
        foreach (var type in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (var bar = FindWindowExW(0, 0, type, null); bar != 0; bar = FindWindowExW(0, bar, type, null)) bars.Add(bar);
        return bars;
    }

    /// <summary>
    /// Avisa en cuanto Windows enseña una de sus barras, para esconderla antes de que se vea: al abrir o cerrar ventanas en otra pantalla la saca por su cuenta.
    /// Hay que crearlo en un hilo que atienda mensajes, y otra vez si se reinicia el Explorador.
    /// </summary>
    public sealed class Watch : IDisposable
    {
        private delegate void Heard(nint hook, uint what, nint window, int part, int child, uint thread, uint time);
        [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, Heard heard, int process, uint thread, uint how);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

        private readonly Heard _heard; // Windows no la guarda: sin esto se perdería
        private readonly nint _hook;

        public Watch(nint bar, Action shown)
        {
            const uint objectShown = 0x8002, fromOutside = 0;
            _heard = (_, _, window, part, child, _, _) => { if (part == 0 && child == 0 && Bars().Contains(window)) shown(); };
            _hook = SetWinEventHook(objectShown, objectShown, 0, _heard, OpenWindows.ProcessOf(bar), 0, fromOutside);
        }

        public void Dispose() => UnhookWinEvent(_hook);
    }

    /// <summary>Reserva un borde de la pantalla para que las ventanas maximizadas no lo tapen.</summary>
    public static void Reserve(nint window, uint edge, ScreenRect area)
    {
        var data = Data(window);
        SHAppBarMessage(New, ref data);
        (data.Edge, data.Area) = (edge, area);
        SHAppBarMessage(QueryPosition, ref data);
        if (edge == Top) data.Area.Bottom = data.Area.Top + area.Height;
        else if (edge == Left) data.Area.Right = data.Area.Left + area.Width;
        else if (edge == Right) data.Area.Left = data.Area.Right - area.Width;
        else data.Area.Top = data.Area.Bottom - area.Height;
        SHAppBarMessage(SetPosition, ref data);
    }

    public static void Release(nint window)
    {
        var data = Data(window);
        SHAppBarMessage(Remove, ref data);
    }
}

public sealed record OpenWindow(nint Handle, string Title, int ProcessId, string Path, string? StoreFolder, string? AppId = null);

/// <summary>Ventanas que Windows enseñaría en su barra de tareas.</summary>
public static class OpenWindows
{
    private delegate bool Visit(nint window, nint param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit, nint param);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, Visit visit, nint param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetStyle(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetStyle(nint window, int index, nint value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int id);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out ScreenRect area);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    private const int ExtendedStyle = -20, Cloaked = 14;

    public static nint Foreground => GetForegroundWindow();

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(nint token, int what, out int value, int size, out int needed);

    /// <summary>La ventana es de un programa con permisos de administrador: Windows no enseña sus teclas a los que no los tienen.</summary>
    public static bool IsProtected(nint window)
    {
        const uint limited = 0x1000, query = 8;
        const int elevation = 20, denied = 5;
        if (window == 0 || ProcessOf(window) is var id && id == 0) return false;
        var process = OpenProcess(limited, false, id);
        if (process == 0) return Marshal.GetLastPInvokeError() == denied;
        try
        {
            if (!OpenProcessToken(process, query, out var token)) return Marshal.GetLastPInvokeError() == denied;
            try { return GetTokenInformation(token, elevation, out var value, 4, out _) && value != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Placement { public int Size, Flags, Show, MinX, MinY, MaxX, MaxY; public ScreenRect Normal; }
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, ref Placement placement);

    /// <summary>Dónde vuelve a salir una ventana minimizada.</summary>
    public static ScreenRect? RestoredArea(nint window)
    {
        const int maximizes = 2;
        var place = new Placement { Size = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(window, ref place) || place.Normal.Width <= 0) return null;
        var screens = Monitor.All();
        var screen = screens.FirstOrDefault(s => s.Holds(place.Normal)) ?? screens.FirstOrDefault();
        if (screen is null) return null;
        var work = screen.Work;
        if ((place.Flags & maximizes) != 0) return work;
        // Windows lo cuenta desde lo que dejan libre las barras.
        var (x, y) = (work.Left - screen.Area.Left, work.Top - screen.Area.Top);
        return new() { Left = place.Normal.Left + x, Right = place.Normal.Right + x, Top = place.Normal.Top + y, Bottom = place.Normal.Bottom + y };
    }

    /// <summary>Avisa de cada ventana que pasa delante. Hay que crearlo en un hilo que atienda mensajes.</summary>
    public sealed class FrontWatch : IDisposable
    {
        private delegate void Heard(nint hook, uint what, nint window, int part, int child, uint thread, uint time);
        [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, Heard heard, int process, uint thread, uint how);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

        private readonly Heard _heard; // Windows no la guarda: sin esto se perdería
        private readonly nint _hook;

        public FrontWatch(Action<nint> changed)
        {
            const uint foreground = 3, fromOutside = 0;
            _heard = (_, _, window, _, _, _, _) => changed(window);
            _hook = SetWinEventHook(foreground, foreground, 0, _heard, 0, 0, fromOutside);
        }

        public void Dispose() => UnhookWinEvent(_hook);
    }

    /// <summary>Avisa cuando se abre, se cierra, se esconde o cambia de nombre una ventana de cualquier programa. Hay que crearlo en un hilo que atienda mensajes.</summary>
    public sealed class ListWatch : IDisposable
    {
        private delegate void Heard(nint hook, uint what, nint window, int part, int child, uint thread, uint time);
        [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, Heard heard, int process, uint thread, uint how);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

        private readonly Heard _heard; // Windows no la guarda: sin esto se perdería
        private readonly nint[] _hooks;

        [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
        private readonly Heard _resized;
        private nint _sizeHook, _followed;
        private bool _wasMaximized;

        // Todo lo que se mueve en el PC, hasta el ratón, da este mismo aviso: solo se escucha a la ventana que se está usando.
        private void Follow(nint window)
        {
            const uint moved = 0x800B;
            if (window == _followed) return;
            if (_sizeHook != 0) UnhookWinEvent(_sizeHook);
            (_followed, _sizeHook, _wasMaximized) = (window, 0, IsZoomed(window));
            if (GetWindowThreadProcessId(window, out var process) is not 0 and var thread && process != Environment.ProcessId && !Games.IsGame(window)) _sizeHook = SetWinEventHook(moved, moved, 0, _resized, process, thread, 0);
        }

        /// <param name="changed">Recibe true si ha salido o se ha ido una ventana, y false si puede esperar.</param>
        /// <param name="front">Se usa otra ventana, o la que se usa se ha maximizado o ha dejado de estarlo.</param>
        public ListWatch(Action<bool> changed, Action front)
        {
            const uint foreground = 3;
            _resized = (_, _, window, part, child, _, _) =>
            {
                if (window != _followed || part != 0 || child != 0) return;
                if (IsIconic(window) || IsZoomed(window) == _wasMaximized) return;
                _wasMaximized = !_wasMaximized;
                front();
            };
            const uint minimizeStart = 0x16, minimizeEnd = 0x17, destroyed = 0x8001, hidden = 0x8003, renamed = 0x800C, cloaked = 0x8017, uncloaked = 0x8018, parent = 1;
            _heard = (_, what, window, part, child, _, _) =>
            {
                if (what == foreground) { Follow(window); front(); return; }
                // Los mismos avisos llegan por cada botón y cada texto: solo cuentan las ventanas sueltas. De una cerrada ya no se puede saber.
                if (window == 0 || part != 0 || child != 0 || what != destroyed && GetAncestor(window, parent) != GetDesktopWindow()) return;
                changed(what is not (renamed or destroyed));
            };
            _hooks = [.. new[] { (foreground, foreground), (minimizeStart, minimizeEnd), (destroyed, hidden), (renamed, renamed), (cloaked, uncloaked) }.Select(r => SetWinEventHook(r.Item1, r.Item2, 0, _heard, 0, 0, 0))];
        }

        public void Dispose() { foreach (var hook in _hooks.Append(_sizeHook)) UnhookWinEvent(hook); }
    }

    [DllImport("user32.dll")] private static extern nint GetDesktopWindow();

    /// <summary>Se ve al menos un trozo: ni minimizada, ni escondida, ni del todo tapada por otras.</summary>
    public static bool IsSeen(nint window)
    {
        const int spots = 6;
        // Si deja pasar los clics Windows no la cuenta: se ve si en su sitio solo está el escritorio.
        var isThrough = ((long)GetStyle(window, ExtendedStyle) & ClickThrough) != 0;
        if (!IsWindowVisible(window) || IsIconic(window) || !GetWindowRect(window, out var area)) return false;
        for (var i = 0; i < spots * spots; i++)
        {
            var spot = new Spot { X = area.Left + (int)((i % spots + 0.5) * area.Width / spots), Y = area.Top + (int)((i / spots + 0.5) * area.Height / spots) };
            var there = GetAncestor(WindowFromPoint(spot), Root);
            if (there == window || isThrough && ClassOf(there) is ("Progman" or "WorkerW")) return true;
        }
        return false;
    }

    /// <param name="everywhere">También las de los otros escritorios de Windows.</param>
    public static IReadOnlyList<OpenWindow> List(bool everywhere = false)
    {
        var windows = new List<OpenWindow>();
        EnumWindows((window, _) =>
        {
            if (Describe(window, everywhere) is { } found) windows.Add(found);
            return true;
        }, 0);
        return windows;
    }

    /// <summary>Lo que se sabe de una ventana suelta; null si no es de las que salen en la barra.</summary>
    public static OpenWindow? Find(nint window) => Describe(window);

    /// <summary>Es de las que salen en la barra: ni un menú, ni un cuadro de otra ventana, ni una escondida.</summary>
    public static bool IsListed(nint window, bool everywhere = false)
    {
        const uint owner = 4;
        const long toolWindow = 0x80, appWindow = 0x40000;
        if (!IsWindowVisible(window)) return false;
        var style = (long)GetStyle(window, ExtendedStyle);
        if ((style & appWindow) == 0 && ((style & toolWindow) != 0 || GetWindow(window, owner) != 0)) return false;
        const int byShell = 2;
        return DwmGetWindowAttribute(window, Cloaked, out var hidden, 4) != 0 || hidden == 0 || everywhere && (hidden & byShell) != 0 && VirtualDesktops.IsElsewhere(window);
    }

    private static OpenWindow? Describe(nint window, bool everywhere = false)
    {
        if (!IsListed(window, everywhere)) return null;
        var title = Text(window);
        if (title.Length == 0 || IsDesktop(window)) return null;
        GetWindowThreadProcessId(window, out var id);
        string? store = null;
        var app = AppIds.Of(window, id);
        if (ClassOf(window) == "ApplicationFrameWindow")
        {
            // Las apps de la tienda viven dentro de una ventana de Windows: interesa la de dentro.
            var inner = 0;
            EnumChildWindows(window, (child, _) =>
            {
                GetWindowThreadProcessId(child, out var other);
                if (other == id) return true;
                inner = other;
                return false;
            }, 0);
            // Minimizada, Windows la saca de dentro: queda el identificador que lleva apuntado la de fuera.
            if (inner == 0) return app?.Contains('!') == true ? new(window, title, id, StoreApps.Prefix + app, null, app) : null;
            id = inner;
            store = Path.GetDirectoryName(ProcessService.PathOf(id));
        }
        return ProcessService.PathOf(id) is { } path ? new(window, title, id, path, store, app) : null;
    }

    private static string Text(nint window)
    {
        var text = new StringBuilder(256);
        GetWindowTextW(window, text, text.Capacity);
        return text.ToString();
    }

    private static string ClassOf(nint window)
    {
        var text = new StringBuilder(64);
        GetClassNameW(window, text, text.Capacity);
        return text.ToString();
    }

    public static bool IsDesktop(nint window) => ClassOf(window) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "#32769";

    public static int ProcessOf(nint window)
    {
        GetWindowThreadProcessId(window, out var id);
        return id;
    }

    // Los fondos animados son ventanas colgadas del escritorio: llenan la pantalla, pero no tapan nada.
    private const uint Root = 2;
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);

    /// <summary>Un juego o un vídeo ocupa toda la pantalla y no hay que taparlo.</summary>
    public static bool CoversScreen(nint window, ScreenRect screen) =>
        window != 0 && !IsDesktop(GetAncestor(window, Root)) && !IsShellOrOverlay(window) && !IsFramedAndMaximized(window) && GetWindowRect(window, out var area) &&
        area.Left <= screen.Left && area.Top <= screen.Top && area.Right >= screen.Right && area.Bottom >= screen.Bottom;

    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    /// <summary>El Explorador que hace de escritorio.</summary>
    public static int ShellProcess => ProcessOf(GetShellWindow());

    // El Explorador, los programas de fondos y los de adornos abren ventanas del tamaño de la pantalla que no son juegos: dejan pasar el ratón, no se activan o no se ven.
    private static bool IsShellOrOverlay(nint window)
    {
        const int extended = -20;
        const long clickThrough = 0x20, noActivate = 0x8000000;
        return ProcessOf(window) == ProcessOf(GetShellWindow()) && GetShellWindow() != 0 || ((long)GetStyle(window, extended) & (clickThrough | noActivate)) != 0 ||
            DwmGetWindowAttribute(window, Cloaked, out var hidden, 4) == 0 && hidden != 0;
    }

    // Una ventana normal maximizada también llena la pantalla cuando la barra se aparta. Los juegos y los vídeos no tienen marco.
    private static bool IsFramedAndMaximized(nint window)
    {
        const int normalStyle = -16;
        const long caption = 0xC00000, sizeable = 0x40000;
        return IsZoomed(window) && (long)GetStyle(window, normalStyle) is var style && ((style & caption) == caption || (style & sizeable) != 0);
    }

    /// <summary>Ni cerrada, ni escondida, ni minimizada.</summary>
    public static bool IsOnScreen(nint window) => IsWindowVisible(window) && !IsIconic(window);

    /// <summary>Sigue cubriéndola aunque se esté usando otra pantalla.</summary>
    public static bool StillCovers(nint window, ScreenRect screen) => IsWindowVisible(window) && !IsIconic(window) && CoversScreen(window, screen);

    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Spot spot);

    /// <summary>La barra de Windows se queda con los clics de esa zona, aunque no se vea.</summary>
    public static bool IsUnderTaskbar(ScreenRect area)
    {
        const int spots = 8;
        return Enumerable.Range(0, spots).Any(i => ClassOf(GetAncestor(WindowFromPoint(new() { X = area.Left + (int)((i + 0.5) * area.Width / spots), Y = (area.Top + area.Bottom) / 2 }), Root))
            is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Spot at);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    /// <summary>Se ha pulsado un botón del ratón desde la última vez que se preguntó, y el ratón está en una ventana de otro programa.</summary>
    public static bool ClickedElsewhere()
    {
        const int left = 1, right = 2;
        var isClick = GetAsyncKeyState(left) != 0 | GetAsyncKeyState(right) != 0;
        return isClick && GetCursorPos(out var at) && ProcessOf(WindowFromPoint(at)) != Environment.ProcessId;
    }

    /// <summary>Sitio de la ventana en la pantalla.</summary>
    public static ScreenRect? AreaOf(nint window) => GetWindowRect(window, out var area) ? area : null;

    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    /// <summary>Maximizada y a la vista: no cuenta en otro escritorio virtual.</summary>
    public static bool IsMaximized(nint window) => IsWindowVisible(window) && !IsIconic(window) && IsZoomed(window) &&
        !(DwmGetWindowAttribute(window, Cloaked, out var hidden, 4) == 0 && hidden != 0);

    /// <summary>Está a la vista y llega a esa zona.</summary>
    public static bool Reaches(nint window, ScreenRect zone) => IsWindowVisible(window) && !IsIconic(window) && GetWindowRect(window, out var area) &&
        area.Left < zone.Right && area.Right > zone.Left && area.Top < zone.Bottom && area.Bottom > zone.Top &&
        !(DwmGetWindowAttribute(window, Cloaked, out var hidden, 4) == 0 && hidden != 0);

    /// <summary>Saca la ventana principal que un programa tiene escondida, si parece una de verdad: con título, marco y tamaño.</summary>
    public static bool ShowHidden(Func<string, bool> isProgram)
    {
        const int plain = -16, show = 5;
        const uint owner = 4;
        const long toolWindow = 0x80, caption = 0xC00000, sizeable = 0x40000, child = 0x40000000;
        var programs = new Dictionary<int, bool>();
        var found = new List<(nint Window, int Size)>();
        EnumWindows((window, _) =>
        {
            var style = (long)GetStyle(window, plain);
            if (IsWindowVisible(window) || GetWindow(window, owner) != 0 || (style & child) != 0 || (style & caption) != caption && (style & sizeable) == 0) return true;
            if (((long)GetStyle(window, ExtendedStyle) & toolWindow) != 0 || Text(window).Length == 0 || AreaOf(window) is not { } area) return true;
            if (!IsIconic(window) && (area.Width < 200 || area.Height < 120)) return true;
            var id = ProcessOf(window);
            if (!programs.TryGetValue(id, out var matches)) programs[id] = matches = ProcessService.PathOf(id) is { } path && isProgram(path);
            if (matches) found.Add((window, area.Width * area.Height));
            return true;
        }, 0);
        if (found.Count == 0) return false;
        var main = found.MaxBy(f => f.Size).Window;
        ShowWindowAsync(main, show);
        // La enseña su programa cuando puede. Ponerla delante antes no sirve: al salir, Windows la deja detrás.
        for (var i = 0; i < 40 && !IsWindowVisible(main); i++) Thread.Sleep(25);
        Activate(main);
        // Windows no siempre deja que otro programa la active: así al menos sale por delante.
        const nint notTopmost = -2;
        const uint noSize = 1, noMove = 2, noActivate = 0x10;
        Raise(main);
        SetWindowPos(main, notTopmost, 0, 0, 0, 0, noSize | noMove | noActivate);
        return true;
    }

    /// <summary>Si el programa ya estaba abierto, Windows puede dejar la ventana nueva detrás de las demás: se pone delante, salvo que mientras se haya pasado a otra.</summary>
    /// <param name="front">La que estaba delante al abrirlo.</param>
    public static void RaiseNew(IReadOnlySet<nint> before, nint front)
    {
        const int longest = 8000, pause = 100;
        for (var start = Environment.TickCount64; Environment.TickCount64 - start < longest; Thread.Sleep(pause))
        {
            var now = Foreground;
            if (!IsWindowVisible(front)) front = now; // era el lanzador, que se quita al abrir
            if (now != front && before.Contains(now)) return;
            if (List().FirstOrDefault(w => !before.Contains(w.Handle)) is not { } opened) continue;
            Thread.Sleep(pause); // a veces pasa delante sola un instante después
            if (before.Contains(Foreground) || IsDesktop(Foreground) || Foreground == 0) Activate(opened.Handle);
            return;
        }
    }

    public static void Activate(nint window)
    {
        const int restore = 9, restoreCommand = 0xF120;
        if (IsIconic(window) && !ShowWindowAsync(window, restore)) PostMessageW(window, SystemCommand, restoreCommand, 0);
        SetForegroundWindow(window);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool RegisterShellHookWindow(nint window);
    private static uint _shellMessage;

    /// <summary>Esa ventana recibirá los avisos que Windows manda a las barras de tareas.</summary>
    public static void ListenLikeTaskbar(nint window)
    {
        _shellMessage = RegisterWindowMessageW("SHELLHOOK");
        RegisterShellHookWindow(window);
    }

    /// <summary>La ventana que pide atención, la que en la barra de Windows parpadea; 0 si el aviso es de otra cosa.</summary>
    public static nint AsksForAttention(uint message, nint w, nint l) => message != 0 && message == _shellMessage && (int)w == 0x8006 ? l : 0;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool SHObjectProperties(nint window, uint kind, string name, string? page);
    /// <summary>La ventana de propiedades de un archivo, la misma que saca el Explorador.</summary>
    public static bool ShowProperties(string path) => SHObjectProperties(0, 2, path, null);

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint window, uint how);
    /// <summary>La ventana se sigue viendo, pero no sale en las fotos de la pantalla. Solo se usa mientras Axentra hace la suya.</summary>
    public static bool HideFromCapture(nint window, bool hidden) => SetWindowDisplayAffinity(window, hidden ? 0x11u : 0);

    private const uint SystemCommand = 0x112;
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(nint window, uint message, uint action, nint result);

    /// <summary>Windows no deja que un programa normal mueva ventanas con permisos: a esas se les pide con un mensaje.</summary>
    public static void Minimize(nint window)
    {
        const int minimize = 6, minimizeCommand = 0xF020;
        if (!ShowWindowAsync(window, minimize)) PostMessageW(window, SystemCommand, minimizeCommand, 0);
    }

    /// <summary>La ventana de Axentra obedece al dock también cuando está abierta con permisos.</summary>
    public static void ObeyDock(nint window)
    {
        const uint allow = 1, close = 0x10;
        ChangeWindowMessageFilterEx(window, SystemCommand, allow, 0);
        ChangeWindowMessageFilterEx(window, close, allow, 0);
    }

    /// <summary>La lleva a otra pantalla, en el mismo sitio y sin que se salga. No hace falta arrastrarla: algunos juegos no dejan salir el ratón de la suya.</summary>
    public static void MoveTo(nint window, Monitor from, Monitor to)
    {
        const int maximize = 3, restore = 9;
        const uint noOrder = 4, noActivate = 0x10, later = 0x4000;
        if (IsIconic(window)) ShowWindowAsync(window, restore);
        var isMaximized = IsZoomed(window);
        if (isMaximized || IsIconic(window))
        {
            ShowWindowAsync(window, restore);
            for (var i = 0; i < 20 && (IsZoomed(window) || IsIconic(window)); i++) Thread.Sleep(25);
        }
        if (!GetWindowRect(window, out var now)) return;
        var place = CoversScreen(window, from.Area) ? to.Area : ScreenPlace.Between(now, from, to);
        SetWindowPos(window, 0, place.Left, place.Top, place.Width, place.Height, noOrder | noActivate | later);
        if (!isMaximized) return;
        Thread.Sleep(80); // se agranda en la pantalla donde está
        ShowWindowAsync(window, maximize);
    }

    /// <summary>La agranda del todo o la devuelve a su tamaño.</summary>
    public static void Zoom(nint window, bool isLarge)
    {
        const int maximize = 3, restore = 9;
        ShowWindowAsync(window, isLarge ? maximize : restore);
    }

    /// <summary>Maximizada, ocupa justo lo que dejan libre las barras. A las que no tienen barra de título, Windows no las ajusta cuando ese sitio cambia.</summary>
    public static void FillFree(nint window)
    {
        const uint noOrder = 4, noActivate = 0x10;
        if (!IsMaximized(window) || !GetWindowRect(window, out var now) || Monitor.All().FirstOrDefault(m => m.Holds(now)) is not { } screen) return;
        var free = screen.Work;
        if (now.Equals(free)) return;
        SetWindowPos(window, 0, free.Left, free.Top, free.Width, free.Height, noOrder | noActivate);
    }

    /// <summary>La pone en media pantalla, dentro de lo que dejan libre las barras.</summary>
    public static void PlaceInHalf(nint window, bool isLeft)
    {
        const uint noOrder = 4, noActivate = 0x10, later = 0x4000;
        const int visibleFrame = 9;
        if (IsZoomed(window))
        {
            Zoom(window, false);
            for (var i = 0; i < 20 && IsZoomed(window); i++) Thread.Sleep(25);
        }
        if (!GetWindowRect(window, out var whole) || (Monitor.All().FirstOrDefault(m => m.Holds(whole)) ?? Monitor.All().FirstOrDefault()) is not { } screen) return;
        // Windows deja un borde invisible alrededor: sin contarlo quedaría un hueco.
        var seen = DwmGetFrame(window, visibleFrame, out var frame, 16) == 0 && frame.Width > 0 ? frame : whole;
        var (free, half) = (screen.Work, screen.Work.Width / 2);
        var left = isLeft ? free.Left : free.Left + half;
        SetWindowPos(window, 0, left - (seen.Left - whole.Left), free.Top - (seen.Top - whole.Top), half + whole.Width - seen.Width, free.Height + whole.Height - seen.Height, noOrder | noActivate | later);
    }

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetFrame(nint window, int attribute, out ScreenRect value, int size);

    /// <summary>La ventana de la que cuelga un cuadro.</summary>
    public static nint OwnerOf(nint window) => GetAncestor(window, 3);

    public static bool IsMinimized(nint window) => IsIconic(window);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    public static bool IsThere(nint window) => IsWindow(window);
    public static void Close(nint window) => PostMessageW(window, 0x10, 0, 0);

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    /// <summary>Windows la deja siempre por encima de la otra, también cuando se pulsa la otra. Se cierra con ella.</summary>
    public static void KeepAbove(nint window, nint other)
    {
        const int owner = -8;
        SetStyle(window, owner, other);
        Raise(window);
    }

    /// <summary>La pone por encima de las demás sin darle el foco.</summary>
    public static void Raise(nint window)
    {
        const nint topmost = -1;
        const uint noSize = 1, noMove = 2, noActivate = 0x10;
        SetWindowPos(window, topmost, 0, 0, 0, 0, noSize | noMove | noActivate);
    }

    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint color, byte alpha, uint flags);

    private const int ClickThrough = 0x20 | 0x80000; // transparente para el ratón y por capas

    /// <summary>Mantiene <see cref="LetClicksThrough"/> cuando la ventana cambia de estilo (WM_STYLECHANGING).</summary>
    public static void KeepClicksThrough(nint which, nint styles)
    {
        const int newStyle = 4; // detrás del estilo viejo
        if ((int)which == ExtendedStyle) Marshal.WriteInt32(styles, newStyle, Marshal.ReadInt32(styles, newStyle) | ClickThrough);
    }

    /// <summary>Los clics pasan a lo que haya debajo.</summary>
    public static void LetClicksThrough(nint window)
    {
        SetStyle(window, ExtendedStyle, (nint)((long)GetStyle(window, ExtendedStyle) | ClickThrough));
        SetLayeredWindowAttributes(window, 0, 255, 2);
    }

    /// <summary>No sale en Alt+Tab, y Windows la deja en todos los escritorios.</summary>
    public static void MakeTool(nint window)
    {
        const long toolWindow = 0x80, appWindow = 0x40000;
        SetStyle(window, ExtendedStyle, (nint)((long)GetStyle(window, ExtendedStyle) & ~appWindow | toolWindow));
    }

    /// <summary>La ventana no roba el foco ni sale en Alt+Tab.</summary>
    public static void MakePanel(nint window)
    {
        const long toolWindow = 0x80, noActivate = 0x08000000;
        SetStyle(window, ExtendedStyle, (nint)((long)GetStyle(window, ExtendedStyle) | toolWindow | noActivate));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string type, string? title);
    private static nint _desktop;

    /// <summary>Justo encima del escritorio y detrás de todo lo demás. «Mostrar escritorio» sube el escritorio: se vuelve a poner encima de él.</summary>
    public static void PutOnDesktop(nint window)
    {
        const uint previous = 3, noSize = 1, noMove = 2, noActivate = 0x10;
        const nint onTop = -1, notOnTop = -2;
        const long alwaysOnTop = 8;
        const string icons = "SHELLDLL_DefView";
        if (_desktop == 0 || FindWindowExW(_desktop, 0, icons, null) == 0)
        {
            _desktop = 0;
            EnumWindows((w, _) =>
            {
                if (ClassOf(w) is not ("Progman" or "WorkerW") || FindWindowExW(w, 0, icons, null) == 0) return true;
                _desktop = w;
                return false;
            }, 0);
        }
        if (_desktop == 0) return;
        bool IsOnTop(nint w) => ((long)GetStyle(w, ExtendedStyle) & alwaysOnTop) != 0;
        var above = _desktop;
        do above = GetWindow(above, previous); while (above != 0 && above != window && !IsWindowVisible(above));
        if (above == window && !IsOnTop(window)) return;
        _placing = true;
        if (above != window && above != 0 && !IsOnTop(above)) SetWindowPos(window, above, 0, 0, 0, 0, noSize | noMove | noActivate);
        else
        {
            // «Mostrar escritorio» lo ha puesto por encima de las ventanas. Windows solo deja pasar por delante de lo que se está usando dando este rodeo.
            SetWindowPos(window, onTop, 0, 0, 0, 0, noSize | noMove | noActivate);
            SetWindowPos(window, notOnTop, 0, 0, 0, 0, noSize | noMove | noActivate);
        }
        _placing = false;
    }

    private static bool _placing;

    /// <summary>Avalonia pone dueña a las ventanas que no salen en la barra de tareas, y Windows nunca deja una detrás de su dueña.</summary>
    public static void Free(nint window)
    {
        const int owner = -8;
        SetStyle(window, owner, 0);
    }

    /// <summary>Al pulsarla Windows la traería delante de las demás: se le quita ese cambio al aviso.</summary>
    public static void KeepOnDesktop(nint change)
    {
        const uint noOrder = 4;
        var flags = 2 * nint.Size + 4 * sizeof(int);
        if (!_placing) Marshal.WriteInt32(change, flags, Marshal.ReadInt32(change, flags) | (int)noOrder);
    }

    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(nint result, nint one, nint other, int how);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint window, nint region, bool redraw);

    /// <summary>Limita la ventana a una zona; lo de fuera no se ve y deja pasar el ratón. null la muestra entera.</summary>
    /// <param name="other">Otra zona que también se ve.</param>
    public static void Clip(nint window, ScreenRect? area, ScreenRect? other = null)
    {
        const int join = 2;
        var region = area is { } a ? CreateRectRgn(a.Left, a.Top, a.Right, a.Bottom) : 0;
        if (region != 0 && other is { } o)
        {
            var more = CreateRectRgn(o.Left, o.Top, o.Right, o.Bottom);
            CombineRgn(region, region, more, join);
            DeleteObject(more);
        }
        SetWindowRgn(window, region, true); // desde aquí es de Windows
    }
}

/// <summary>Acciones del sistema que usa la barra superior.</summary>
public static class Desktop
{
    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte Line, Flag, Percent, Saver; public int Life, FullLife; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfoW(uint action, uint param, StringBuilder text, uint flags);

    /// <summary>Carga en %, o null si no hay batería.</summary>
    public static (int Percent, bool Charging)? Battery() =>
        GetSystemPowerStatus(out var s) && s.Percent <= 100 && (s.Flag & 128) == 0 ? (s.Percent, s.Line == 1) : null;

    /// <summary>Lo que Windows calcula que queda de batería; null si está enchufado o aún no lo sabe.</summary>
    public static TimeSpan? BatteryLeft() => GetSystemPowerStatus(out var s) && s.Life > 0 ? TimeSpan.FromSeconds(s.Life) : null;

    /// <summary>Se está cerrando la sesión o apagando el PC.</summary>
    public static bool IsShuttingDown => GetSystemMetrics(0x2000) != 0;

    public static void Lock() => LockWorkStation();
    public static void Sleep() => SetSuspendState(false, false, false);
    /// <summary>Como el menú de Windows: sin preguntar y sin forzar (sin /f), así un programa con algo sin guardar todavía puede avisar.</summary>
    public static void PowerOff(bool restart) => System.Diagnostics.Process.Start(
        new System.Diagnostics.ProcessStartInfo(Shell.System32("shutdown.exe"), restart ? "/r /t 0" : "/s /t 0") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();

    /// <summary>Cierra la sesión, también sin forzar.</summary>
    public static void SignOut() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Shell.System32("shutdown.exe"), "/l") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();

    /// <summary>Pulsa Windows + una tecla: A abre los ajustes rápidos y N, el calendario.</summary>
    public static void PressWindowsKey(char key)
    {
        const byte windows = 0x5B;
        const uint up = 2;
        keybd_event(windows, 0, 0, 0);
        keybd_event((byte)key, 0, 0, 0);
        keybd_event((byte)key, 0, up, 0);
        keybd_event(windows, 0, up, 0);
    }

    /// <summary>Abre una página de Configuración de Windows.</summary>
    public static void OpenSettings(string page) => Process.Start(new ProcessStartInfo("explorer.exe", page))?.Dispose();

    /// <summary>null si este Windows no tiene subtítulos en vivo.</summary>
    public static bool? LiveCaptions
    {
        get
        {
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, "LiveCaptions.exe"))) return null;
            var open = Process.GetProcessesByName("LiveCaptions");
            foreach (var process in open) process.Dispose();
            return open.Length > 0;
        }
    }

    /// <summary>Windows + Ctrl + L, el atajo de Windows para los subtítulos en vivo.</summary>
    public static void ToggleLiveCaptions()
    {
        const byte control = 0x11;
        keybd_event(control, 0, 0, 0);
        PressWindowsKey('L');
        keybd_event(control, 0, 2, 0);
    }

    /// <summary>Windows + Tab: todas las ventanas y los escritorios.</summary>
    public static void ShowTasks() => PressWindowsKey('\t');

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    /// <summary>Píxeles de la pantalla principal.</summary>
    public static (int Width, int Height) ScreenSize => (GetSystemMetrics(0), GetSystemMetrics(1));

    public static string Wallpaper
    {
        get
        {
            var text = new StringBuilder(1024);
            return SystemParametersInfoW(0x73, (uint)text.Capacity, text, 0) ? text.ToString() : "";
        }
        set => SystemParametersInfoW(0x14, 0, new StringBuilder(value), 1 | 2);
    }

    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Windows desenfoca lo que hay detrás de las ventanas: lo deja de hacer sin sus transparencias o con el ahorro de batería.</summary>
    public static bool BlursBehind(IRegistryStore registry) => registry.Get(Hive.User, Personalize, "EnableTransparency") is not 0 && !(GetSystemPowerStatus(out var power) && power.Saver == 1);
    public static bool IsDark(IRegistryStore registry) => registry.Get(Hive.User, Personalize, "AppsUseLightTheme") is 0;

    public static void SetDark(IRegistryStore registry, bool dark)
    {
        registry.Set(Hive.User, Personalize, "AppsUseLightTheme", dark ? 0 : 1);
        registry.Set(Hive.User, Personalize, "SystemUsesLightTheme", dark ? 0 : 1);
        LiveSettings.Broadcast("ImmersiveColorSet");
    }
}

public static class ShellLink
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class LinkObject;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, nint data, uint flags);
        void Skip4(); void Skip5(); void Skip6(); void Skip7(); void Skip8(); void Skip9();
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void Skip12(); void Skip13(); void Skip14(); void Skip15(); void Skip16(); void Skip17(); void Skip18(); void Skip19();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool isNow);
    }

    /// <summary>Hace un acceso directo.</summary>
    public static void Create(string file, string target, string arguments = "")
    {
        var link = new LinkObject();
        ((ILink)link).SetPath(target);
        if (arguments.Length > 0) ((ILink)link).SetArguments(arguments);
        ((IFile)link).Save(file, true);
    }

    /// <summary>Programa al que apunta un acceso directo; la misma ruta si no lo es o no se puede leer.</summary>
    public static string Resolve(string path) => Read(path).Target;

    public static LinkInfo Read(string path)
    {
        var plain = new LinkInfo(path, path, "", null);
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return plain;
        try
        {
            var link = new LinkObject();
            ((IFile)link).Load(path, 0);
            var target = new StringBuilder(1024);
            ((ILink)link).GetPath(target, target.Capacity, 0, 0);
            const int longest = 2048;
            var arguments = new StringBuilder(longest);
            ((ILink)link).GetArguments(arguments, longest);
            return new(path, target.Length > 0 ? target.ToString() : path, arguments.ToString(), AppIds.Read((AppIds.IStore)link));
        }
        catch (Exception e) when (e is COMException or IOException or InvalidCastException or UnauthorizedAccessException) { return plain; }
    }
}
