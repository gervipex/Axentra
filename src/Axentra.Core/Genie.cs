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
    /// <param name="icon">Su sitio en el dock.</param>
    /// <param name="isBack">Sale del dock, en vez de entrar.</param>
    /// <param name="arrived">Al volver: trae la ventana de verdad, que sale debajo de su imagen.</param>
    /// <param name="photo">Recibe una foto pequeña para su icono; null si no se deja.</param>
    /// <param name="near">Está encima del icono y medio transparente: es cuando el icono aparece o se va, para que no se vea el hueco.</param>
    /// <returns>false si Windows no presta la imagen de esa ventana.</returns>
    public static bool Play(nint window, ScreenRect area, ScreenRect icon, DockSide side, bool isBack, TimeSpan time, Action? arrived = null, Action<WindowPicture?>? photo = null, Action? near = null)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return false;
        nint stage = 0;
        var strips = new List<nint>();
        try
        {
            const uint noRedirection = 0x200000, layered = 0x80000, noActivate = 0x8000000, tool = 0x80, top = 8, through = 0x20, popup = 0x80000000;
            const int showQuietly = 8, thinnest = 6, most = 120;
            if (!Registered.Value) throw new Win32Exception();
            var all = new ScreenRect { Left = Math.Min(area.Left, icon.Left), Top = Math.Min(area.Top, icon.Top), Right = Math.Max(area.Right, icon.Right), Bottom = Math.Max(area.Bottom, icon.Bottom) };
            stage = CreateWindowExW(noRedirection | layered | noActivate | tool | top | through, Name, "Genio de Axentra", popup, all.Left, all.Top, all.Width, all.Height, 0, 0, GetModuleHandleW(null), 0);
            if (stage == 0) throw new Win32Exception();
            SetLayeredWindowAttributes(stage, 0, 255, 2);
            if (DwmRegisterThumbnail(stage, window, out var first) != 0) return false;
            strips.Add(first);
            if (DwmQueryThumbnailSourceSize(first, out var size) != 0 || size.Width < 2 || size.Height < 2) return false;
            area = WithoutBorder(area, size.Width, size.Height);
            if (!isBack)
            {
                // Entera y cuanto antes: la de verdad ya no se ve, y cortarla en tiras lleva un momento.
                DwmUpdateThumbnailProperties(first, new Look
                {
                    What = 1 | 2 | 4 | 8 | 16, Opacity = 255, IsVisible = 1, From = new() { Right = size.Width, Bottom = size.Height },
                    To = new() { Left = area.Left - all.Left, Top = area.Top - all.Top, Right = area.Right - all.Left, Bottom = area.Bottom - all.Top },
                });
                ShowWindow(stage, showQuietly);
            }
            var long_ = side == DockSide.Bottom ? area.Height : area.Width;
            var count = Math.Clamp(long_ / thinnest, 1, most);
            while (strips.Count < count && DwmRegisterThumbnail(stage, window, out var strip) == 0) strips.Add(strip);
            void Draw(double progress)
            {
                const uint everything = 1 | 2 | 4 | 8 | 16;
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
                while (PeekMessageW(out var message, 0, 0, 0, 1)) DispatchMessageW(message);
            }
            Draw(isBack ? 1 : 0);
            ShowWindow(stage, showQuietly);
            DwmFlush();
            if (!isBack && photo is not null)
            {
                // Con la imagen entera todavía en su sitio, basta con copiar ese trozo de pantalla.
                DwmFlush();
                var shrink = WindowPicture.Grab(area, 320, 320);
                _ = Task.Run(() => photo(shrink()));
            }
            var clock = Stopwatch.StartNew();
            for (double part; (part = clock.Elapsed / time) < 1;)
            {
                var progress = isBack ? 1 - part : part;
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
            Volatile.Write(ref _busy, 0);
        }
    }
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
