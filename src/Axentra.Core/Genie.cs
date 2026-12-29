using System.Collections.Concurrent;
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

    private static readonly Pace _pace = new("genio");
    private static string _cut = "";
    /// <summary>Solo en las pruebas: cómo ha ido la última.</summary>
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

    private const uint Everything = 1 | 2 | 4 | 8 | 16;
    private static readonly ParallelOptions Hands = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };

    private const int Fewest = 270;
    private static int _most = 720, _slow;

    /// <summary>En un equipo que no llega, tiras más gruesas: mejor un borde algo menos fino que un movimiento a tirones.</summary>
    private static void Learn(int frames, TimeSpan time, int strips)
    {
        const double slowest = 30; // ms por fotograma
        if (frames < 4 || strips <= Fewest) return;
        _slow = time.TotalMilliseconds / frames > slowest ? _slow + 1 : 0;
        if (_slow < 2) return;
        (_most, _slow) = (Math.Max(Fewest, Math.Min(_most, strips) / 2), 0);
    }

    /// <summary>La ventana transparente en la que se mueve la imagen, con sus tiras.</summary>
    private sealed class Stage : IDisposable
    {
        // Más gruesas dejan los lados en escalones y las letras partidas, y se nota mucho: una ventana grande cambia de ancho casi un píxel por línea.
        private const int Thinnest = 2;
        public required nint Window { get; init; }
        public required nint Handle { get; init; }
        public required ScreenRect All { get; init; }
        public ScreenRect Area { get; private set; }
        public Extent Size { get; private set; }
        public List<nint> Strips { get; } = [];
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
                    (stage.Size, stage.Area) = (size, WithoutBorder(area, size.Width, size.Height));
                    return stage;
                }
            }
            stage.Dispose();
            return null;
        }

        /// <summary>La primera tira hace de ventana entera.</summary>
        public void Whole() => DwmUpdateThumbnailProperties(Strips[0], new Look
        {
            What = Everything, Opacity = 255, IsVisible = 1, From = new() { Right = Size.Width, Bottom = Size.Height },
            To = new() { Left = Area.Left - All.Left, Top = Area.Top - All.Top, Right = Area.Right - All.Left, Bottom = Area.Bottom - All.Top },
        });

        public void Cut(DockSide side)
        {
            var count = Math.Clamp((side == DockSide.Bottom ? Area.Height : Area.Width) / Thinnest, 1, _most);
            if (count <= Strips.Count) return;
            var made = new nint[count - Strips.Count];
            Parallel.For(0, made.Length, Hands, i => { if (DwmRegisterThumbnail(Handle, Window, out var strip) == 0) made[i] = strip; });
            Strips.AddRange(made.Where(s => s != 0));
        }

        private Look[] _drawn = [];
        private static bool Same(in Look a, in Look b) => MemoryMarshal.AsBytes(new ReadOnlySpan<Look>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<Look>(in b)));

        public void Draw(ScreenRect icon, DockSide side, double progress)
        {
            var slices = GenieShape.At(Area, icon, side, progress, Strips.Count);
            var opacity = GenieShape.Opacity(progress);
            if (_drawn.Length != slices.Length) { _drawn = new Look[slices.Length]; Array.Fill(_drawn, new Look { IsVisible = -1 }); }
            // Cada tira es una orden a Windows: entre varios hilos se dan en una fracción del tiempo.
            Parallel.ForEach(Partitioner.Create(1, Math.Max(2, slices.Length), Math.Max(32, slices.Length / Hands.MaxDegreeOfParallelism + 1)), Hands, range => { for (var i = range.Item1; i < Math.Min(range.Item2, slices.Length); i++) Place(i); });
            Place(0); // al empezar es la ventana entera, y encoge cuando ya están las demás
            void Place(int i)
            {
                var (from, to, place) = slices[i];
                var (start, end) = side == DockSide.Bottom ? ((int)Math.Round(from * Size.Height), (int)Math.Round(to * Size.Height)) : ((int)Math.Round(from * Size.Width), (int)Math.Round(to * Size.Width));
                var seen = slices[i].IsSeen && end > start;
                var look = new Look
                {
                    What = Everything, Opacity = opacity, IsVisible = seen ? 1 : 0,
                    From = side == DockSide.Bottom ? new() { Right = Size.Width, Top = start, Bottom = end } : new() { Left = start, Right = end, Bottom = Size.Height },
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
            ShowWindow(Handle, 0);
            Parallel.ForEach(Strips, Hands, strip => DwmUnregisterThumbnail(strip));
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
        if (takesPhoto) stage.Photo = Photograph(stage.Area);
        stage.Whole();
        stage.Put(window);
        stage.Cut(side);
        DwmFlush();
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
    /// <param name="arrived">Al volver: trae la ventana de verdad, que sale debajo de su imagen.</param>
    /// <param name="photo">Recibe una foto pequeña para su icono; null si no se deja.</param>
    /// <param name="near">Está encima del icono y medio transparente: es cuando el icono aparece o se va, para que no se vea el hueco. Al entrar, la imagen espera ahí a que el icono esté pintado.</param>
    /// <returns>false si Windows no presta la imagen de esa ventana.</returns>
    public static bool Play(nint window, ScreenRect area, ScreenRect screen, ScreenRect guess, Task<ScreenRect?> aim, DockSide side, bool isBack, TimeSpan time, Action? arrived = null, Action<WindowPicture?>? photo = null, Func<Task>? near = null)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return false;
        Volatile.Write(ref _moving, window);
        var born = Stopwatch.StartNew();
        Late = null;
        Stage? stage = null;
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
            stage.Cut(side);
            var cut = born.ElapsedMilliseconds - shown;
            if (isBack)
            {
                stage.Draw(guess, side, 1);
                stage.Show();
                DwmFlush();
            }
            // Si no estaba preparada se hace ahora: en los primeros fotogramas la ventana está casi entera.
            else if (photo is not null) _ = (stage.Photo ?? Photograph(stage.Area)).ContinueWith(taken => { if (taken.IsCompletedSuccessfully) photo(taken.Result); }, System.Threading.Tasks.TaskScheduler.Default);
            var clock = Stopwatch.StartNew();
            // Lo que ha tardado en salir ya cuenta: sigue por donde iría.
            var late = isBack || wasReady ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Math.Min(born.ElapsedMilliseconds, time.TotalMilliseconds * 0.12));
            var (known, from) = ((TimeSpan?)null, guess);
            if (!isBack && born.ElapsedMilliseconds > 60) Late = $"{shown} ms hasta verse y {born.ElapsedMilliseconds} hasta moverse, {stage.Strips.Count} tiras{(wasReady ? ", preparada" : "")}";
            var icon = guess;
            const double held = 0.94, longest = 1.6; // aún se ve, y no espera para siempre
            var landed = Task.CompletedTask;
            var frames = 0;
            for (double part; (part = (clock.Elapsed + late) / time) < (landed.IsCompleted ? 1 : longest);)
            {
                if (aim.IsCompletedSuccessfully)
                {
                    if (aim.Result is not { } goal) return true;
                    const double turn = 120;
                    if (known is null) (known, from) = (clock.Elapsed, part < 0.05 ? goal : guess);
                    icon = GenieShape.Between(from, goal, (clock.Elapsed - known.Value).TotalMilliseconds / turn);
                }
                var progress = isBack ? Math.Pow(1 - part, 1.5) : Math.Min(part, landed.IsCompleted ? 1 : held); // al volver frena al llegar
                _pace.Begin();
                stage.Draw(icon, side, progress);
                _pace.End();
                if (near is not null && (isBack ? GenieShape.Opacity(progress) == 255 : GenieShape.Opacity(progress) < 255)) { var going = near(); near = null; if (!isBack) landed = Settle(going); }
                if (DwmFlush() != 0) Thread.Sleep(8);
                frames++;
            }
            Learn(frames, clock.Elapsed, stage.Strips.Count);
            _cut = $"; {stage.Strips.Count} tiras, cortadas en {cut} ms";
            if (!isBack) return true;
            stage.Draw(icon, side, 0);
            arrived?.Invoke();
            for (var i = 0; i < 40 && OpenWindows.IsMinimized(window); i++) Thread.Sleep(10);
            Thread.Sleep(60); // hasta que se ha pintado la de verdad
            return true;
        }
        finally
        {
            Paced = _pace.Finish() is { } pace ? pace + _cut : null;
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
