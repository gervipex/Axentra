using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>
/// Lleva una ventana al dock, o la trae, como el genio que entra en su lámpara. Lo que se mueve es la imagen que Windows guarda de cada ventana, cortada en tiras:
/// la dibuja él, así que no hay que fotografiarla ni gasta casi nada. La ventana de verdad no se toca.
/// </summary>
public static class Genie
{
    private delegate nint Procedure(nint window, uint message, nint w, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Kind { public int Size; public uint Style; public nint Procedure; public int ClassExtra, WindowExtra; public nint Module, Icon, Cursor, Background; public string? Menu; public string Name; public nint SmallIcon; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Look { public uint What; public ScreenRect To, From; public byte Opacity; public int IsVisible, OnlyInside; }
    [StructLayout(LayoutKind.Sequential)] private struct Extent { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint What; public nint W, L; public uint Time; public int X, Y; public uint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement { public int Size, Flags, Show, MinX, MinY, MaxX, MaxY; public ScreenRect Normal; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassExW(in Kind kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowExW(uint extended, string kind, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint param);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int how);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(in Message message);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, ref Placement placement);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint to, nint from, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out Extent size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, in Look look);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    private const string Name = "Axentra.Genio";
    private static readonly Procedure Answer = (window, message, w, l) => message switch
    {
        0x14 => 1, // el fondo se queda sin pintar: transparente
        0x84 => -1, // el ratón pasa de largo
        _ => DefWindowProcW(window, message, w, l),
    };
    private static readonly Lazy<bool> Registered = new(() => RegisterClassExW(new Kind { Size = Marshal.SizeOf<Kind>(), Procedure = Marshal.GetFunctionPointerForDelegate(Answer), Module = GetModuleHandleW(null), Name = Name }) != 0);

    private static int _busy;
    /// <summary>Ya hay una moviéndose. Las demás van sin animación: al bajar todas a la vez serían demasiadas.</summary>
    public static bool IsBusy => Volatile.Read(ref _busy) != 0;

    private static nint _moving;
    /// <summary>La ventana que va o viene ahora mismo.</summary>
    public static nint Moving => Volatile.Read(ref _moving);

    /// <summary>Lo que ha tardado la última en arrancar, si ha sido mucho.</summary>
    public static string? Late { get; private set; }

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

    /// <summary>La imagen puede venir sin el borde invisible que Windows deja alrededor de la ventana.</summary>
    public static ScreenRect WithoutBorder(ScreenRect area, int width, int height)
    {
        const int thickest = 60;
        var (x, y) = (area.Width - width, area.Height - height);
        return x is > 0 and < thickest && y is >= 0 and < thickest ? new() { Left = area.Left + x / 2, Right = area.Right - (x - x / 2), Top = area.Top, Bottom = area.Bottom - y } : area;
    }

    /// <summary>Se llama fuera del hilo de la ventana y vuelve al terminar.</summary>
    /// <param name="area">Dónde estaba la ventana, o dónde va a salir.</param>
    /// <param name="screen">La pantalla en la que está.</param>
    /// <param name="guess">Más o menos dónde está su sitio en el dock: sale hacia ahí sin esperar.</param>
    /// <param name="aim">Dice el sitio exacto; puede tardar, y la ventana corrige el rumbo por el camino. null si no va a ningún sitio.</param>
    /// <param name="isBack">Sale del dock, en vez de entrar.</param>
    /// <param name="arrived">Al volver: trae la ventana de verdad, que sale debajo de su imagen.</param>
    /// <param name="photo">Recibe una foto pequeña para su icono; null si no se deja.</param>
    /// <param name="near">Está encima del icono y medio transparente: es cuando el icono aparece o se va, para que no se vea el hueco.</param>
    /// <returns>false si Windows no presta la imagen de esa ventana.</returns>
    public static bool Play(nint window, ScreenRect area, ScreenRect screen, ScreenRect guess, Task<ScreenRect?> aim, DockSide side, bool isBack, TimeSpan time, Action? arrived = null, Action<WindowPicture?>? photo = null, Action? near = null)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return false;
        Volatile.Write(ref _moving, window);
        var (born, shown) = (Stopwatch.StartNew(), 0L);
        Late = null;
        nint stage = 0;
        var strips = new List<nint>();
        try
        {
            const uint noRedirection = 0x200000, layered = 0x80000, noActivate = 0x8000000, tool = 0x80, top = 8, through = 0x20, popup = 0x80000000, everything = 1 | 2 | 4 | 8 | 16;
            const int showQuietly = 8, thinnest = 6, most = 120;
            if (!Registered.Value) throw new Win32Exception();
            var all = new ScreenRect { Left = Math.Min(area.Left, screen.Left), Top = Math.Min(area.Top, screen.Top), Right = Math.Max(area.Right, screen.Right), Bottom = Math.Max(area.Bottom, screen.Bottom) };
            stage = CreateWindowExW(noRedirection | layered | noActivate | tool | top | through, Name, "Genio de Axentra", popup, all.Left, all.Top, all.Width, all.Height, 0, 0, GetModuleHandleW(null), 0);
            if (stage == 0) throw new Win32Exception();
            SetLayeredWindowAttributes(stage, 0, 255, 2);
            if (DwmRegisterThumbnail(stage, window, out var first) != 0) return false;
            strips.Add(first);
            if (DwmQueryThumbnailSourceSize(first, out var size) != 0 || size.Width < 2 || size.Height < 2) return false;
            area = WithoutBorder(area, size.Width, size.Height);
            if (!isBack)
            {
                // Entera y cuanto antes: la de verdad ya no se ve, y lo demás lleva un momento.
                DwmUpdateThumbnailProperties(first, new Look
                {
                    What = everything, Opacity = 255, IsVisible = 1, From = new() { Right = size.Width, Bottom = size.Height },
                    To = new() { Left = area.Left - all.Left, Top = area.Top - all.Top, Right = area.Right - all.Left, Bottom = area.Bottom - all.Top },
                });
                ShowWindow(stage, showQuietly);
                shown = born.ElapsedMilliseconds;
            }
            var length = side == DockSide.Bottom ? area.Height : area.Width;
            var count = Math.Clamp(length / thinnest, 1, most);
            while (strips.Count < count && DwmRegisterThumbnail(stage, window, out var strip) == 0) strips.Add(strip);
            var icon = guess;
            void Draw(double progress)
            {
                var slices = GenieShape.At(area, icon, side, progress, strips.Count);
                var opacity = GenieShape.Opacity(progress);
                for (var i = slices.Length - 1; i >= 0; i--) // la primera, que al empezar es la ventana entera, encoge cuando ya están las demás
                {
                    var (from, to, place) = slices[i];
                    var (start, end) = side == DockSide.Bottom ? ((int)Math.Round(from * size.Height), (int)Math.Round(to * size.Height)) : ((int)Math.Round(from * size.Width), (int)Math.Round(to * size.Width));
                    var seen = slices[i].IsSeen && end > start;
                    DwmUpdateThumbnailProperties(strips[i], new Look
                    {
                        What = everything, Opacity = opacity, IsVisible = seen ? 1 : 0,
                        From = side == DockSide.Bottom ? new() { Right = size.Width, Top = start, Bottom = end } : new() { Left = start, Right = end, Bottom = size.Height },
                        To = new() { Left = place.Left - all.Left, Top = place.Top - all.Top, Right = place.Right - all.Left, Bottom = place.Bottom - all.Top },
                    });
                }
                while (PeekMessageW(out var message, stage, 0, 0, 1)) DispatchMessageW(message);
            }
            if (isBack)
            {
                Draw(1);
                ShowWindow(stage, showQuietly);
                DwmFlush();
            }
            // Leer la pantalla hace esperar a la tarjeta gráfica: va por su lado, y en los primeros fotogramas la ventana está casi entera.
            else if (photo is not null) _ = Task.Run(() => photo(WindowPicture.Grab(area, 320, 320)()));
            var clock = Stopwatch.StartNew();
            var (known, from) = ((TimeSpan?)null, guess);
            if (!isBack && born.ElapsedMilliseconds > 60) Late = $"{shown} ms hasta verse y {born.ElapsedMilliseconds} hasta moverse, {strips.Count} tiras";
            for (double part; (part = clock.Elapsed / time) < 1;)
            {
                if (aim.IsCompletedSuccessfully)
                {
                    if (aim.Result is not { } goal) return true;
                    const double turn = 120;
                    if (known is null) (known, from) = (clock.Elapsed, part < 0.05 ? goal : guess);
                    icon = GenieShape.Between(from, goal, (clock.Elapsed - known.Value).TotalMilliseconds / turn);
                }
                var progress = isBack ? Math.Pow(1 - part, 1.5) : part; // al volver frena al llegar
                Draw(progress);
                if (near is not null && (isBack ? GenieShape.Opacity(progress) == 255 : GenieShape.Opacity(progress) < 255)) { near(); near = null; }
                if (DwmFlush() != 0) Thread.Sleep(8);
            }
            if (!isBack) return true;
            Draw(0);
            arrived?.Invoke();
            for (var i = 0; i < 40 && OpenWindows.IsMinimized(window); i++) Thread.Sleep(10);
            Thread.Sleep(60); // hasta que se ha pintado la de verdad
            return true;
        }
        finally
        {
            foreach (var strip in strips) DwmUnregisterThumbnail(strip);
            if (stage != 0) DestroyWindow(stage);
            Volatile.Write(ref _moving, 0);
            Volatile.Write(ref _busy, 0);
        }
    }
}

/// <summary>
/// Avisa en cuanto se minimiza una ventana, en su propio hilo: el del dock puede estar pintando, y cada fotograma que se pierde es un parpadeo.
/// Lo que se haga con el aviso ocupa ese hilo.
/// </summary>
public sealed class MinimizeWatch : IDisposable
{
    private delegate void Heard(nint hook, uint what, nint window, int part, int child, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint What; public nint W, L; public uint Time; public int X, Y; public uint Extra; }
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, Heard heard, int process, uint thread, uint how);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(in Message message);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint message, nint w, nint l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    private uint _thread;

    public MinimizeWatch(Action<nint> minimized)
    {
        const uint started = 0x16;
        const int stale = 200; // ha esperado detrás de otra: ya no se ve, y animarla ahora sería tarde
        var ready = new ManualResetEventSlim();
        new Thread(() =>
        {
            Heard heard = (_, _, window, part, child, _, time) =>
            {
                if (window != 0 && part == 0 && child == 0 && unchecked(Environment.TickCount - (int)time) < stale) minimized(window);
            };
            var hook = SetWinEventHook(started, started, 0, heard, 0, 0, 2); // las propias no
            _thread = GetCurrentThreadId();
            ready.Set();
            while (GetMessageW(out var message, 0, 0, 0) > 0) DispatchMessageW(message);
            UnhookWinEvent(hook);
            GC.KeepAlive(heard);
        }) { IsBackground = true, Name = "Genio", Priority = ThreadPriority.AboveNormal }.Start();
        ready.Wait();
    }

    public void Dispose() => PostThreadMessageW(_thread, 0x12, 0, 0);
}

/// <summary>La animación con la que Windows minimiza y maximiza. Con la del dock puesta sobra: se verían las dos a la vez.</summary>
public static class WindowAnimation
{
    [StructLayout(LayoutKind.Sequential)] private struct Info { public int Size, IsOn; }
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool Ask(uint what, int size, ref Info info, uint how);

    /// <summary>Cómo está ahora mismo.</summary>
    public static bool IsOn { get { var info = new Info { Size = Marshal.SizeOf<Info>() }; return Ask(0x48, info.Size, ref info, 0) && info.IsOn != 0; } }

    /// <summary>
    /// La apaga mientras haga falta, o la deja como la tiene elegida la persona en Windows. No se guarda en ningún sitio:
    /// aunque Axentra se cerrara mal, al volver a entrar en Windows está como siempre.
    /// </summary>
    public static void Quiet(bool isQuiet, IRegistryStore registry)
    {
        var wanted = !isQuiet && registry.Get(Hive.User, @"Control Panel\Desktop\WindowMetrics", "MinAnimate") is not "0";
        if (wanted == IsOn) return;
        var info = new Info { Size = Marshal.SizeOf<Info>(), IsOn = wanted ? 1 : 0 };
        Ask(0x49, info.Size, ref info, 0);
    }
}
