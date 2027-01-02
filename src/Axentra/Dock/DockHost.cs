using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Lo que sigue al cerrar la ventana de Axentra: dock, lanzador y teclas. Al salir lo devuelve todo.</summary>
public sealed class DockHost(Action shutdown)
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly KeyRouter _router = new();
    private KeyHook? _hook;
    private Mutex? _running;
    private readonly List<Surface> _surfaces = [];
    private IReadOnlyList<Core.Monitor> _screens = [];
    private LaunchpadWindow? _launchpad;
    private DateTime _keysRead;
    private readonly SemaphoreSlim _turn = new(1);
    private DateTime _taskbarUntil, _wallpaperRead;
    private readonly BarReader _barReader = new();
    private readonly DateWidget _date = new();
    private readonly DeskCards _cards = new();
    private readonly Weather _weather = new();
    private bool _hidesTaskbar, _reading;
    private string _barHides = DockSettings.InFullScreen;
    private DockSettings _shown = new();
    private IReadOnlyList<OpenWindow> _around = [];

    /// <summary>El dock y la barra de una pantalla.</summary>
    private sealed class Surface(Core.Monitor screen, DockWindow dock)
    {
        public Core.Monitor Screen { get; } = screen;
        public DockWindow Dock { get; } = dock;
        public TopBarWindow? Bar { get; set; }
        /// <summary>Juego o vídeo que la ocupa entera; 0 si no hay.</summary>
        public nint Cover { get; set; }
        /// <summary>Es un juego: ahí la barra no sale ni con el ratón arriba.</summary>
        public bool IsGame { get; set; }
        /// <summary>Ventana maximizada para la que se han apartado el dock y la barra; 0 si no hay.</summary>
        public nint Maximized { get; set; }

        public void Close()
        {
            Dock.Close();
            Bar?.Close();
        }
    }

    public async void Start(bool atLogin)
    {
        _running = new Mutex(true, DockControl.RunningName, out var first);
        if (!first) { Dispatcher.UIThread.Post(shutdown); return; } // antes de arrancar del todo no se puede cerrar
        Recovery.Start();
        CalmKeeper.KeepSmooth();
        _ = Task.Delay(3000).ContinueWith(_ => GenieCanvas.Warm(), TaskScheduler.Default);
        WindowAnimation.Quiet(false, Services.Registry); // si la última vez se cerró mal, sigue apagada
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, DockControl.QuitName);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.UIThread.Post(Quit), null, Timeout.Infinite, true);
        // Al apagar el PC también se devuelve la barra de Windows.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { _calm.Dispose(); QuietWindows(false); Banners.GiveBack(); DockControl.LeaveTaskbar(); };

        var reload = new EventWaitHandle(false, EventResetMode.AutoReset, DockControl.ReloadName);
        ThreadPool.RegisterWaitForSingleObject(reload, (_, _) => Dispatcher.UIThread.Post(() => _ = ReloadAsync()), null, Timeout.Infinite, false);
        if (atLogin) _ = OpenWaitingAsync();
        Presence.Start(Quit);
        await ReloadAsync(atLogin);
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        _host = this;
        _watch = new(OnWindows, OnFront, OnMinimized);
        NoticeBoard.Arrived += OnNotices;
        ReminderBook.Due += OnReminders;
        NoticeToast.Later = OnLater;
        await ReminderBook.OpenAsync();
        Update();
        await LaunchpadModel.PreloadAsync();
        DispatcherTimer.RunOnce(FreeMemory, TimeSpan.FromSeconds(8)); // lo que ha hecho falta solo para arrancar
    }

    /// <summary>Pone o quita cada parte según las opciones guardadas, sin cerrar lo que no cambia.</summary>
    private async Task ReloadAsync(bool atLogin = false)
    {
        await _turn.WaitAsync();
        try
        {
            Services.ReloadLook();
            var saved = DockSettings.Load(Services.DockFile);
            if (saved is { IsBar: true, Enabled: true, HasSeenVivid: false }) saved = DockSettings.Change(Services.DockFile, s => s.TakeVivid());
            if (saved is { Enabled: true, HasSeenGenie: false }) saved = DockSettings.Change(Services.DockFile, s => s.TakeGenie());
            if (saved is { Enabled: true, HasSeenPlain: false }) saved = DockSettings.Change(Services.DockFile, s => s.TakePlain());
            Materials.Load(saved);
            Backdrop.Kind = Materials.Bars?.Glass ?? (saved.IsBar ? GlassKind.Bar : saved.DockKind);
            // Al entrar en Windows el dock no espera al fondo, que puede tardar: el cristal se pinta en cuanto se lee.
            if (atLogin) _ = ReadWallpaperAsync();
            else await ReadWallpaperAsync();
            Backdrop.Repaint();
            ViewModels.SettingsViewModel.ApplyTheme(Services.Settings.Theme);
            ViewModels.SettingsViewModel.ApplyFont();
            if (WallpaperAccent.IsOn && !File.Exists(Services.ColorFile)) await WallpaperAccent.CheckAsync();
            Accents.Apply(Services.Settings.Accent);
            ReadKeys();
            var settings = DockSettings.Load(Services.DockFile);
            var launcher = SharedFile.Load<LauncherSettings>(Services.LauncherFile);
            _peek.IsOn = launcher.ShowsFiles;
            _router.WindowsKeyOpensLauncher = launcher.Enabled || settings is { Enabled: true, WindowsKey: true };
            _shortcuts = SharedFile.Load<ShortcutSettings>(Services.ShortcutsFile);
            SetHook(_shortcuts.IsAny || _router.Keys.Enabled || _router.WindowsKeyOpensLauncher || _peek.IsOn);
            WatchStart(_router.WindowsKeyOpensLauncher);
            var widgets = WidgetSettings.Load(Services.WidgetFile);
            _date.Apply(widgets, SkyText);
            _cards.Apply(widgets, _weather);
            ShowWeather(settings);
            if (!settings.Enabled || atLogin && !settings.AtLogin) { CloseDock(); return; }
            var (pins, first) = settings is { HasTaskbarPins: true, Pinned: not null } ? ([], []) : await Task.Run(() => (TaskbarPins.Read(Services.Registry), FirstPins()));
            settings = DockSettings.Change(Services.DockFile, s =>
            {
                if (!s.HasTaskbarPins || s.Pinned is null) (s.Pinned, s.HasTaskbarPins, s.SeenPins) = (TaskbarPins.Merge(pins, s.Pinned?.Except(s.SeenPins ?? [], StringComparer.OrdinalIgnoreCase).ToList(), first), true, [.. pins]);
            });
            var hides = settings.HideTaskbar || settings.IsBar; // las dos en el mismo sitio no caben
            if (!hides) DockControl.RestoreTaskbar();
            (_hidesTaskbar, _barHides, _shown) = (hides, settings.BarHides, settings);
            // Al entrar en Windows esto puede llegar antes que su barra: entonces se esconde en cuanto aparezca.
            if (_hidesTaskbar && (_taskbar = Taskbar.Handle) != 0 && FoldTaskbar()) await Task.Delay(500); // tarda en soltar su sitio
            HideTaskbar();
            Place(settings);
            QuietWindows(settings.HasGenie && Motion.IsEnabled);
            Services.Log.Write($"Animación de las ventanas: {(_isQuiet ? "la de Axentra" : settings.HasGenie ? "apagada, porque Windows tiene apagadas las suyas" : "la de Windows")}");
            _failed = 0;
            Remember(settings);
            Banners.Follow(HasNotices(settings));
            _taskbar = Taskbar.Handle;
            ListenTaskbar();
            HideTaskbar();
            if (!_followsTaskbar) { _followsTaskbar = true; _ = Task.Run(FollowTaskbar); }
            if (atLogin) Dispatcher.UIThread.Post(() => Task.Run(NoteLogin), DispatcherPriority.Background); // cuando ya está dibujado
            // Los nombres de las apps de la tienda tardan; con el dock ya a la vista no se nota.
            if (DockWindow.StoreNames.Count == 0)
            {
                DockWindow.StoreNames = await Task.Run(() => StoreApps.List().DistinctBy(a => a.Path).ToDictionary(a => a.Path, a => a.Name, StringComparer.OrdinalIgnoreCase));
                foreach (var surface in _surfaces) surface.Dock.Rename();
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Pasa al despertar el PC o al cambiar de pantalla, con Windows a medias: se olvida lo leído para que se vuelva a intentar.
            Services.Log.Write($"Error al colocar la barra: {e}");
            await Task.Delay(TimeSpan.FromSeconds(3));
            _again = ++_failed <= 5;
        }
        finally { _turn.Release(); }
    }

    private int _failed;
    private bool _again;

    // Lo piden las barras y la fecha del escritorio: si nadie lo enseña no se pregunta.
    private void ShowWeather(DockSettings? dock) =>
        _weather.Show(dock is { Enabled: true } && (dock.TopBar || dock.IsBar) || _date.ShowsSky || _cards.ShowsWeather ? (dock ?? DockSettings.Load(Services.DockFile)).City : null);

    private string? SkyText => _weather.Now is { } now ? $"{now.Degrees}° {WeatherService.NameOf(now.Sky).ToUpper(System.Globalization.CultureInfo.CurrentCulture)}" : null;

    private bool _followsTaskbar;

    private static string? _taskbarStamp;

    // Al abrirse y cada vez que cambia lo anclado en Windows, que así también sale aquí. El dock lo recoge al cambiar el archivo.
    private static void FollowTaskbar()
    {
        try
        {
            var stamp = TaskbarPins.Stamp(Services.Registry);
            if (stamp == _taskbarStamp) return;
            _taskbarStamp = stamp;
            var (settings, pins) = (DockSettings.Load(Services.DockFile), TaskbarPins.Read(Services.Registry));
            if (!settings.HasWebApps) DockSettings.Change(Services.DockFile, s => (s.Pinned, s.HasWebApps) = (TaskbarPins.Recover(pins, s.Pinned ?? []), true));
            if (pins.Count == 0 || settings.SeenPins is { } seen && seen.SequenceEqual(pins, StringComparer.OrdinalIgnoreCase)) return;
            DockSettings.Change(Services.DockFile, s => (s.Pinned, s.SeenPins) =
                (s.SeenPins is null ? TaskbarPins.Merge(pins, s.Pinned, []) : TaskbarPins.Update(pins, s.Pinned ?? [], s.SeenPins), [.. pins]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Write($"Error al leer la barra de Windows: {e.Message}"); }
    }

    private static void NoteLogin()
    {
        if (LoginTime.Now() is { } time) SharedFile.Change<LoginTime>(Services.LoginFile, s => (s.At, s.Total, s.Own) = (time.At, time.Total, time.Own));
        DockControl.UpgradeLogin();
    }

    private string? _style;
    private DockSide _side;

    private bool _isQuiet;

    // Mientras las ventanas van y vienen del dock, la animación de Windows sobra: se verían las dos.
    private void QuietWindows(bool isQuiet)
    {
        if (isQuiet == _isQuiet) return;
        _isQuiet = isQuiet;
        _minimizing?.Dispose();
        _minimizing = isQuiet ? new(Swallow, Press, Genie.Disarm) : null;
        _active = _minimizing is { } watch ? (watch, this) : null;
        WindowAnimation.Quiet(isQuiet, Services.Registry);
    }

    private static readonly TimeSpan GoTime = TimeSpan.FromMilliseconds(400), BackTime = GoTime;

    // Con un juego delante, o si la que se va es un juego, no se hace nada.
    private bool CanMove(nint window) => _isQuiet && !IsPlaying && _running is not null && !Games.IsGame(window);

    private MinimizeWatch? _minimizing;
    private static (MinimizeWatch Watch, DockHost Host)? _active;

    /// <summary>Minimiza una ventana con su imagen ya puesta detrás.</summary>
    public static void Minimize(nint window)
    {
        if (_active is not var (watch, host) || !host.CanMove(window) || OpenWindows.IsMinimized(window)) { OpenWindows.Minimize(window); return; }
        watch.Run(() => { Genie.WaitFree(Queue); host.Prepare(window); Genie.WaitPicture(); OpenWindows.Minimize(window); });
    }

    // Lo que espera una ventana a que acabe otra, si aún no se ha ido de la pantalla o si todavía no ha vuelto.
    private static readonly TimeSpan Queue = TimeSpan.FromMilliseconds(900);

    /// <summary>Pone delante una ventana desde un menú o el buscador; si estaba minimizada, sale de la barra como al pulsar su icono.</summary>
    public static void Bring(nint window)
    {
        if (_active is not var (_, host) || !OpenWindows.IsMinimized(window)) { OpenWindows.Activate(window); return; }
        Dispatcher.UIThread.Post(() =>
        {
            var own = host.AreaOf(window) is { } area ? host._surfaces.FirstOrDefault(s => s.Screen.Holds(area)) : null;
            if (!host._surfaces.OrderByDescending(s => s == own).Any(s => s.Dock.TryBring(window))) OpenWindows.Activate(window);
        });
    }

    // Donde Windows pone el botón de minimizar, el tercero desde la derecha. Si al final no se minimiza, la imagen se quita sin haberse visto.
    private void Press(nint window)
    {
        const int near = 60, far = 175, tall = 50;
        var (x, y, _) = Core.Monitor.Pointer;
        if (!CanMove(window) || OpenWindows.AreaOf(window) is not { } area || Core.Monitor.All().FirstOrDefault(s => x >= s.Area.Left && x < s.Area.Right && y >= s.Area.Top && y < s.Area.Bottom) is not { } screen) return;
        var (right, top) = (Math.Min(area.Right, screen.Area.Right) - x, y - Math.Max(area.Top, screen.Area.Top));
        if (right > near * screen.Scale && right < far * screen.Scale && top >= 0 && top < tall * screen.Scale) Prepare(window);
    }

    private void Prepare(nint window)
    {
        if (!OpenWindows.IsListed(window) || OpenWindows.AreaOf(window) is not { } area || Core.Monitor.All() is not { Count: > 0 } screens) return;
        try { Genie.Arm(window, area, (screens.FirstOrDefault(s => s.Holds(area)) ?? screens[0]).Area, _shown.Side, takesPhoto: _shown.KeepsMinimized); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException) { Services.Log.Write($"No se ha podido preparar la ventana: {e.Message}"); }
    }

    private readonly Dictionary<ScreenRect, ScreenRect> _spots = []; // solo la usa el hilo del genio

    // En el hilo del genio. La imagen sale ya, y el sitio se le pregunta al dock mientras tanto.
    private void Swallow(nint window)
    {
        if (!CanMove(window) || !OpenWindows.IsListed(window) || AreaOf(window) is not { } area || Core.Monitor.All() is not { Count: > 0 } screens) return;
        // Otra está acabando de volver: se le da un momento, pero esta ya no se ve y no puede esperar mucho.
        if (!Genie.WaitFree(TimeSpan.FromMilliseconds(120))) { Services.Log.Write("Una ventana se ha minimizado sin animación: otra estaba a medio camino"); return; }
        var screen = screens.FirstOrDefault(s => s.Holds(area)) ?? screens[0];
        // La última vez fue hacia ahí; la primera, al centro del borde.
        var guess = _spots.TryGetValue(screen.Area, out var last) ? last : GenieShape.Guess(screen.Area, _shown.Side, (int)Math.Round(_shown.ShownIcon * screen.Scale));
        var asked = Dispatcher.UIThread.InvokeAsync(() => Await(window)?.Spot ?? (HasPlace(window, screen) ? guess : (ScreenRect?)null), DispatcherPriority.Send).GetTask();
        var aim = asked.ContinueWith(a => a.IsCompletedSuccessfully ? a.Result : null, TaskContinuationOptions.ExecuteSynchronously);
        try
        {
            Animate(window, area, screen.Area, guess, aim, _shown.Side, isBack: false, GoTime / _shown.SpeedScale, photo: !_shown.KeepsMinimized ? null : taken => Dispatcher.UIThread.Post(() =>
            {
                if (taken is null || !_shown.KeepsMinimized || OpenWindows.Find(window) is not { } found) return;
                var photo = WindowsPanel.Draw(taken);
                foreach (var each in _surfaces) each.Dock.SetPhoto(found, photo);
            }), near: isIn => isIn ? LandSeen(window) : LeaveAll(window), arrived: () => OpenWindows.Activate(window));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException) { Services.Log.Write($"No se ha podido animar la ventana: {e.Message}"); }
        finally { Dispatcher.UIThread.Post(() => Land(window)); }
        if (aim is { IsCompletedSuccessfully: true, Result: { } spot }) _spots[screen.Area] = spot;
    }

    private ScreenRect? AreaOf(nint window) => _watch?.PlaceOf(window) ?? Genie.RestoredArea(window);

    private (DockWindow Dock, ScreenRect Spot)? Await(nint window)
    {
        if (OpenWindows.Find(window) is not { } found || found.ProcessId == Environment.ProcessId || AreaOf(window) is not { } area) return null;
        var surface = _surfaces.FirstOrDefault(s => s.Screen.Holds(area)) ?? _surfaces.FirstOrDefault();
        return surface is null or { Cover: not 0 } || surface.Dock.Await(found) is not { } spot ? null : (surface.Dock, spot);
    }

    // Aunque no se sepa cuál es su icono, va hacia la barra. Solo se queda sin animación si ahí no hay barra: con otra a pantalla completa, o con el lanzador abierto.
    private bool HasPlace(nint window, Core.Monitor screen)
    {
        var has = _launchpad is null && (_surfaces.FirstOrDefault(s => s.Screen.Area.Equals(screen.Area)) ?? _surfaces.FirstOrDefault()) is { } surface && (surface.Cover == 0 || surface.Cover == window);
        if (!has) Services.Log.Write("Una ventana se ha minimizado sin animación: su barra no está a la vista");
        return has;
    }

    // Termina cuando el icono ya está pintado: el primer aviso llega antes de pintar y el segundo, después.
    private Task LandSeen(nint window)
    {
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(() =>
        {
            Land(window);
            if (_surfaces.FirstOrDefault()?.Dock is { } dock) dock.RequestAnimationFrame(_ => dock.RequestAnimationFrame(_ => seen.TrySetResult()));
            else seen.TrySetResult();
        }, DispatcherPriority.Send);
        return seen.Task;
    }

    private Task LeaveAll(nint window) => Dispatcher.UIThread.InvokeAsync(() => { foreach (var surface in _surfaces) surface.Dock.Leave(window); }).GetTask();

    private void Land(nint window) { foreach (var surface in _surfaces) surface.Dock.Land(window); }

    // El dock se entera a la vez que el genio, y puede ir antes: su icono espera a que llegue.
    private void OnMinimized(nint window)
    {
        if (!CanMove(window) || Genie.IsBusy && Genie.Moving != window || Await(window) is null) return;
        DispatcherTimer.RunOnce(() => { if (Genie.Moving != window) Land(window); }, GoTime / _shown.SpeedScale + TimeSpan.FromMilliseconds(500));
    }

    // Sale del dock y, al llegar, la de verdad aparece debajo.
    private void Restore(DockWindow dock, nint window, ScreenRect spot, DockSide side)
    {
        if (Genie.Turn(window)) return;
        if (!CanMove(window) || AreaOf(window) is not { } area || Core.Monitor.All() is not { Count: > 0 } screens) { OpenWindows.Activate(window); return; }
        var time = BackTime / _shown.SpeedScale;
        var screen = screens.FirstOrDefault(s => s.Holds(area)) ?? screens[0];
        // Puede volver a otra pantalla que la de su icono.
        var both = new ScreenRect { Left = Math.Min(screen.Area.Left, spot.Left), Top = Math.Min(screen.Area.Top, spot.Top), Right = Math.Max(screen.Area.Right, spot.Right), Bottom = Math.Max(screen.Area.Bottom, spot.Bottom) };
        var isBack = false;
        Move(() =>
        {
            // Con otra a medio camino espera su turno, y si mientras tanto ya ha vuelto no hay nada que mover.
            if (!Genie.WaitFree(Queue) || !OpenWindows.IsMinimized(window)) { OpenWindows.Activate(window); return; }
            Animate(window, area, both, spot, Task.FromResult<ScreenRect?>(spot), side, isBack: true, time, arrived: () => { isBack = true; OpenWindows.Activate(window); }, near: isIn => isIn ? LandSeen(window) : Dispatcher.UIThread.InvokeAsync(() => dock.Leave(window)).GetTask());
            if (!isBack && !Genie.IsInside) OpenWindows.Activate(window);
        }, () => { dock.Land(window); OnWindows(true); });
    }

    private static void Animate(nint window, ScreenRect area, ScreenRect screen, ScreenRect guess, Task<ScreenRect?> aim, DockSide side, bool isBack, TimeSpan time, Action? arrived = null, Action<WindowPicture?>? photo = null, Func<bool, Task>? near = null)
    {
        if (!Genie.Play(window, area, screen, guess, aim, side, isBack, time, arrived, photo, near)) Services.Log.Write("Windows no ha prestado la imagen de la ventana: va al dock sin animación");
        if (Genie.Paced is { } paced) Services.Log.Write(paced);
        if (!isBack && Genie.Late is { } late) Services.Log.Write($"La ventana ha tardado en salir hacia el dock: {late}");
    }

    // Lleva su propio hilo: aunque el dock esté ocupado, no da tirones.
    private static void Move(Action play, Action ended) => new Thread(() =>
    {
        try { play(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException) { Services.Log.Write($"No se ha podido animar la ventana: {e.Message}"); }
        finally { Dispatcher.UIThread.Post(ended); }
    }) { IsBackground = true, Name = "Genio", Priority = ThreadPriority.Highest }.Start();

    // Las pantallas que siguen igual conservan sus ventanas.
    private void Place(DockSettings settings)
    {
        if (_style != settings.Style || _side != settings.Side) CloseSurfaces(); // son otras ventanas en otro sitio
        (_style, _side) = (settings.Style, settings.Side);
        _screens = Core.Monitor.All();
        // La elegida puede no estar enchufada: entonces, la principal.
        var chosen = _screens.FirstOrDefault(m => m.Device.Length > 0 && m.Device == settings.DockScreen) ?? _screens.FirstOrDefault(m => m.IsPrimary);
        var screens = _screens.Where(m => settings.AllScreens || m == chosen).ToList();
        foreach (var gone in _surfaces.Where(s => !screens.Contains(s.Screen)).ToList())
        {
            gone.Close();
            _surfaces.Remove(gone);
        }
        foreach (var screen in screens)
        {
            var surface = _surfaces.FirstOrDefault(s => s.Screen == screen);
            if (surface is not null) surface.Dock.Apply(settings);
            else
            {
                _surfaces.Add(surface = new(screen, new DockWindow(settings, screen, OpenApps, SearchApps, ToggleMission)));
                var dock = surface.Dock;
                dock.Restoring = (window, spot, side) => Restore(dock, window, spot, side);
                dock.Show();
            }
            surface.Dock.HasLauncher = _router.WindowsKeyOpensLauncher;
            if (!settings.TopBar && !settings.IsBar) { surface.Bar?.Close(); surface.Bar = null; }
            else if (surface.Bar is null)
            {
                surface.Bar = new TopBarWindow(screen, _weather, settings, OpenApps, SearchApps, () => _ = ReloadAsync(), ShowTaskbarForAWhile);
                surface.Bar.Show();
                if (settings.IsBar) Join(surface.Dock, surface.Bar);
            }
            else surface.Bar.Apply(settings);
        }
    }

    // Los iconos son otra ventana encima de la barra de cristal: van juntas a todas partes.
    private static void Join(DockWindow dock, TopBarWindow bar)
    {
        dock.StayAbove(bar);
        bar.IsHeld = () => dock.IsHeld;
        bar.Called += isCalled =>
        {
            dock.StayAbove(bar);
            dock.IsCalled = isCalled;
        };
        (dock.Wheeled, dock.WheelPressed) = (bar.TurnVolume, bar.ToggleSound);
    }

    /// <summary>Activa que se esconda sola y recuerda cómo estaba. Devuelve true si ha cambiado algo.</summary>
    private static bool FoldTaskbar()
    {
        var before = Taskbar.AutoHide;
        DockSettings.Change(Services.DockFile, s => s.TaskbarWasHidden ??= before);
        if (!before) Taskbar.AutoHide = true;
        return !before;
    }

    private nint _taskbar;

    // El Explorador se ha abierto o reiniciado: su barra es otra y ha olvidado los sitios reservados.
    private void WatchTaskbar()
    {
        var now = Taskbar.Handle;
        if (now == _taskbar || _surfaces.Count == 0) return;
        _taskbar = now;
        ListenTaskbar();
        if (now == 0) return;
        if (_hidesTaskbar) FoldTaskbar();
        foreach (var surface in _surfaces)
        {
            surface.Dock.ReserveSpace();
            surface.Bar?.ReserveAgain();
        }
    }

    private Taskbar.Watch? _listener;
    private nint _listened;
    private DateTime _burst;
    private int _hidden;

    private void ListenTaskbar()
    {
        var wanted = _hidesTaskbar && _surfaces.Count > 0 ? _taskbar : 0;
        if (wanted == _listened) return;
        _listener?.Dispose();
        (_listener, _listened) = (wanted == 0 ? null : new(wanted, OnTaskbarShown), wanted);
    }

    private void OnTaskbarShown()
    {
        if (WindowsTray.IsBusy) return; // la ha sacado Axentra
        if (DateTime.UtcNow - _burst > TimeSpan.FromSeconds(4)) (_burst, _hidden) = (DateTime.UtcNow, 0);
        if (++_hidden == Insists) Services.Log.Write($"Windows vuelve a sacar su barra una y otra vez: se deja transparente en lugar de esconderla. {Taskbar.Describe()}");
        if (_hidden >= Insists) _restUntil = DateTime.UtcNow.AddMinutes(1);
        HideTaskbar();
    }

    private const int Insists = 3;
    private DateTime _restUntil;

    // Windows la vuelve a enseñar por su cuenta, por ejemplo al abrir el menú Inicio o al cerrar una ventana en otra pantalla.
    // Si insiste no se pelea con él, que pondría lento el PC: transparente tampoco se ve.
    private void HideTaskbar()
    {
        if (!_hidesTaskbar || _surfaces.Count == 0 || DateTime.UtcNow <= _taskbarUntil || WindowsTray.IsBusy) return;
        if (DateTime.UtcNow < _restUntil) Taskbar.Blank();
        else Taskbar.IsShown = false;
    }

    private void ShowTaskbarForAWhile()
    {
        _taskbarUntil = DateTime.UtcNow.AddSeconds(20);
        Taskbar.IsShown = true;
        Taskbar.AutoHide = false;
        DispatcherTimer.RunOnce(() => { if (_hidesTaskbar && _surfaces.Count > 0) Taskbar.AutoHide = true; }, TimeSpan.FromSeconds(20));
    }

    private void SetHook(bool wanted)
    {
        if (wanted == _hook is not null) return;
        _hook?.Dispose();
        _hook = null;
        if (wanted)
            try { _hook = new KeyHook(OnKey); }
            catch (InvalidOperationException e) { Services.Log.Write($"Error en las teclas: {e.Message}"); }
    }

    private OpenWindows.FrontWatch? _front;
    private EventWaitHandle? _asked;
    private RegisteredWaitHandle? _asking;
    private nint _before;

    // Hay pulsaciones de la tecla Windows que no llegan aquí: con una ventana con permisos delante, o si Windows ha soltado la escucha.
    // Si la hay, las pasa la ventana de Axentra con permiso; si no, se nota porque sale el menú Inicio.
    private void WatchStart(bool wanted)
    {
        if (wanted == _front is not null) return;
        if (!wanted)
        {
            _front!.Dispose();
            _asking?.Unregister(null);
            _asked?.Dispose();
            (_front, _asking, _asked) = (null, null, null);
            return;
        }
        _before = OpenWindows.Foreground;
        _front = new(OnFront);
        if (Shell.IsAdmin) return; // con permisos ya llegan todas
        _asked = new(false, EventResetMode.AutoReset, DockControl.LauncherName);
        _asking = ThreadPool.RegisterWaitForSingleObject(_asked, (_, _) => Dispatcher.UIThread.Post(ToggleLaunchpad), null, Timeout.Infinite, false);
    }

    private bool _replacing;

    private async void OnFront(nint window)
    {
        var before = _before;
        if (window == 0) return;
        if (!KeySender.IsStart(window)) { _before = window; return; }
        // Si se ha oído alguna tecla, como Ctrl + Esc o Windows + S, o el ratón está en la barra de Windows, se ha abierto a propósito.
        if (_replacing || _hook is null or { IsPaused: true } || _launchpad is not null || Environment.TickCount64 - _hook.LastKey < 1500) return;
        var (x, y, isPressed) = Core.Monitor.Pointer;
        const int taskbar = 60;
        if (isPressed || !_hidesTaskbar && Core.Monitor.All().Any(m => x >= m.Area.Left && x < m.Area.Right && y < m.Area.Bottom && y >= m.Area.Bottom - taskbar * m.Scale)) return;
        var isProtected = OpenWindows.IsProtected(before);
        Services.Log.Write(isProtected ? "La tecla Windows no ha llegado porque había delante una ventana con permisos: se abre el lanzador" : "La tecla Windows no ha llegado: se renueva la escucha y se abre el lanzador");
        if (!isProtected)
        {
            SetHook(false);
            SetHook(true);
        }
        _replacing = true;
        try
        {
            // Mientras se está abriendo no hace caso de Escape: se insiste hasta que se va.
            for (var i = 0; i < 20 && KeySender.IsStartOpen; i++)
            {
                await Task.Delay(120);
                if (KeySender.IsStartOpen) KeySender.CloseStart();
                await Task.Delay(60);
            }
            if (_launchpad is null) ToggleLaunchpad();
        }
        finally { _replacing = false; }
    }

    private void CloseDock()
    {
        CloseSurfaces();
        QuietWindows(false);
        Banners.Follow(false);
        Remember(null);
        ShowWeather(null);
        _hidesTaskbar = false;
        ListenTaskbar();
        DockControl.RestoreTaskbar();
        if (!DockControl.IsNeeded) Quit();
    }

    // Si no se enseña, tampoco se escucha.
    private void Remember(DockSettings? settings)
    {
        var wanted = settings is not null && (settings.TopBar || settings.IsBar) && !settings.HiddenIndicators.Contains(CopiedPanel.PanelName);
        if (wanted == CopiedPanel.Watch is not null) return;
        CopiedPanel.Watch?.Dispose();
        CopiedPanel.Watch = wanted ? new() : null;
        if (CopiedPanel.Watch is { } watch) watch.Updated += () => Dispatcher.UIThread.Post(() => { foreach (var surface in _surfaces) surface.Bar?.ShowCopied(); });
    }

    private void CloseSurfaces()
    {
        foreach (var surface in _surfaces) surface.Close();
        _surfaces.Clear();
        NotePlaying();
    }

    private static List<string> FirstPins()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        string[] usual = ["Google Chrome", "Microsoft Edge", "Firefox", "Brave", "Word", "Excel", "Outlook", "Spotify", "WhatsApp", "Visual Studio Code"];
        var menu = Core.Launcher.StartMenu();
        return [explorer, .. Services.Settings.Pinned, .. usual.Select(n => menu.FirstOrDefault(i => i.Name == n)?.Path).OfType<string>().Except(Services.Settings.Pinned).Take(6)];
    }

    /// <summary>La ventana de Axentra puede cambiar las teclas mientras esto está abierto.</summary>
    private void ReadKeys()
    {
        var written = File.GetLastWriteTimeUtc(Services.KeysFile);
        if (written == _keysRead) return;
        _keysRead = written;
        _router.Keys = SharedFile.Load<KeySettings>(Services.KeysFile);
    }

    private bool _muted;
    private readonly Peek _peek = new();

    // Se ejecuta en el hilo del teclado: decide y deja el trabajo para otro.
    private bool OnKey(int key, bool down, string name)
    {
        if (_peek.Handle(key, down)) return true;
        if (OnShortcut(key, down)) return true;
        var (outcome, action) = _router.Handle(key, down, KeyHook.AnyModifier, KeyHook.CtrlAlt);
        if (key is 0x5B or 0x5C)
        {
            // En otro hilo: tiene que llegar a Windows después de la propia tecla.
            if (down && !_muted && _router.WindowsKeyOpensLauncher && outcome == KeyOutcome.Pass) Task.Run(KeySender.MuteWindowsKey);
            _muted = down;
        }
        switch (outcome)
        {
            case KeyOutcome.Pass: return false;
            case KeyOutcome.OpenLauncher:
                KeySender.ReleaseWindowsKey((byte)key);
                Dispatcher.UIThread.Post(ToggleLaunchpad);
                break;
            case KeyOutcome.SwitchMode:
                Task.Run(() => SharedFile.Change<KeySettings>(Services.KeysFile, s => s.ActionsFirst = !s.ActionsFirst));
                break;
            case KeyOutcome.Run when action!.Id == KeyAction.LockWindowsKey:
                _router.WindowsKeyLocked = !_router.WindowsKeyLocked;
                break;
            case KeyOutcome.Run when action!.Id == KeyAction.Launcher:
                Dispatcher.UIThread.Post(ToggleLaunchpad);
                break;
            case KeyOutcome.Run:
                Task.Run(() =>
                {
                    try { KeyActions.Run(action!); }
                    catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { Services.Log.Write($"Error con la tecla {name}: {e.Message}"); }
                });
                break;
        }
        return true;
    }

    private ShortcutSettings _shortcuts = new();
    private int _shortcutKey;

    // Los atajos de las pantallas de Axentra. La tecla no llega al programa que está delante, ni al pulsarla ni al soltarla.
    private bool OnShortcut(int key, bool down)
    {
        if (!down)
        {
            if (key != _shortcutKey) return false;
            _shortcutKey = 0;
            return true;
        }
        if (key == _shortcutKey) return true; // la repetición de mantenerla pulsada
        var pressed = new Chord(key, KeyHook.IsDown(0x11), KeyHook.IsDown(0x12), KeyHook.IsDown(0x10), KeyHook.IsDown(0x5B) || KeyHook.IsDown(0x5C));
        if (_shortcuts.Find(pressed) is not { } id) return false;
        _shortcutKey = key;
        // Alt o Windows, pulsadas solas, abrirían el menú del programa o el menú Inicio al soltarlas.
        if (pressed.Alt || pressed.Win) Task.Run(KeySender.MuteWindowsKey);
        Dispatcher.UIThread.Post(() => RunShortcut(id));
        return true;
    }

    private void RunShortcut(string id)
    {
        if (IsPlaying) return;
        if (id == ShortcutSettings.Spotlight) ToggleSpotlight();
        else if (id == ShortcutSettings.Launchpad) ToggleLaunchpad();
        else if (id is ShortcutSettings.Mission or ShortcutSettings.MissionToo) ToggleMission();
        else if (id is ShortcutSettings.DesktopLeft or ShortcutSettings.DesktopRight && _mission is null) Task.Run(() => VirtualDesktops.Step(id == ShortcutSettings.DesktopRight));
    }

    private Mission? _mission;

    /// <summary>En todas las pantallas a la vez, con el dock y la barra a la vista.</summary>
    private void ToggleMission()
    {
        if (_mission is not null) { _mission.Cancel(); return; }
        if (_launchpad is not null || IsPlaying) return;
        _spotlight?.Leave();
        var places = Core.Monitor.All().Select(m =>
        {
            var surface = _surfaces.Find(s => s.Screen == m);
            if (surface is null) return new Mission.Place(m, 0, 0);
            var isBar = _style == DockSettings.GlassBar;
            return new Mission.Place(m, !isBar && surface.Bar?.IsShown == true ? surface.Bar.Space : 0, surface.Dock.IsLow ? 0 : surface.Dock.SpaceBelow);
        }).ToList();
        void Settle() { foreach (var surface in _surfaces.Where(s => s.Cover == 0)) Raise(surface); }
        MissionWindow.Raised += Settle;
        var mission = _mission = new Mission();
        mission.Closed += () =>
        {
            MissionWindow.Raised -= Settle;
            _mission = null;
            Rest.Soon();
        };
        _ = mission.OpenAsync(places);
    }

    private SpotlightWindow? _spotlight;

    /// <summary>En la pantalla donde está el ratón.</summary>
    private void ToggleSpotlight()
    {
        if (_spotlight is not null) { _spotlight.Leave(); return; }
        _mission?.Cancel();
        _launchpad?.Leave();
        var (x, y, _) = Core.Monitor.Pointer;
        var screens = Core.Monitor.All();
        _spotlight = new SpotlightWindow(screens.FirstOrDefault(m => m.Area is var a && x >= a.Left && x < a.Right && y >= a.Top && y < a.Bottom) ?? screens.FirstOrDefault(m => m.IsPrimary));
        _spotlight.Closed += (_, _) => { _spotlight = null; Rest.Soon(); };
        _spotlight.Show();
        _spotlight.Activate();
    }

    private static Task ReadWallpaperAsync()
    {
        var (width, height) = Desktop.ScreenSize;
        return Backdrop.CheckAsync(new(0, 0, width, height), seesThrough: true);
    }

    private async Task FollowColorAsync()
    {
        await WallpaperAccent.CheckAsync();
        if (WallpaperAccent.IsOn && WallpaperAccent.Load()) await ReloadAsync();
    }

    /// <summary>Hay un juego delante en alguna pantalla.</summary>
    public static bool IsPlaying { get; private set; }
    private DateTime _quietUntil;

    // Mientras se juega solo se mira si el juego sigue ahí. Lo de la otra pantalla se pone al día cada bastante más, o si se abre algo en ella.
    private bool KeepQuiet()
    {
        var foreground = OpenWindows.Foreground;
        foreach (var surface in _surfaces) Uncover(surface, foreground);
        NotePlaying();
        if (!IsPlaying || _windowsChanged || DateTime.UtcNow >= _quietUntil)
        {
            _quietUntil = DateTime.UtcNow + QuietTime;
            return false;
        }
        return true;
    }

    private static readonly TimeSpan QuietTime = TimeSpan.FromSeconds(15), UsualTime = TimeSpan.FromMilliseconds(600), PlayingTime = TimeSpan.FromSeconds(2);

    private void NotePlaying()
    {
        var isPlaying = _surfaces.Any(s => s.IsGame && s.Cover != 0);
        if (isPlaying == IsPlaying) return;
        IsPlaying = isPlaying;
        _timer.Interval = isPlaying ? PlayingTime : UsualTime;
        if (isPlaying) FreeMemory();
        // Un rato después de salir, por si solo se estaba cambiando de partida.
        else DispatcherTimer.RunOnce(() => { if (!IsPlaying) _ = Task.Run(AutoClean.Settle); }, TimeSpan.FromMinutes(1));
    }

    private readonly CalmKeeper _calm = new(() => SharedFile.Load<CalmSettings>(Services.CalmFile));
    private DateTime _calmed;
    private bool _calming;

    private async void Calm(IReadOnlyList<OpenWindow> windows)
    {
        if (_calming || IsPlaying || DateTime.UtcNow - _calmed < TimeSpan.FromSeconds(5)) return;
        (_calming, _calmed) = (true, DateTime.UtcNow);
        try { await Task.Run(() => _calm.Check(windows)); }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error al calmar programas: {e.Message}"); }
        finally { _calming = false; }
    }

    // Lo que se ha dejado para más tarde al encender el PC, de uno en uno y nunca en mitad de un juego.
    private static async Task OpenWaitingAsync()
    {
        await Task.Delay(DelayedStart.Wait);
        foreach (var entry in SharedFile.Load<DelayedStart>(Services.DelayedFile).Due(await Task.Run(Services.Startup.List)))
        {
            while (IsPlaying) await Task.Delay(DelayedStart.Gap);
            var isOpen = await Task.Run(() => DelayedStart.Open(entry));
            Services.Log.Write(isOpen ? $"Abierto con espera: {entry.Name}" : $"No se ha podido abrir con espera: {entry.Name}");
            await Task.Delay(DelayedStart.Gap);
        }
    }

    private static DockHost? _host;
    private DateTime _heldSince;

    /// <summary>El dock o una ventana se están moviendo: lo que pueda esperar, espera, para que no dé tirones.</summary>
    public static bool IsMoving => Genie.IsBusy || _host is { } host && host._surfaces.Any(s => s.Dock.IsMoving);

    // Aunque el ratón no pare quieto encima del dock, cada pocos segundos se deja pasar una vez.
    private bool Holds()
    {
        const int most = 4;
        if (!IsMoving) { _heldSince = default; return false; }
        if (_heldSince == default) _heldSince = DateTime.UtcNow;
        if (DateTime.UtcNow - _heldSince < TimeSpan.FromSeconds(most)) return true;
        _heldSince = default;
        return false;
    }

    private async void Update()
    {
        // Una ventana tarda menos de medio segundo en ir o venir: después se pone todo al día.
        if (Genie.IsBusy) { _windowsChanged = true; UpdateSoon(); return; }
        var holds = Holds();
        if (!holds && !IsPlaying && DateTime.UtcNow - _wallpaperRead > TimeSpan.FromSeconds(3))
        {
            _wallpaperRead = DateTime.UtcNow;
            _ = ReadWallpaperAsync();
            if (WallpaperAccent.IsOn) _ = FollowColorAsync();
        }
        if (IsPlaying && _surfaces.Count > 0 && KeepQuiet()) return;
        ReadKeys();
        WatchTaskbar();
        HideTaskbar();
        if (!holds)
        {
            _date.Tick(SkyText);
            _cards.Tick();
            LookSlow();
            LookDisks();
        }
        if (_again && _turn.CurrentCount > 0) { _again = false; _ = ReloadAsync(); }
        if (_surfaces.Count == 0) return;
        // Se ha conectado, quitado o cambiado una pantalla.
        if (_turn.CurrentCount > 0 && Core.Monitor.All() is { Count: > 0 } screens && !screens.SequenceEqual(_screens)) _ = ReloadAsync();
        var foreground = OpenWindows.Foreground;
        foreach (var surface in _surfaces)
        {
            Uncover(surface, foreground);
            Uncover(surface);
        }
        NotePlaying();
        if (_ticks++ % 2 == 0) LookBeside();
        if (_surfaces.All(s => s.Cover != 0 && s.Bar?.IsShown != true) || _reading) return;
        _reading = true;
        try
        {
            // Preguntar a Windows tarda a ratos: en este hilo cortaría la animación.
            // La lista solo se vuelve a leer si Windows ha avisado de algún cambio, o cada pocos segundos por si se ha perdido un aviso.
            if (_windowsChanged || DateTime.UtcNow - _windowsRead > TimeSpan.FromSeconds(4)) (_windowsChanged, _windowsRead, _windows) = (false, DateTime.UtcNow, null);
            var known = _windows;
            var (windows, state) = await Task.Run(() => (known ?? OpenWindows.List().Where(w => w.ProcessId != Environment.ProcessId).ToList(), _barReader.Read(foreground, _shown)));
            (_windows, _around) = (windows, windows);
            foreach (var window in windows) _firstSeen.TryAdd(window.Handle, Environment.TickCount64);
            if (_firstSeen.Count > 200) foreach (var gone in _firstSeen.Keys.Where(w => !OpenWindows.IsThere(w)).ToList()) _firstSeen.Remove(gone);
            if (_running is null) return;
            if (!holds) Calm(windows);
            if (!holds && DateTime.UtcNow - _pinsChecked > TimeSpan.FromSeconds(5)) await CheckPinsAsync();
            foreach (var surface in _surfaces)
            {
                surface.Dock.Refresh(windows, state.Counts);
                surface.Dock.Settle();
                surface.Bar?.Refresh(state);
                if (surface.Bar is { } bar && _style == DockSettings.GlassBar) surface.Dock.Room = bar.Room;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error al actualizar el dock: {e.Message}"); }
        finally { _reading = false; }
        _ = NameAppAsync();
    }

    private readonly SlowKeeper _slow = new(Services.SlowFile);
    private DateTime _slowRead;
    private bool _lookingSlow;

    // Qué pone lento el PC. Con un juego delante no se llega hasta aquí.
    private async void LookSlow()
    {
        if (_lookingSlow || IsPlaying || DateTime.UtcNow - _slowRead < SlowKeeper.Every) return;
        (_lookingSlow, _slowRead) = (true, DateTime.UtcNow);
        try { await Task.Run(() => _slow.Look(DateTime.Now)); }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error al mirar qué pone lento el PC: {e.Message}"); }
        finally { _lookingSlow = false; }
    }

    // Los discos, con el PC ya tranquilo. Disks solo les pregunta una vez por semana.
    private DateTime _disksDue = DateTime.UtcNow.AddMinutes(15);

    private async void LookDisks()
    {
        if (IsPlaying || DateTime.UtcNow < _disksDue) return;
        _disksDue = DateTime.UtcNow.AddHours(6);
        try
        {
            if (await Task.Run(Disks.CheckAsync) is { } notice) _surfaces.FirstOrDefault(s => s.Bar?.IsShown == true)?.Bar?.ShowToast(notice, () => System.Diagnostics.Process.Start(Environment.ProcessPath!, "--page rendimiento")?.Dispose());
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"No se ha podido leer la salud de los discos: {e.Message}"); }
    }

    private bool _naming;
    private (nint Window, bool IsClosed) _judged;
    private readonly Dictionary<string, string> _appNames = new(StringComparer.OrdinalIgnoreCase);

    // El nombre y los menús del programa que se usa, para las barras de arriba.
    private async Task NameAppAsync()
    {
        if (_naming || _style != DockSettings.Mac || _surfaces.All(s => s.Bar?.IsShown != true)) return;
        var window = OpenWindows.Foreground;
        // Un cuadro cuenta como la ventana que lo ha abierto; un panel de Axentra no cambia nada.
        if (window == 0 || OpenWindows.ProcessOf(window) == Environment.ProcessId) return;
        if (_surfaces[0].Dock.AppOf(window) is null && OpenWindows.OwnerOf(window) is not 0 and var owner) window = owner;
        var isDesktop = OpenWindows.IsDesktop(window);
        var known = isDesktop ? null : _surfaces[0].Dock.AppOf(window);
        if (!isDesktop && known is null) return; // todavía no la conoce el dock, o es algo de Windows sin ventana propia
        _naming = true;
        try
        {
            var app = await Task.Run(() =>
            {
                if (isDesktop) return With(new FrontApp(window, "Escritorio", AppKind.Desktop, [], null, false));
                if (_judged.Window != window) _judged = (window, Games.IsGame(window) || !Shell.IsAdmin && OpenWindows.IsProtected(window));
                var (name, windows, another, icon) = known!.Value;
                var own = windows.First(w => w.Handle == window);
                // Lo que no está fijado lleva en el dock el título de su ventana: aquí va el nombre del programa.
                if (name is null && (own.AppId is not { } app || !DockWindow.StoreNames.TryGetValue(StoreApps.Prefix + app, out name)) && !_appNames.TryGetValue(own.Path, out name)) _appNames[own.Path] = name = TrayApps.NameOf(own.Path);
                var isApp = own.AppId is { } id && id.Contains("_crx_", StringComparison.OrdinalIgnoreCase);
                return With(new FrontApp(window, name!, AppKinds.Of(own.Path, isApp), windows.ToList(), _judged.IsClosed ? null : another, _judged.IsClosed) { Icon = icon });
            });
            foreach (var surface in _surfaces) surface.Bar?.ShowApp(app);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error al leer los menús del programa: {e.Message}"); }
        finally { _naming = false; }

        static FrontApp With(FrontApp app) => app with { Menus = AppMenus.For(app) };
    }

    private OpenWindows.ListWatch? _watch;
    private IReadOnlyList<OpenWindow>? _windows;
    private DateTime _windowsRead;
    private bool _windowsChanged, _isSoon;

    // Al abrirse un programa llegan varios avisos seguidos: se atienden juntos.
    private void OnWindows(bool isNow)
    {
        _windowsChanged = true;
        if (isNow) OnFront();
        if (isNow) UpdateSoon();
    }

    private void UpdateSoon()
    {
        if (_isSoon) return;
        _isSoon = true;
        DispatcherTimer.RunOnce(() => { _isSoon = false; if (_running is not null && _windowsChanged) Update(); }, TimeSpan.FromMilliseconds(120));
    }

    // Sin ninguna de las dos barras no hay dónde enseñarlos.
    private static bool HasNotices(DockSettings settings) => settings is { ShowsNotices: true } && (settings.TopBar || settings.IsBar);

    // Windows tarda un instante en sacar la suya. Si la saca, o hay un juego o un vídeo delante, la de Axentra sobra.
    private async void OnNotices(IReadOnlyList<Notice> arrived)
    {
        await Task.Delay(500);
        Banners.Follow(HasNotices(DockSettings.Load(Services.DockFile))); // por si es el primero que manda ese programa, o es una llamada
        var isShown = await Task.Run(Notices.IsWindowsShowing);
        Dispatcher.UIThread.Post(() =>
        {
            if (isShown || _running is null || _surfaces.FirstOrDefault(s => s.Screen.IsPrimary) is not { Bar: { } bar, Cover: 0 } || DockSettings.Load(Services.DockFile) is not { ShowsNotices: true, Silent: false }) return;
            foreach (var notice in arrived.TakeLast(4)) bar.ShowToast(notice);
        });
    }

    // Vuelve a salir pasado un rato, si entre tanto no se ha leído ni quitado.
    private void OnLater(Notice notice) => DispatcherTimer.RunOnce(() =>
    {
        if (_running is null || notice.Id != Notice.Own && NoticeBoard.Now?.Any(n => n.Id == notice.Id) != true) return;
        if (IsPlaying) { OnLater(notice); return; }
        (_surfaces.FirstOrDefault(s => s.Screen.IsPrimary) ?? _surfaces.FirstOrDefault())?.Bar?.ShowToast(notice);
    }, TimeSpan.FromMinutes(10));

    // Los recordatorios los ha pedido la persona: salen también con No molestar. Con un juego delante esperan a que acabe.
    private void OnReminders(IReadOnlyList<Reminder> due)
    {
        if (IsPlaying) { DispatcherTimer.RunOnce(() => OnReminders(due), TimeSpan.FromMinutes(1)); return; }
        if ((_surfaces.FirstOrDefault(s => s.Screen.IsPrimary) ?? _surfaces.FirstOrDefault())?.Bar is not { } bar) return;
        foreach (var reminder in due.TakeLast(3))
            bar.ShowToast(new Notice(Notice.Own, "", "Recordatorio", reminder.Text, Reminders.When(reminder.At ?? DateTime.Now, DateTime.Now, DockSettings.Load(Services.DockFile).Hours24), DateTime.Now, "", "", "", false));
    }

    private bool _isFrontSoon;

    // El dock y la barra se apartan a la vez que sale la ventana, sin esperar a leer lo demás.
    private void OnFront()
    {
        if (_isFrontSoon) return;
        _isFrontSoon = true;
        Dispatcher.UIThread.Post(() =>
        {
            _isFrontSoon = false;
            if (_running is null) return;
            var foreground = OpenWindows.Foreground;
            _peek.Front(foreground);
            foreach (var surface in _surfaces) Uncover(surface, foreground);
            NotePlaying();
            if (!IsPlaying) _ = Task.Run(() => _calm.Front(foreground));
            DispatcherTimer.RunOnce(LookBeside, TimeSpan.FromMilliseconds(250)); // cuando la ventana ya se ha pintado
            _ = NameAppAsync();
        });
    }

    private int _ticks;
    private bool _looksLater;

    // Con un juego delante no se lee la pantalla.
    private void LookBeside()
    {
        if (IsPlaying || _running is null) return;
        // Leer la pantalla hace esperar a la tarjeta gráfica: en pleno movimiento se notaría.
        if (IsMoving)
        {
            if (_looksLater) return;
            _looksLater = true;
            DispatcherTimer.RunOnce(() => { _looksLater = false; LookBeside(); }, TimeSpan.FromMilliseconds(400));
            return;
        }
        foreach (var surface in _surfaces.Where(s => s.Cover == 0))
        {
            surface.Bar?.LookBeside();
            surface.Dock.LookBeside();
        }
    }

    private DateTime _pinsChecked;
    private Dictionary<string, DateTime>? _missing;

    /// <summary>Las apps desinstaladas dejan de salir en el dock. Se espera un minuto, porque al actualizarse también desaparecen un momento.</summary>
    private async Task CheckPinsAsync()
    {
        _pinsChecked = DateTime.UtcNow;
        if (_followsTaskbar) await Task.Run(FollowTaskbar);
        var pins = DockSettings.Load(Services.DockFile).Pinned ?? [];
        var gone = await Task.Run(() => pins.Where(Apps.IsGone).ToList());
        if (gone.Count > 0 && await Task.Run(() => Moved(gone)) is { Count: > 0 } moved)
        {
            DockSettings.Change(Services.DockFile, s => s.Pinned = s.Pinned?.Select(p => moved.GetValueOrDefault(p, p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            gone.RemoveAll(moved.ContainsKey);
        }
        var since = _missing is null ? DateTime.MinValue : _pinsChecked; // lo que ya faltaba al abrir no se está actualizando
        _missing = gone.ToDictionary(p => p, p => _missing?.GetValueOrDefault(p, since) ?? since, StringComparer.OrdinalIgnoreCase);
        var hidden = _missing.Where(m => _pinsChecked - m.Value > TimeSpan.FromMinutes(1)).Select(m => m.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in hidden.Except(DockWindow.Gone)) Services.Log.Write($"El dock ya no enseña {Core.Launcher.FromPath(path).Name}: se ha desinstalado");
        DockWindow.Gone = hidden;
    }

    private static Dictionary<string, string> Moved(List<string> gone)
    {
        var menu = Core.Launcher.StartMenu();
        return gone.Select(p => (Old: p, New: Apps.Settle(p, menu))).Where(m => m.Old != m.New && !Apps.IsGone(m.New)).DistinctBy(m => m.Old, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(m => m.Old, m => m.New, StringComparer.OrdinalIgnoreCase);
    }

    private readonly Dictionary<nint, long> _firstSeen = [];
    private const int LoadTime = 1500;

    private bool HasLoaded(nint window)
    {
        if (!_firstSeen.TryGetValue(window, out var seen))
        {
            foreach (var gone in _firstSeen.Keys.Where(w => !OpenWindows.IsThere(w)).ToList()) _firstSeen.Remove(gone);
            _firstSeen[window] = seen = Environment.TickCount64;
            DispatcherTimer.RunOnce(OnFront, TimeSpan.FromMilliseconds(LoadTime + 20));
        }
        return Environment.TickCount64 - seen >= LoadTime;
    }

    private void Uncover(Surface surface, nint foreground)
    {
        var area = surface.Screen.Area;
        var before = surface.Cover;
        if (OpenWindows.ProcessOf(foreground) != Environment.ProcessId && OpenWindows.CoversScreen(foreground, area)) surface.Cover = foreground;
        // Un menú de la propia barra se abre encima sin quitar nada.
        else if (before != 0 && _launchpad is null && OpenWindows.ProcessOf(foreground) == Environment.ProcessId && OpenWindows.StillCovers(before, area)) { }
        // Al usar otra pantalla el juego sigue en la suya.
        else if (before != 0 && (!OpenWindows.IsDesktop(foreground) && OpenWindows.AreaOf(foreground) is { } used && surface.Screen.Holds(used) || !OpenWindows.StillCovers(before, area))) surface.Cover = 0;
        // Con una maximizada se apartan el dock y la barra, y siguen apartados si se le abre delante un cuadro o una ventana pequeña.
        bool IsFull(nint window) => OpenWindows.IsMaximized(window) && OpenWindows.AreaOf(window) is { } at && surface.Screen.Holds(at);
        if (OpenWindows.ProcessOf(foreground) != Environment.ProcessId && IsFull(foreground)) surface.Maximized = foreground;
        else if (surface.Maximized != 0 && !IsFull(surface.Maximized)) surface.Maximized = 0;
        // Al apartarse la barra, Windows agranda la ventana maximizada. En una que se está abriendo eso la vacía un instante: se espera a que haya cargado.
        var frees = _barHides == DockSettings.Always || _barHides == DockSettings.WhenMaximized && surface.Maximized != 0 && (surface.Bar?.IsAway == true || HasLoaded(surface.Maximized));
        if (_style == DockSettings.GlassBar)
        {
            frees = _shown.BarStepsAside && surface.Maximized != 0 && (surface.Bar?.IsAway == true || HasLoaded(surface.Maximized));
        }
        surface.Dock.Front = foreground;
        surface.Dock.IsLow = _style == DockSettings.GlassBar ? frees : surface.Maximized != 0;
        if (surface.Cover != before) surface.IsGame = surface.Cover != 0 && Games.IsGame(surface.Cover);
        surface.Bar?.StepAside(frees || _style == DockSettings.Mac && surface.Cover != 0 && _barHides != DockSettings.Never, frees, surface.Maximized != 0 && surface.Cover == 0);
        // En pantalla completa sigue escondida arriba, menos con un juego. La pequeña va abajo y se quita siempre.
        if (surface.Bar is not null) surface.Bar.IsVisible = surface.Cover == 0 || _style == DockSettings.Mac && !surface.IsGame;
        if (surface.Cover != 0 == (before != 0)) return;
        surface.Dock.SetVisible(surface.Cover == 0);
        if (surface.Cover != 0) return;
        // Al cerrar un juego Windows saca su barra: se esconde del todo aunque antes hubiera insistido.
        (_restUntil, _hidden) = (default, 0);
        HideTaskbar();
        Raise(surface);
    }

    private void Raise(Surface surface)
    {
        surface.Bar?.Raise();
        if (_style == DockSettings.GlassBar && surface.Bar is not null) surface.Dock.StayAbove(surface.Bar);
        else surface.Dock.Raise();
    }

    private bool _wasCovered;

    // Las ventanas siguen a la vista pero no responden: vuelven a ponerse delante.
    private void Uncover(Surface surface)
    {
        if (!_hidesTaskbar || DateTime.UtcNow <= _taskbarUntil || surface.Cover != 0 || !surface.Dock.IsCovered && surface.Bar?.IsCovered != true) return;
        if (!_wasCovered) Services.Log.Write($"La barra de Windows se quedaba con los clics: se vuelve a poner delante la de Axentra. {Taskbar.Describe()}");
        _wasCovered = true;
        Raise(surface);
    }

    /// <summary>Devuelve a Windows la memoria que usó el lanzador.</summary>
    private void FreeMemory()
    {
        if (_launchpad is null) Rest.Now();
    }

    // Con el lanzador desactivado, los botones abren lo de Windows, como su tecla.
    private void OpenApps() => OpenLauncherOr(0x5B);
    private void SearchApps() => ToggleSpotlight();

    private void OpenLauncherOr(params byte[] keys)
    {
        if (_router.WindowsKeyOpensLauncher) ToggleLaunchpad();
        else Task.Run(() => KeySender.Press(keys));
    }

    private void ToggleLaunchpad()
    {
        if (_launchpad is not null) { _launchpad.Leave(); return; }
        _spotlight?.Leave();
        _mission?.Cancel();
        var screen = Core.Monitor.All().FirstOrDefault(m => m.IsPrimary); // siempre en la principal, esté donde esté el ratón
        _launchpad = new LaunchpadWindow(_surfaces.Count > 0, screen);
        // El lanzador se queda con la pantalla entera: el dock se baja y vuelve igual al cerrarlo.
        void Settle(bool keeps)
        {
            foreach (var surface in _surfaces.Where(s => s.Screen == screen))
            {
                surface.Dock.IsAway = !keeps;
                _launchpad!.DockSpace = keeps ? surface.Dock.SpaceBelow : 0;
                if (keeps && _style == DockSettings.GlassBar) Raise(surface);
                else if (keeps) surface.Dock.Raise();
            }
        }
        _launchpad.KeepsDockChanged += Settle;
        Settle(_launchpad.KeepsDock);
        _launchpad.Closed += (_, _) =>
        {
            _launchpad = null;
            foreach (var surface in _surfaces) surface.Dock.IsAway = false;
            // Lo recién abierto cambia el orden: se deja listo ahora para que no se muevan los iconos al volver.
            DispatcherTimer.RunOnce(async () => { await LaunchpadModel.PreloadAsync(); FreeMemory(); Rest.Soon(); }, TimeSpan.FromSeconds(3));
        };
        _launchpad.Show();
        _launchpad.Activate();
        // Por encima del lanzador, que acaba de ponerse delante.
        DispatcherTimer.RunOnce(() => { if (_launchpad?.KeepsDock == true) Settle(true); }, TimeSpan.FromMilliseconds(60));
    }

    private void Quit()
    {
        if (_running is null) return;
        Presence.End();
        _timer.Stop();
        _watch?.Dispose();
        _hidesTaskbar = false;
        ListenTaskbar();
        _hook?.Dispose();
        WatchStart(false);
        _peek.Close();
        _date.Apply(new(), null);
        _cards.Apply(new(), _weather);
        _launchpad?.Close();
        _spotlight?.Close();
        _mission?.Drop();
        CloseSurfaces();
        QuietWindows(false);
        Banners.Follow(false);
        Remember(null);
        DockControl.RestoreTaskbar();
        _calm.Dispose();
        _running.ReleaseMutex();
        _running.Dispose();
        _running = null;
        shutdown();
    }
}
