using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Algo sobre el fondo de pantalla: detrás de todas las ventanas y delante del escritorio.</summary>
public abstract class DeskWindow : Window
{
    private readonly Control _drawing;
    private readonly bool _isLocked;
    private readonly Func<WidgetSettings, IDeskPlace> _part;
    private nint _handle;
    private bool _moved;

    /// <param name="part">Lo suyo dentro de las opciones guardadas.</param>
    protected DeskWindow(string title, Control drawing, WidgetSettings settings, Func<WidgetSettings, IDeskPlace> part)
    {
        (_drawing, _part, Settings, _isLocked) = (drawing, part, settings, part(settings).Locked);
        Title = title;
        WindowDecorations = WindowDecorations.None;
        CanResize = ShowInTaskbar = ShowActivated = false;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Content = _drawing;
        Loaded += (_, _) => Place(); // hasta estar en su ventana las letras no tienen su tamaño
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
        Item(Icons.Pin, "Bloquear en su sitio", () => Change(s => part(s).Locked = true));
        Item(Icons.Close, "Quitar", () => Change(s => part(s).Enabled = false));
        _drawing.ContextMenu = menu;
        menu.Opened += (_, _) => MenuGuard.Watch(menu.Close);
        _drawing.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _moved = true;
            BeginMoveDrag(e);
        };
    }

    protected WidgetSettings Settings { get; set; }
    /// <summary>Centro del borde de arriba mientras no se ha movido.</summary>
    protected abstract (int X, int Y) FirstPlace(Core.Monitor screen);

    private static async void Change(Action<WidgetSettings> change)
    {
        SharedFile.Change(Services.WidgetFile, change);
        await DockControl.ApplyAsync();
    }

    private void SavePlace()
    {
        _moved = false;
        var (x, y) = (Position.X + (int)(Bounds.Width * RenderScaling / 2), Position.Y);
        void Keep(WidgetSettings settings) => (_part(settings).X, _part(settings).Y) = (x, y);
        Keep(Settings);
        _ = Task.Run(() => SharedFile.Change<WidgetSettings>(Services.WidgetFile, Keep));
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

    /// <summary>Se llama a menudo.</summary>
    /// <param name="isResized">Ha cambiado lo que mide.</param>
    protected void Settle(bool isResized)
    {
        if (isResized || !IsVisible) Place();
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
        var (x, y) = _part(Settings).Place([.. screens.Select(s => s.Area)], FirstPlace(primary));
        var scale = (screens.FirstOrDefault(s => x >= s.Area.Left && x < s.Area.Right && y >= s.Area.Top && y < s.Area.Bottom) ?? primary).Scale;
        (Width, Height) = (_drawing.DesiredSize.Width, _drawing.DesiredSize.Height);
        Position = new(x - (int)(Width * scale / 2), y);
        OnPlaced();
    }

    protected virtual void OnPlaced() { }
}

/// <summary>La fecha y la hora.</summary>
public sealed class DateWindow(WidgetSettings settings, DateDrawing drawing) : DeskWindow("Fecha y hora de Axentra", drawing, settings, s => s)
{
    protected override (int X, int Y) FirstPlace(Core.Monitor screen) => new WidgetSettings().Place([], screen.Area);

    /// <summary>Casi siempre solo mira el reloj.</summary>
    public void Update(WidgetSettings settings, string? sky, int? processor)
    {
        Settings = settings;
        (drawing.SkyText, drawing.Processor) = (sky, processor);
        Settle(drawing.Show(settings, DateTime.Now));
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
        _window ??= new(settings, new());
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
