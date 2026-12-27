using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Ventana sin fondo ni clics que se pone encima del juego.</summary>
public sealed class GameWindow : Window
{
    private const int HotKey = 1;
    private readonly GameNumbers _numbers = new();
    private nint _handle;

    /// <param name="next">Ctrl + Alt + F: pasa al diseño siguiente.</param>
    public GameWindow(Action next)
    {
        Title = "FPS de Axentra";
        WindowDecorations = WindowDecorations.None;
        CanResize = ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Content = _numbers;
        Win32Properties.AddWndProcHookCallback(this, (nint _, uint message, nint w, nint l, ref bool handled) =>
        {
            const uint pressed = 0x312, styleChanging = 0x7C;
            // Al cambiar de tamaño o de sitio la ventana recupera su estilo normal, que se queda con los clics del juego.
            if (message == styleChanging) OpenWindows.KeepClicksThrough(w, l);
            if (message != pressed || w != HotKey) return 0;
            handled = true;
            next();
            return 0;
        });
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        const uint alt = 1, control = 2, noRepeat = 0x4000;
        _handle = TryGetPlatformHandle()!.Handle;
        OpenWindows.MakePanel(_handle);
        OpenWindows.LetClicksThrough(_handle);
        OpenWindows.RegisterHotKey(_handle, HotKey, alt | control | noRepeat, 'F');
    }

    protected override void OnClosed(EventArgs e)
    {
        OpenWindows.UnregisterHotKey(_handle, HotKey);
        base.OnClosed(e);
    }

    /// <param name="design">0 para esconder los números sin soltar el atajo.</param>
    public void Update(GameData data, GameSettings settings, int design, ScreenRect game)
    {
        const double margin = 14;
        _numbers.Opacity = design == 0 ? 0 : 1;
        (_numbers.Design, _numbers.Zoom, _numbers.Data) = (design == 0 ? settings.Design : design, settings.Size / 100.0, data);
        _numbers.Measure(Size.Infinity);
        var (box, scale) = (_numbers.DesiredSize, RenderScaling);
        (Width, Height) = (box.Width, box.Height);
        var (x, y) = GameSettings.Corner(settings.Place, game.Right - game.Left, game.Bottom - game.Top, box.Width * scale, box.Height * scale, margin * scale);
        Position = new PixelPoint(game.Left + (int)Math.Round(x), game.Top + (int)Math.Round(y));
        OpenWindows.Raise(_handle); // algunos juegos se vuelven a poner delante
    }
}

/// <summary>Mira si hay un juego delante y le pone los números. Sin juego no lee nada.</summary>
public sealed class GameOverlay
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private GameSettings _settings = new();
    private GameWindow? _window;
    private FrameTrace? _trace;
    private GraphicsMeter? _graphics;
    private SystemMonitor? _monitor;
    private nint _front;
    private DateTime _started, _retry;
    private Task _closing = Task.CompletedTask;
    private bool _reading, _isDenied, _hidden;
    private int _failure;

    public GameOverlay() => _timer.Tick += (_, _) => Update();

    public void Apply(GameSettings settings)
    {
        _settings = settings;
        (_retry, _isDenied, _hidden) = (default, false, false);
        _timer.IsEnabled = settings.Enabled;
        if (!settings.Enabled) Stop();
    }

    private void Stop()
    {
        _window?.Close();
        (_window, _monitor, _front) = (null, null, 0);
        // Cerrar la escucha espera a Windows.
        if (_trace is { } trace) _closing = Task.Run(trace.Dispose);
        if (_graphics is { } graphics) _ = Task.Run(graphics.Dispose);
        (_trace, _graphics) = (null, null);
    }

    private static Core.Monitor? ScreenOf(nint window) => OpenWindows.AreaOf(window) is { } area ? Core.Monitor.All().FirstOrDefault(m => m.Holds(area)) : null;

    /// <summary>Si la ventana es un juego de los que llevan números.</summary>
    private bool Find(nint window, out int id, out ScreenRect area)
    {
        (id, area) = (OpenWindows.ProcessOf(window), OpenWindows.AreaOf(window) ?? default);
        if (window == 0 || id == Environment.ProcessId) return false;
        var full = ScreenOf(window) is { } screen && OpenWindows.CoversScreen(window, screen.Area);
        return (full || _settings.InWindows) && GameSettings.IsGame(ProcessService.PathOf(id));
    }

    private async void Update()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var front = OpenWindows.Foreground;
            // Al usar otra pantalla el juego sigue en la suya.
            if (!Find(front, out var id, out var area) && !(ScreenOf(_front) is { } its && OpenWindows.StillCovers(_front, its.Area)
                && !(ScreenOf(front) is { } used && used == its && !OpenWindows.IsDesktop(front)) && Find(front = _front, out id, out area))) { Stop(); return; }
            _front = front;
            if (_trace is null && DateTime.UtcNow >= _retry)
            {
                await _closing; // la del juego anterior
                try
                {
                    _trace = await Task.Run(() => new FrameTrace());
                    (_isDenied, _failure) = (false, 0);
                }
                catch (Win32Exception e)
                {
                    // Un fallo al entrar en un juego puede ser de un momento: se vuelve a intentar.
                    _retry = DateTime.UtcNow.AddSeconds(5);
                    _isDenied = !FramePermission.IsReady;
                    if (_failure != e.NativeErrorCode) Services.Log.Write($"FPS: Windows no deja leerlos ({e.NativeErrorCode}, {(_isDenied ? "sin" : "con")} permiso): {e.Message}");
                    _failure = e.NativeErrorCode;
                }
                _started = DateTime.UtcNow;
            }
            _graphics ??= new();
            _monitor ??= new();
            if (_trace is not null) _trace.Process = id;
            var (trace, graphics, monitor) = (_trace, _graphics, _monitor);
            var denied = _isDenied;
            var needsMore = _settings.Design != 1;
            var data = await Task.Run(() => new GameData(trace?.Read(), needsMore ? graphics.Percent() : null, needsMore ? GraphicsMeter.Temperature() : null,
                (int)Math.Round(monitor.CpuPercent()), SystemMonitor.Memory().UsedBytes / 1024.0 / 1024 / 1024, trace is not null ? null : denied ? "sin permiso" : "no disponible"));
            if (!_timer.IsEnabled || _graphics is null) return;
            // Una ventana que no dibuja no es un juego. Al principio los avisos tardan un par de segundos.
            if (data.Frames is null && trace is not null)
            {
                if (DateTime.UtcNow - _started > TimeSpan.FromSeconds(4)) { _window?.Close(); _window = null; }
                return;
            }
            if (_window is null)
            {
                _window = new GameWindow(Next);
                _window.Show();
            }
            _window.Update(data, _settings, _hidden ? 0 : _settings.Design, area);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error en los FPS: {e.Message}"); }
        finally { _reading = false; }
    }

    // Después del último diseño los números se esconden, y la siguiente pulsación vuelve al primero.
    private void Next()
    {
        if (_hidden || _settings.Design < GameSettings.Designs)
        {
            var design = _hidden ? 1 : _settings.Design + 1;
            _hidden = false;
            _settings.Design = design;
            _ = Task.Run(() => SharedFile.Change<GameSettings>(Services.GameFile, s => s.Design = design));
        }
        else _hidden = true;
        Update();
    }
}
