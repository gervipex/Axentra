using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Proceso del dock: abre sus ventanas, mira qué hay abierto y lo devuelve todo al salir.</summary>
public sealed class DockHost(Action shutdown)
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private Mutex? _running;
    private DockWindow? _dock;
    private TopBarWindow? _bar;
    private LaunchpadWindow? _launchpad;
    private bool _covered;

    public async void Start()
    {
        _running = new Mutex(true, DockControl.RunningName, out var first);
        if (!first) { shutdown(); return; }
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, DockControl.QuitName);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.UIThread.Post(Quit), null, Timeout.Infinite, true);
        // Al apagar el PC también se devuelve la barra de Windows.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DockControl.RestoreTaskbar();

        var settings = DockSettings.Change(Services.DockFile, s =>
        {
            s.Pinned ??= FirstPins();
            if (s.HideTaskbar) s.TaskbarWasHidden ??= Taskbar.AutoHide;
        });
        if (settings.HideTaskbar)
        {
            Taskbar.AutoHide = true;
            await Task.Delay(500); // la barra tarda en soltar su sitio
        }
        if (settings.TopBar)
        {
            _bar = new TopBarWindow(ToggleLaunchpad);
            _bar.Show();
        }
        _dock = new DockWindow(settings, ToggleLaunchpad);
        _dock.Show();
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Update();
    }

    private static List<string> FirstPins()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        string[] usual = ["Google Chrome", "Microsoft Edge", "Firefox", "Brave", "Word", "Excel", "Outlook", "Spotify", "WhatsApp", "Visual Studio Code"];
        var menu = Core.Launcher.StartMenu();
        return [explorer, .. Services.Settings.Pinned, .. usual.Select(n => menu.FirstOrDefault(i => i.Name == n)?.Path).OfType<string>().Except(Services.Settings.Pinned).Take(6)];
    }

    private void Update()
    {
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
        _dock.Refresh(OpenWindows.List().Where(w => w.ProcessId != Environment.ProcessId).ToList());
        _bar?.Refresh(foreground);
    }

    private void ToggleLaunchpad()
    {
        if (_launchpad is not null) { _launchpad.Leave(); return; }
        _launchpad = new LaunchpadWindow();
        _launchpad.Closed += (_, _) => _launchpad = null;
        _launchpad.Show();
        _launchpad.Activate();
    }

    private void Quit()
    {
        _timer.Stop();
        _launchpad?.Close();
        _dock?.Close();
        _bar?.Close();
        DockControl.RestoreTaskbar();
        _running!.ReleaseMutex();
        _running.Dispose();
        shutdown();
    }
}
