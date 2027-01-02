using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>
/// Lleva una ventana al dock, o la trae, como el genio que entra en su lámpara. Lo que se mueve es su imagen, que dobla la tarjeta gráfica entera y de una vez;
/// si no puede, la que guarda Windows, cortada en tiras. La ventana de verdad no se toca.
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
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint how);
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
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetFrame(nint window, int attribute, out ScreenRect value, int size);

    private const string Name = "Axentra.Genio";
    private static readonly Procedure Answer = (window, message, w, l) => message switch
    {
        0x14 => 1, // el fondo se queda sin pintar: transparente
        0x84 => -1, // el ratón pasa de largo
        _ => DefWindowProcW(window, message, w, l),
    };
    private static readonly Lazy<bool> Registered = new(() => RegisterClassExW(new Kind { Size = Marshal.SizeOf<Kind>(), Procedure = Marshal.GetFunctionPointerForDelegate(Answer), Module = GetModuleHandleW(null), Name = Name }) != 0);

    /// <summary>Una ventana transparente y vacía que ocupa esa zona, delante de todo y que el ratón atraviesa. 0 si no se puede.</summary>
    internal static nint BlankSheet(ScreenRect all) => Registered.Value ? Sheet.Blank(all) : 0;

    private static int _busy;
    /// <summary>Ya hay una moviéndose. Las demás van sin animación: al bajar todas a la vez serían demasiadas.</summary>
    public static bool IsBusy => Volatile.Read(ref _busy) != 0;

    /// <summary>Espera a que acabe la que se esté moviendo. false si no acaba a tiempo.</summary>
    public static bool WaitFree(TimeSpan longest)
    {
        for (var clock = Stopwatch.StartNew(); IsBusy; Thread.Sleep(5)) if (clock.Elapsed > longest) return false;
        return true;
    }

    private static nint _moving;
    /// <summary>La ventana que va o viene ahora mismo.</summary>
    public static nint Moving => Volatile.Read(ref _moving);

    private static int _turn;
    /// <summary>La que se está moviendo da la vuelta a mitad de camino. false si no es esa.</summary>
    public static bool Turn(nint window)
    {
        if (!IsBusy || Moving != window) return false;
        Interlocked.Exchange(ref _turn, 1);
        return true;
    }

    /// <summary>La última ha acabado en su icono, y no en la pantalla.</summary>
    public static bool IsInside { get; private set; }

    /// <summary>Lo que ha tardado la última en arrancar, si ha sido mucho.</summary>
    public static string? Late { get; private set; }

    private static readonly Pace _pace = new("genio", isAlways: true);
    private static string _cut = "";
    /// <summary>Cómo ha ido la última. En las pruebas, siempre; si no, solo cuando ha dado tirones.</summary>
    public static string? Paced { get; private set; }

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

    /// <summary>
    /// Lo que se ve de una maximizada: sobresale unos puntos por cada lado, y ahí lo que hay es de la barra o de la pantalla vecina. En la imagen saldría como una raya.
    /// </summary>
    public static ScreenRect WithoutOverhang(ScreenRect area, ScreenRect screen, ScreenRect work)
    {
        const int thickest = 24;
        // Si tapa también la barra es que el programa lo quiere así: entonces solo cuenta la pantalla.
        static int Edge(int own, int work, int screen, int way) => (own - work) * way is > 0 and <= thickest ? work : (own - screen) * way > 0 ? screen : own;
        return new() { Left = Edge(area.Left, work.Left, screen.Left, -1), Top = Edge(area.Top, work.Top, screen.Top, -1), Right = Edge(area.Right, work.Right, screen.Right, 1), Bottom = Edge(area.Bottom, work.Bottom, screen.Bottom, 1) };
    }

    /// <summary>Maximizada, o minimizada desde así.</summary>
    private static bool IsLarge(nint window)
    {
        const int maximizes = 2;
        var place = new Placement { Size = Marshal.SizeOf<Placement>() };
        return IsZoomed(window) || OpenWindows.IsMinimized(window) && GetWindowPlacement(window, ref place) && (place.Flags & maximizes) != 0;
    }

    private static ScreenRect Seen(nint window, ScreenRect area)
    {
        return IsLarge(window) && Monitor.All().FirstOrDefault(s => s.Holds(area)) is { } screen ? WithoutOverhang(area, screen.Area, screen.Work) : area;
    }

    private const uint Everything = 1 | 2 | 4 | 8 | 16;

    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint which);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out ScreenRect area);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    /// <summary>Las imágenes de las que están en el dock.</summary>
    private static readonly KeptPictures Kept = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes < 12L << 30 ? new(6, 12 << 20) : new(); // con poca memoria, menos

    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint window, int what);

    /// <summary>Una capa transparente que lo tapa todo y deja pasar el ratón, como la de los programas de la tarjeta gráfica: delante, pero no se ve.</summary>
    private static bool IsVeil(nint window, ScreenRect area)
    {
        const int look = -20, clear = 0x80000 | 0x20;
        return (GetWindowLongW(window, look) & clear) == clear && GetWindowRect(window, out var over) && over.Left <= area.Left && over.Right >= area.Right && over.Top <= area.Top && over.Bottom >= area.Bottom;
    }

    /// <summary>Hay algo delante de esa ventana, aunque sea un trozo: el dock, por ejemplo.</summary>
    private static bool IsCovered(nint window, ScreenRect area)
    {
        const uint above = 3;
        const int cloaked = 14, most = 500;
        var next = GetWindow(window, above);
        for (var i = 0; next != 0 && i < most; i++, next = GetWindow(next, above))
            if (IsWindowVisible(next) && !IsVeil(next, area) && GetWindowRect(next, out var over) && over.Left < area.Right && over.Right > area.Left && over.Top < area.Bottom && over.Bottom > area.Top
                && (DwmGetWindowAttribute(next, cloaked, out var hidden, 4) != 0 || hidden == 0)) return true;
        return false;
    }

    /// <summary>La parte de la ventana que cabe en las pantallas, o null si una buena parte queda fuera: de eso no hay imagen.</summary>
    public static ScreenRect? Inside(ScreenRect area, IReadOnlyList<ScreenRect> screens)
    {
        const int least = 16;
        if (screens.Count == 0) return null;
        var all = new ScreenRect { Left = Math.Max(area.Left, screens.Min(s => s.Left)), Top = Math.Max(area.Top, screens.Min(s => s.Top)), Right = Math.Min(area.Right, screens.Max(s => s.Right)), Bottom = Math.Min(area.Bottom, screens.Max(s => s.Bottom)) };
        return all.Width > 1 && all.Height > 1 && area.Width - all.Width <= least && area.Height - all.Height <= least ? all : null;
    }

    private static double CornerOf(nint window) => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && !IsLarge(window) ? 8 * Math.Max(96, GetDpiForWindow(window)) / 96.0 : 0;

    private sealed record Shot(FullPicture Picture, GenieCanvas Canvas, ScreenRect Area);

    /// <param name="isThere">Aún está la ventana de verdad: si hay algo delante se le pide a ella, y si se va a mitad, la foto sería de lo de detrás y no vale.</param>
    private static Shot? Shoot(nint window, ScreenRect area, bool isThere = false, bool isCovered = false)
    {
        // Con la memoria llena no cabe la imagen: la ventana se va sin ella, pero no pasa nada más.
        try { return TakeShot(window, area, isThere, isCovered); }
        catch (OutOfMemoryException) { return null; }
    }

    private static Shot? TakeShot(nint window, ScreenRect area, bool isThere, bool isCovered)
    {
        // Con un buen trozo fuera de las pantallas solo ella misma puede darla entera, y solo mientras no se ha ido.
        var inside = Inside(area, [.. Monitor.All().Select(m => m.Area)]);
        if ((inside ?? (isThere ? area : null)) is not { } seen || (isCovered || inside is null ? FullPicture.Ask(window, seen) : FullPicture.Take(window, seen)) is not { } picture) return null;
        if (isThere && OpenWindows.IsMinimized(window)) return null;
        const double border = 2;
        if (CornerOf(window) > 0) picture.Trim((int)Math.Ceiling(border * Math.Max(96, GetDpiForWindow(window)) / 96));
        return GenieCanvas.Of(picture) is { } canvas ? new(picture, canvas, seen) : null;
    }

    /// <summary>La ventana transparente en la que pinta la tarjeta gráfica.</summary>
    private sealed class Sheet(nint handle, Shot shot, double corner) : IDisposable
    {
        /// <summary>La ventana, aún vacía. Se puede ir creando mientras llega su imagen.</summary>
        public static nint Blank(ScreenRect all)
        {
            const uint noRedirection = 0x200000, layered = 0x80000, noActivate = 0x8000000, tool = 0x80, top = 8, through = 0x20, popup = 0x80000000;
            var handle = CreateWindowExW(noRedirection | layered | noActivate | tool | through | top, Name, "Genio de Axentra", popup, all.Left, all.Top, all.Width, all.Height, 0, 0, GetModuleHandleW(null), 0);
            if (handle != 0) SetLayeredWindowAttributes(handle, 0, 255, 2);
            return handle;
        }

        public static Sheet? Open(Shot shot, ScreenRect all, double corner, nint blank = 0)
        {
            var handle = blank != 0 ? blank : Blank(all);
            if (handle != 0 && shot.Canvas.Attach(handle, all)) return new(handle, shot, corner);
            if (handle != 0) DestroyWindow(handle);
            shot.Canvas.Dispose();
            return null;
        }

        public FullPicture Picture => shot.Picture;

        public void Draw(ScreenRect icon, DockSide side, double progress)
        {
            shot.Canvas.Draw(GenieShape.Curve(shot.Area, icon, side, progress), corner);
            while (PeekMessageW(out var message, handle, 0, 0, 1)) DispatchMessageW(message);
        }

        public void Show() => ShowWindow(handle, 8);
        public void Vanish() => SetLayeredWindowAttributes(handle, 0, 0, 2);

        public void Dispose()
        {
            ShowWindow(handle, 0);
            shot.Canvas.Dispose();
            DestroyWindow(handle);
        }
    }

    /// <summary>La ventana transparente en la que se mueve la imagen, con sus tiras.</summary>
    private sealed class Stage : IDisposable
    {
        // Solo cuando la tarjeta gráfica no puede: dejan escalones, y más finas llegarían a la pantalla en fotogramas distintos.
        private const int Thinnest = 8, Most = 64;
        public required nint Window { get; init; }
        public required nint Handle { get; init; }
        public required ScreenRect All { get; init; }
        public ScreenRect Area { get; private set; }
        /// <summary>El trozo que se usa de la imagen que da Windows.</summary>
        private ScreenRect Source { get; set; }
        public List<nint> Strips { get; } = [];
        /// <summary>Su imagen entera, ya en la tarjeta gráfica. Quien la usa la quita de aquí.</summary>
        public Task<Shot?>? Early { get; set; }

        /// <summary>Su foto, hecha antes de moverla.</summary>
        public Task<WindowPicture?>? Photo { get; set; }

        /// <returns>null si Windows no presta la imagen de esa ventana.</returns>
        public static Stage? Open(nint window, ScreenRect area, ScreenRect screen, bool isTop)
        {
            const uint noRedirection = 0x200000, layered = 0x80000, noActivate = 0x8000000, tool = 0x80, top = 8, through = 0x20, popup = 0x80000000;
            if (!Registered.Value) throw new Win32Exception();
            var all = new ScreenRect { Left = Math.Min(area.Left, screen.Left), Top = Math.Min(area.Top, screen.Top), Right = Math.Max(area.Right, screen.Right), Bottom = Math.Max(area.Bottom, screen.Bottom) };
            var handle = CreateWindowExW(noRedirection | layered | noActivate | tool | through | (isTop ? top : 0), Name, "Genio de Axentra", popup, all.Left, all.Top, all.Width, all.Height, 0, 0, GetModuleHandleW(null), 0);
            if (handle == 0) throw new Win32Exception();
            SetLayeredWindowAttributes(handle, 0, 255, 2);
            var stage = new Stage { Window = window, Handle = handle, All = all };
            if (DwmRegisterThumbnail(handle, window, out var first) == 0)
            {
                stage.Strips.Add(first);
                if (DwmQueryThumbnailSourceSize(first, out var size) == 0 && size is { Width: > 1, Height: > 1 })
                {
                    stage.Fit(area, size);
                    return stage;
                }
            }
            stage.Dispose();
            return null;
        }

        private ScreenRect _whole;
        private ScreenRect? _frame; // lo que se ve de ella; minimizada ya no se puede preguntar
        private void Fit(ScreenRect area, Extent size)
        {
            _whole = area;
            var isAway = OpenWindows.IsMinimized(Window);
            if (!isAway && DwmGetFrame(Window, 9, out var frame, Marshal.SizeOf<ScreenRect>()) == 0 && frame.Width > 1 && frame.Height > 1 && frame.Left >= area.Left && frame.Top >= area.Top && frame.Right <= area.Right && frame.Bottom <= area.Bottom) _frame = frame;
            var whole = WithoutBorder(area, size.Width, size.Height);
            // De una minimizada, Windows la da corrida: empieza en el borde invisible de la izquierda.
            var (skip, above) = (isAway ? whole.Left - area.Left : 0, 0);
            var (wide, tall) = ((double)(size.Width - skip) / whole.Width, (double)size.Height / whole.Height);
            // Las que se dibujan su propio marco la dan con el borde invisible incluido.
            if (_frame is { } seen && (seen.Width < area.Width || seen.Height < area.Height) && size.Width == area.Width && size.Height == area.Height) (whole, skip, above) = (seen, seen.Left - area.Left, seen.Top - area.Top);
            Area = Seen(Window, whole);
            Source = new()
            {
                Left = skip + (int)Math.Round((Area.Left - whole.Left) * wide), Right = skip + (int)Math.Round((Area.Right - whole.Left) * wide),
                Top = above + (int)Math.Round((Area.Top - whole.Top) * tall), Bottom = above + (int)Math.Round((Area.Bottom - whole.Top) * tall),
            };
        }

        /// <summary>Se preparó con la ventana a la vista y ya se ha ido: Windows da su imagen de otra manera.</summary>
        public void Refit()
        {
            if (DwmQueryThumbnailSourceSize(Strips[0], out var size) != 0 || size is not { Width: > 1, Height: > 1 }) return;
            Fit(_whole, size);
            Whole();
        }

        /// <summary>La primera tira hace de ventana entera.</summary>
        public void Whole() => DwmUpdateThumbnailProperties(Strips[0], new Look
        {
            What = Everything, Opacity = 255, IsVisible = 1, From = Source,
            To = new() { Left = Area.Left - All.Left, Top = Area.Top - All.Top, Right = Area.Right - All.Left, Bottom = Area.Bottom - All.Top },
        });

        public void Cut(DockSide side)
        {
            var count = Math.Clamp((side == DockSide.Bottom ? Area.Height : Area.Width) / Thinnest, 1, Most);
            while (Strips.Count < count && DwmRegisterThumbnail(Handle, Window, out var strip) == 0) Strips.Add(strip);
        }

        private Look[] _drawn = [];
        private static bool Same(in Look a, in Look b) => MemoryMarshal.AsBytes(new ReadOnlySpan<Look>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<Look>(in b)));

        public void Draw(ScreenRect icon, DockSide side, double progress)
        {
            var slices = GenieShape.At(Area, icon, side, progress, Strips.Count);
            if (_drawn.Length != slices.Length) { _drawn = new Look[slices.Length]; Array.Fill(_drawn, new Look { IsVisible = -1 }); }
            for (var i = slices.Length - 1; i >= 0; i--) Place(i); // la primera, que al empezar es la ventana entera, encoge cuando ya están las demás
            void Place(int i)
            {
                var (from, to, place) = slices[i];
                var (start, end) = side == DockSide.Bottom ? (Source.Top + (int)Math.Round(from * Source.Height), Source.Top + (int)Math.Round(to * Source.Height)) : (Source.Left + (int)Math.Round(from * Source.Width), Source.Left + (int)Math.Round(to * Source.Width));
                var seen = slices[i].IsSeen && end > start;
                var look = new Look
                {
                    What = Everything, Opacity = 255, IsVisible = seen ? 1 : 0,
                    From = side == DockSide.Bottom ? Source with { Top = start, Bottom = end } : Source with { Left = start, Right = end },
                    To = new() { Left = place.Left - All.Left, Top = place.Top - All.Top, Right = place.Right - All.Left, Bottom = place.Bottom - All.Top },
                };
                // Las que ya han entrado, o aún no se mueven, se quedan como estaban.
                if (look.IsVisible == _drawn[i].IsVisible && (look.IsVisible == 0 || Same(look, _drawn[i]))) return;
                _drawn[i] = look;
                DwmUpdateThumbnailProperties(Strips[i], look);
            }
            while (PeekMessageW(out var message, Handle, 0, 0, 1)) DispatchMessageW(message);
        }

        public void Show() => ShowWindow(Handle, 8);

        /// <summary>Justo debajo de la suya, o por encima de todas.</summary>
        public void Put(nint below) => SetWindowPos(Handle, below, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x40);

        public void Dispose()
        {
            Early?.ContinueWith(shot => { if (shot.IsCompletedSuccessfully) shot.Result?.Canvas.Dispose(); });
            foreach (var strip in Strips) DwmUnregisterThumbnail(strip);
            DestroyWindow(Handle);
        }
    }

    // Solo la toca el hilo del genio.
    private static Stage? _armed;

    /// <summary>
    /// Se va a minimizar: pone ya su imagen justo detrás, donde no se ve. Cuando la de verdad desaparece, la imagen está en su sitio y no hay parpadeo.
    /// Se llama en el mismo hilo que luego la mueve.
    /// </summary>
    public static void Arm(nint window, ScreenRect area, ScreenRect screen, DockSide side, bool takesPhoto)
    {
        if (_armed?.Window == window || IsBusy) return;
        Disarm();
        if (Stage.Open(window, area, screen, isTop: false) is not { } stage) return;
        _armed = stage;
        stage.Whole();
        stage.Put(window);
        DwmFlush();
        // Ahora, que aún está: al irse, la de detrás pasa delante y la foto podría ser la suya.
        var isCovered = IsCovered(window, stage.Area);
        stage.Early = Task.Run(() => Shoot(window, stage.Area, isThere: true, isCovered));
        if (isCovered && takesPhoto) stage.Photo = Photograph(stage.Area);
    }

    /// <summary>Espera un momento a que su foto esté hecha, con la ventana aún a la vista.</summary>
    public static void WaitPicture()
    {
        const int longest = 80;
        _armed?.Early?.Wait(longest);
    }

    // Leer la pantalla hace esperar a la tarjeta gráfica: va por su lado.
    private static Task<WindowPicture?> Photograph(ScreenRect area) => Task.Run(() => WindowPicture.Grab(area, 320, 320)());

    /// <summary>Al final no se ha minimizado.</summary>
    public static void Disarm()
    {
        _armed?.Dispose();
        _armed = null;
    }

    /// <summary>El dock ya lo ha pintado, pero hasta que Windows lo enseña pasa algún fotograma más.</summary>
    private static async Task Settle(Task painted)
    {
        await painted.ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
    }

    /// <summary>Se llama fuera del hilo de la ventana y vuelve al terminar.</summary>
    /// <param name="area">Dónde estaba la ventana, o dónde va a salir.</param>
    /// <param name="screen">La pantalla en la que está.</param>
    /// <param name="guess">Más o menos dónde está su sitio en el dock: sale hacia ahí sin esperar.</param>
    /// <param name="aim">Dice el sitio exacto; puede tardar, y la ventana corrige el rumbo por el camino. null si no va a ningún sitio.</param>
    /// <param name="isBack">Sale del dock, en vez de entrar.</param>
    /// <param name="arrived">Si acaba en la pantalla: trae la ventana de verdad, que sale debajo de su imagen.</param>
    /// <param name="photo">Recibe una foto pequeña para su icono; null si no se deja.</param>
    /// <param name="near">Está encima del icono: es cuando el icono aparece o se va, para que no se vea el hueco. Al entrar se avisa un poco antes de que se transparente, y la imagen espera ahí a que el icono esté pintado. Recibe true si entra.</param>
    /// <returns>false si Windows no presta la imagen de esa ventana.</returns>
    public static bool Play(nint window, ScreenRect area, ScreenRect screen, ScreenRect guess, Task<ScreenRect?> aim, DockSide side, bool isBack, TimeSpan time, Action? arrived = null, Action<WindowPicture?>? photo = null, Func<bool, Task>? near = null)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return false;
        Interlocked.Exchange(ref _turn, 0);
        IsInside = false;
        Volatile.Write(ref _moving, window);
        var born = Stopwatch.StartNew();
        Late = null;
        Stage? stage = null;
        Sheet? sheet = null;
        // Si Windows o la tarjeta gráfica se paran a mitad, la imagen no se puede quedar encima de la pantalla: se hace invisible desde fuera de este hilo.
        using var guard = new Timer(_ =>
        {
            if (stage is { Handle: var held }) SetLayeredWindowAttributes(held, 0, 0, 2);
            sheet?.Vanish();
        }, null, time + TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
        try
        {
            var wasReady = false;
            if (!isBack)
            {
                if (_armed?.Window == window) (stage, _armed, wasReady) = (_armed, null, true);
                else Disarm();
            }
            const nint topmost = -1;
            if (wasReady) stage!.Put(topmost);
            else if ((stage = Stage.Open(window, area, screen, isTop: true)) is null) return false;
            if (!wasReady && !isBack)
            {
                // Entera y cuanto antes: la de verdad ya no se ve, y cortarla lleva un momento.
                stage.Whole();
                stage.Show();
            }
            var shown = born.ElapsedMilliseconds;
            var corner = CornerOf(window);
            if (isBack)
            {
                if (Kept.Take(window) is { } old && GenieCanvas.Of(old) is { } canvas) sheet = Sheet.Open(new(old, canvas, stage.Area), stage.All, corner);
            }
            else
            {
                const int patience = 110; // la ventana sigue a la vista, y en tiras se vería peor que un poco más tarde
                var early = stage.Early;
                Shot? shot = null;
                var blank = Sheet.Blank(stage.All);
                if (early is not null && early.Wait(patience)) (shot, stage.Early) = (early.Result, null);
                if (shot is null)
                {
                    // La suya se pone encima de todo y entera, pero en esa pantalla tarda en verse: antes de tiempo, la foto sería de la ventana de detrás.
                    const int frames = 3;
                    if (wasReady) stage.Refit();
                    using var own = new ScreenBeat(stage.Area);
                    for (var i = 0; i < frames; i++) own.Wait();
                    DwmFlush();
                    shot = Shoot(window, stage.Area);
                }
                if (shot is not null) sheet = Sheet.Open(shot, stage.All, corner, blank);
                else if (blank != 0) DestroyWindow(blank);
            }
            if (sheet is null) stage.Cut(side);
            void Draw(ScreenRect icon, double progress) { if (sheet is null) stage.Draw(icon, side, progress); else sheet.Draw(icon, side, progress); }
            if (isBack)
            {
                Draw(guess, 1);
                if (sheet is null) stage.Show(); else sheet.Show();
                DwmFlush();
            }
            else if (sheet is not null)
            {
                sheet.Draw(guess, side, 0);
                sheet.Show();
                // Las dos están en el mismo sitio hasta que la nueva se ve seguro, y solo entonces empieza a moverse: si no, se verían dos ventanas.
                DwmFlush();
                DwmFlush();
                ShowWindow(stage.Handle, 0);
            }
            var cut = born.ElapsedMilliseconds - shown;
            // Si no estaba preparada se hace ahora: en los primeros fotogramas la ventana está casi entera.
            if (!isBack && photo is not null) _ = (sheet is { Picture: var whole } ? Task.Run(() => (WindowPicture?)whole.Small(320)) : stage.Photo ?? Photograph(stage.Area)).ContinueWith(taken => { if (taken.IsCompletedSuccessfully) photo(taken.Result); }, System.Threading.Tasks.TaskScheduler.Default);
            var clock = Stopwatch.StartNew();
            // Lo que ha tardado en salir ya cuenta: sigue por donde iría.
            var late = isBack || wasReady ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Math.Min(born.ElapsedMilliseconds, time.TotalMilliseconds * 0.12));
            var (known, from) = ((TimeSpan?)null, guess);
            if (!isBack && born.ElapsedMilliseconds > 60) Late = $"{shown} ms hasta verse y {born.ElapsedMilliseconds} hasta moverse, {(sheet is null ? "en tiras" : "entera")}{(wasReady ? ", preparada" : "")}";
            var icon = guess;
            const double held = 0.86, close = 0.5, leaves = 0.85; // mientras su icono no está pintado aún se ve un buen trozo
            var patient = time * 0.6; // y no espera para siempre
            var landed = Task.CompletedTask;
            var wasAway = false;
            var (isInward, isInIcon, part, last) = (!isBack, isBack, isBack ? 1.0 : late / time, TimeSpan.Zero);
            using var beat = new ScreenBeat(area);
            while (true)
            {
                // Cuenta el tiempo que ha pasado, no los fotogramas. Si han pulsado otra vez, da la vuelta desde donde va.
                var passed = clock.Elapsed - last;
                last += passed;
                if (Interlocked.Exchange(ref _turn, 0) != 0) isInward = !isInward;
                part += passed / time * (isInward ? 1 : -1);
                if (isInward && part > held && !landed.IsCompleted)
                {
                    part = held;
                    if ((patient -= passed) <= TimeSpan.Zero) landed = Task.CompletedTask;
                }
                if (isInward ? part >= 1 : part <= 0) break;
                // Ha vuelto por otro lado, con el teclado por ejemplo: ya está en su sitio, y su imagen sobra.
                if (OpenWindows.IsMinimized(window)) wasAway = true; else if (wasAway) return true;
                if (aim.IsCompletedSuccessfully)
                {
                    if (aim.Result is not { } goal) return true;
                    const double turn = 120;
                    if (known is null) (known, from) = (clock.Elapsed, !isBack && part < 0.05 ? goal : guess);
                    icon = GenieShape.Between(from, goal, (clock.Elapsed - known.Value).TotalMilliseconds / turn);
                }
                _pace.Begin();
                Draw(icon, part);
                _pace.End();
                if (near is not null && isInward != isInIcon && (isInward ? part > close : part < leaves))
                {
                    isInIcon = isInward;
                    var going = near(isInward);
                    if (isInward) landed = Settle(going);
                }
                beat.Wait();
            }
            _cut = $"; {(sheet is null ? $"{stage.Strips.Count} tiras" : "entera")}, {(beat.IsOwn ? "al paso de su pantalla" : "al paso de Windows")}, lista en {cut} ms{(GenieCanvas.Trouble is { } trouble ? $" ({trouble})" : "")}";
            if (isInward)
            {
                IsInside = true;
                DwmFlush(); // el icono ya pintado, a la vista antes de quitar la imagen
                // Para cuando vuelva. Encogerla lleva un momento y ya no hay prisa.
                if (sheet?.Picture is { } picture) _ = Task.Run(() => { Kept.Forget(w => !IsWindow(w)); Kept.Keep(window, picture); });
                if (Interlocked.Exchange(ref _turn, 0) != 0) { IsInside = false; arrived?.Invoke(); } // la han llamado justo al llegar
                return true;
            }
            Draw(icon, 0);
            arrived?.Invoke();
            for (var i = 0; i < 40 && OpenWindows.IsMinimized(window); i++) Thread.Sleep(10);
            Thread.Sleep(60); // hasta que se ha pintado la de verdad
            return true;
        }
        finally
        {
            Paced = _pace.Finish() is { } pace ? pace + _cut : null;
            sheet?.Dispose();
            stage?.Dispose();
            Volatile.Write(ref _moving, 0);
            Volatile.Write(ref _busy, 0);
        }
    }
}

/// <summary>
/// Avisa en cuanto se minimiza una ventana, en su propio hilo: el del dock puede estar pintando, y cada fotograma que se pierde es un parpadeo.
/// Lo que se haga con los avisos ocupa ese hilo. Antes avisa de que se ha apretado algo en una ventana, que puede ser su botón de minimizar.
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

    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    [DllImport("user32.dll")] private static extern nint SetTimer(nint window, nint id, uint time, Ring? ring);
    [DllImport("user32.dll")] private static extern bool KillTimer(nint window, nint id);
    private delegate void Ring(nint window, uint message, nint id, uint time);

    private uint _thread;
    private const uint Asked = 0x8001;
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _asked = [];

    /// <summary>Hace algo en el hilo de los avisos.</summary>
    public void Run(Action action)
    {
        _asked.Enqueue(action);
        PostThreadMessageW(_thread, Asked, 0, 0);
    }

    /// <param name="minimized">Se acaba de minimizar.</param>
    /// <param name="pressed">Se ha apretado el ratón en esa ventana.</param>
    /// <param name="released">Se ha soltado hace un momento, o se está moviendo la ventana: si no se ha minimizado, ya no va a hacerlo.</param>
    public MinimizeWatch(Action<nint> minimized, Action<nint> pressed, Action released)
    {
        const uint started = 0x16, held = 8, freed = 9, moves = 10, root = 2, patience = 350;
        const int stale = 200; // ha esperado detrás de otra: ya no se ve, y animarla ahora sería tarde
        var ready = new ManualResetEventSlim();
        new Thread(() =>
        {
            Heard heard = (_, _, window, part, child, _, time) =>
            {
                if (window != 0 && part == 0 && child == 0 && unchecked(Environment.TickCount - (int)time) < stale) minimized(window);
            };
            nint timer = 0;
            Ring late = (_, _, id, _) => { KillTimer(0, id); timer = 0; released(); };
            Heard touched = (_, what, window, _, _, _, _) =>
            {
                if (timer != 0) { KillTimer(0, timer); timer = 0; }
                if (what == held) { if (window != 0) pressed(GetAncestor(window, root)); }
                else if (what == freed) timer = SetTimer(0, 0, patience, late); // primero se suelta y luego se minimiza
                else released();
            };
            var hook = SetWinEventHook(started, started, 0, heard, 0, 0, 2); // las propias no
            var hands = SetWinEventHook(held, moves, 0, touched, 0, 0, 2);
            _thread = GetCurrentThreadId();
            ready.Set();
            while (GetMessageW(out var message, 0, 0, 0) > 0)
            {
                if (message is { Window: 0, What: Asked }) { while (_asked.TryDequeue(out var action)) action(); }
                else DispatchMessageW(message);
            }
            UnhookWinEvent(hook);
            UnhookWinEvent(hands);
            released();
            GC.KeepAlive((heard, touched, late));
        }) { IsBackground = true, Name = "Genio", Priority = ThreadPriority.Highest }.Start();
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
