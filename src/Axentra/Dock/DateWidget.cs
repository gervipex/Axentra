using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>La fecha y la hora sobre el fondo de pantalla: detrás de todas las ventanas y delante del escritorio.</summary>
public sealed class DateWindow : Window
{
    private readonly DateDrawing _drawing = new();
    private readonly bool _isLocked;
    private WidgetSettings _settings;
    private nint _handle;
    private bool _moved;

    public DateWindow(WidgetSettings settings)
    {
        (_settings, _isLocked) = (settings, settings.Locked);
        Title = "Fecha y hora de Axentra";
        WindowDecorations = WindowDecorations.None;
        CanResize = ShowInTaskbar = ShowActivated = false;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Content = _drawing;
        Win32Properties.AddWndProcHookCallback(this, (nint _, uint message, nint w, nint l, ref bool handled) =>
        {
            const uint styleChanging = 0x7C, positionChanging = 0x46, moved = 0x232;
            if (message == styleChanging && _isLocked) OpenWindows.KeepClicksThrough(w, l);
            if (message == positionChanging) OpenWindows.KeepOnDesktop(l);
            if (message == moved && _moved) SavePlace();
            return 0;
        });
        if (_isLocked) return;
        Cursor = new Cursor(StandardCursorType.SizeAll);
        var menu = new ContextMenu();
        void Item(string icon, string text, Action run)
        {
            var item = new MenuItem { Header = text, Icon = BarPanel.Line(icon) };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Item(Icons.Gear, "Editar", () => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--page fecha") { UseShellExecute = false })?.Dispose());
        Item(Icons.Pin, "Bloquear en su sitio", () => Change(s => s.Locked = true));
        Item(Icons.Close, "Quitar", () => Change(s => s.Enabled = false));
        _drawing.ContextMenu = menu;
        menu.Opened += (_, _) => MenuGuard.Watch(menu.Close);
        _drawing.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _moved = true;
            BeginMoveDrag(e);
        };
    }

    private static async void Change(Action<WidgetSettings> change)
    {
        SharedFile.Change(Services.WidgetFile, change);
        await DockControl.ApplyAsync();
    }

    private void SavePlace()
    {
        _moved = false;
        var (x, y) = (Position.X + (int)(Bounds.Width * RenderScaling / 2), Position.Y);
        (_settings.X, _settings.Y) = (x, y);
        _ = Task.Run(() => SharedFile.Change<WidgetSettings>(Services.WidgetFile, s => (s.X, s.Y) = (x, y)));
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _handle = TryGetPlatformHandle()!.Handle;
        OpenWindows.MakePanel(_handle);
        OpenWindows.Free(_handle);
        if (_isLocked) OpenWindows.LetClicksThrough(_handle);
        OpenWindows.PutOnDesktop(_handle);
    }

    /// <summary>Se llama a menudo: casi siempre solo mira el reloj.</summary>
    public void Update(WidgetSettings settings, string? sky, int? processor)
    {
        _settings = settings;
        (_drawing.SkyText, _drawing.Processor) = (sky, processor);
        if (_drawing.Show(settings, DateTime.Now) || !IsVisible) Place();
        if (_handle != 0) OpenWindows.PutOnDesktop(_handle);
    }

    public bool IsSeen => _handle != 0 && OpenWindows.IsSeen(_handle);

    /// <summary>Al cambiar lo que mide se queda centrada en el mismo sitio.</summary>
    public void Place()
    {
        if (_moved) return;
        _drawing.Measure(Size.Infinity);
        var screens = Core.Monitor.All();
        var primary = screens.FirstOrDefault(s => s.IsPrimary) ?? screens.FirstOrDefault();
        if (primary is null) return;
        var (x, y) = _settings.Place([.. screens.Select(s => s.Area)], primary.Area);
        var scale = (screens.FirstOrDefault(s => x >= s.Area.Left && x < s.Area.Right && y >= s.Area.Top && y < s.Area.Bottom) ?? primary).Scale;
        (Width, Height) = (_drawing.DesiredSize.Width, _drawing.DesiredSize.Height);
        Position = new(x - (int)(Width * scale / 2), y);
    }
}

/// <summary>Pone y quita la fecha, y lee el procesador solo si se enseña y se ve.</summary>
public sealed class DateWidget
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);
    private WidgetSettings _settings = new();
    private DateWindow? _window;
    private SystemMonitor? _monitor;
    private int? _processor;
    private DateTime _read;

    public bool ShowsSky => _settings is { Enabled: true, Sky: true };

    public void Apply(WidgetSettings settings, string? sky)
    {
        if (!settings.Enabled || _window is not null && _settings.Locked != settings.Locked)
        {
            _window?.Close();
            _window = null;
        }
        _settings = settings;
        if (!settings.Enabled) { (_monitor, _processor) = (null, null); return; }
        if (settings.Letters == WidgetSettings.Cut) DateDrawing.LoadCut(Services.LettersFile);
        _window ??= new(settings);
        _window.Update(settings, sky, _processor);
        _window.Place();
        _window.Show();
    }

    public void Tick(string? sky)
    {
        if (_window is null) return;
        if (!_settings.Processor) (_monitor, _processor) = (null, null);
        else if (DateTime.UtcNow - _read > Pause)
        {
            _read = DateTime.UtcNow;
            if (_window.IsSeen) _processor = (int)Math.Round((_monitor ??= new()).CpuPercent());
        }
        _window.Update(_settings, sky, _processor);
    }
}
