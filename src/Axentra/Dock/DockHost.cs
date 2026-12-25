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
    private DockWindow? _dock;
    private TopBarWindow? _bar;
    private LaunchpadWindow? _launchpad;
    private DateTime _keysRead;
    private readonly SemaphoreSlim _turn = new(1);
    private DateTime _taskbarUntil, _wallpaperRead;
    private readonly BarReader _barReader = new();
    private readonly GameOverlay _game = new();
    private bool _covered, _hidesTaskbar, _reading;

    public async void Start(bool atLogin)
    {
        _running = new Mutex(true, DockControl.RunningName, out var first);
        if (!first) { Dispatcher.UIThread.Post(shutdown); return; } // antes de arrancar del todo no se puede cerrar
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, DockControl.QuitName);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.UIThread.Post(Quit), null, Timeout.Infinite, true);
        // Al apagar el PC también se devuelve la barra de Windows.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DockControl.RestoreTaskbar();

        var reload = new EventWaitHandle(false, EventResetMode.AutoReset, DockControl.ReloadName);
        ThreadPool.RegisterWaitForSingleObject(reload, (_, _) => Dispatcher.UIThread.Post(() => _ = ReloadAsync()), null, Timeout.Infinite, false);
        await ReloadAsync(atLogin);
        _timer.Tick += (_, _) => Update();
        _timer.Start();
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
            await ReadWallpaperAsync();
            Backdrop.Repaint();
            ViewModels.SettingsViewModel.ApplyTheme(Services.Settings.Theme);
            ReadKeys();
            var settings = DockSettings.Load(Services.DockFile);
            _router.WindowsKeyOpensLauncher = SharedFile.Load<LauncherSettings>(Services.LauncherFile).Enabled || settings is { Enabled: true, WindowsKey: true };
            _game.Apply(GameSettings.Load(Services.GameFile));
            SetHook(_router.Keys.Enabled || _router.WindowsKeyOpensLauncher);
            if (!settings.Enabled || atLogin && !settings.AtLogin) { CloseDock(); return; }
            var (pins, first) = settings is { HasTaskbarPins: true, Pinned: not null } ? ([], []) : await Task.Run(() => (TaskbarPins.Read(Services.Registry), FirstPins()));
            if (DockWindow.StoreNames.Count == 0) DockWindow.StoreNames = await Task.Run(() => StoreApps.List().DistinctBy(a => a.Path).ToDictionary(a => a.Path, a => a.Name, StringComparer.OrdinalIgnoreCase));
            settings = DockSettings.Change(Services.DockFile, s =>
            {
                if (!s.HasTaskbarPins || s.Pinned is null) (s.Pinned, s.HasTaskbarPins) = (TaskbarPins.Merge(pins, s.Pinned, first), true);
                if (s.HideTaskbar) s.TaskbarWasHidden ??= Taskbar.AutoHide;
            });
            if (!settings.HideTaskbar) DockControl.RestoreTaskbar();
            else if (!Taskbar.AutoHide)
            {
                Taskbar.AutoHide = true;
                await Task.Delay(500); // la barra tarda en soltar su sitio
            }
            _hidesTaskbar = settings.HideTaskbar;
            HideTaskbar();
            if (!settings.TopBar) { _bar?.Close(); _bar = null; }
            else if (_bar is null)
            {
                _bar = new TopBarWindow(ToggleLaunchpad, () => _ = ReloadAsync(), ShowTaskbarForAWhile);
                _bar.Show();
            }
            if (_dock is not null) { _dock.Apply(settings); return; }
            _dock = new DockWindow(settings, ToggleLaunchpad);
            _dock.Show();
            HideTaskbar();
        }
        finally { _turn.Release(); }
    }

    // Windows la vuelve a enseñar por su cuenta, por ejemplo al abrir el menú Inicio.
    private void HideTaskbar()
    {
        if (_hidesTaskbar && _dock is not null && DateTime.UtcNow > _taskbarUntil) Taskbar.IsShown = false;
    }

    private void ShowTaskbarForAWhile()
    {
        _taskbarUntil = DateTime.UtcNow.AddSeconds(20);
        Taskbar.IsShown = true;
        Taskbar.AutoHide = false;
        DispatcherTimer.RunOnce(() => { if (_hidesTaskbar && _dock is not null) Taskbar.AutoHide = true; }, TimeSpan.FromSeconds(20));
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

    private void CloseDock()
    {
        _dock?.Close();
        _bar?.Close();
        (_dock, _bar, _hidesTaskbar) = (null, null, false);
        DockControl.RestoreTaskbar();
        if (!DockControl.IsNeeded) Quit();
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

    // Se ejecuta en el hilo del teclado: decide y deja el trabajo para otro.
    private bool OnKey(int key, bool down, string name)
    {
        var (outcome, action) = _router.Handle(key, down, KeyHook.AnyModifier, KeyHook.CtrlAlt);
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

    private static Task ReadWallpaperAsync()
    {
        var (width, height) = Desktop.ScreenSize;
        return Backdrop.CheckAsync(new(0, 0, width, height));
    }

    private async void Update()
    {
        if (DateTime.UtcNow - _wallpaperRead > TimeSpan.FromSeconds(3))
        {
            _wallpaperRead = DateTime.UtcNow;
            _ = ReadWallpaperAsync();
        }
        ReadKeys();
        HideTaskbar();
        if (_dock is null) return;
        var foreground = OpenWindows.Foreground;
        var covered = OpenWindows.ProcessOf(foreground) != Environment.ProcessId && OpenWindows.CoversScreen(foreground, _dock.ScreenArea);
        if (covered != _covered)
        {
            _covered = covered;
            _dock.SetVisible(!covered);
            if (_bar is not null) _bar.IsVisible = !covered;
        }
        if (covered) return;
        if (_reading) return;
        _reading = true;
        try
        {
            // Preguntar a Windows tarda a ratos: en este hilo cortaría la animación.
            var (windows, state) = await Task.Run(() => (OpenWindows.List().Where(w => w.ProcessId != Environment.ProcessId).ToList(), _barReader.Read(foreground)));
            if (_running is null) return;
            _dock?.Refresh(windows);
            _bar?.Refresh(state);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error al actualizar el dock: {e.Message}"); }
        finally { _reading = false; }
    }

    /// <summary>Devuelve a Windows la memoria que usó el lanzador.</summary>
    private void FreeMemory()
    {
        if (_launchpad is null) _ = Task.Run(() => GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true));
    }

    private void ToggleLaunchpad()
    {
        if (_launchpad is not null) { _launchpad.Leave(); return; }
        _launchpad = new LaunchpadWindow(_dock?.TakenHeight ?? 0);
        _launchpad.Closed += (_, _) =>
        {
            _launchpad = null;
            DispatcherTimer.RunOnce(FreeMemory, TimeSpan.FromSeconds(3));
        };
        _launchpad.Show();
        _launchpad.Activate();
        _dock?.Raise(); // como en el Mac, el dock sigue a la vista
    }

    private void Quit()
    {
        if (_running is null) return;
        _timer.Stop();
        _hidesTaskbar = false;
        _hook?.Dispose();
        _game.Apply(new());
        _launchpad?.Close();
        _dock?.Close();
        _bar?.Close();
        DockControl.RestoreTaskbar();
        _running.ReleaseMutex();
        _running.Dispose();
        _running = null;
        shutdown();
    }
}
