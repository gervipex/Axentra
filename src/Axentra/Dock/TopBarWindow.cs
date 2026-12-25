using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Lo que enseña la barra en un momento dado.</summary>
public sealed record BarState(string? App, bool HasNetwork, bool ShowsCable, (int Percent, bool Muted)? Volume, (int Percent, bool Charging)? Battery,
    bool Bluetooth, InputLanguage? Language, IReadOnlyList<TrayApp> Tray);

/// <summary>Lee el estado del PC fuera del hilo que dibuja. Lo que cambia poco se mira cada varios segundos.</summary>
public sealed class BarReader
{
    private BarState _last = new(null, true, false, null, null, false, null, []);
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _read, _trayRead;
    private nint _shown = -1;
    private bool _hasWifi = true;

    public BarState Read(nint foreground)
    {
        var owner = OpenWindows.ProcessOf(foreground);
        if (foreground != _shown && owner != Environment.ProcessId)
        {
            _shown = foreground;
            var path = ProcessService.PathOf(owner);
            var name = path is not null && File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileDescription : null;
            _last = _last with { App = string.IsNullOrWhiteSpace(name) ? "Escritorio" : name };
        }
        if (owner != Environment.ProcessId) _last = _last with { Language = InputLanguages.All().Count > 1 ? InputLanguages.Current(foreground) : null };
        var now = DateTime.UtcNow;
        if (now - _read > TimeSpan.FromSeconds(3))
        {
            _read = now;
            using (var wifi = Wifi.Open()) _hasWifi = wifi is not null;
            _last = _last with
            {
                HasNetwork = NetworkInterface.GetIsNetworkAvailable(), ShowsCable = !_hasWifi || Wifi.HasCable, Battery = Desktop.Battery(), Bluetooth = Core.Bluetooth.IsOn,
                Volume = Core.Volume.Read() is { } volume ? (volume.Percent, volume.Muted) : null,
            };
        }
        if (now - _trayRead > TimeSpan.FromSeconds(20))
        {
            _trayRead = now;
            _last = _last with { Tray = TrayApps.List(Services.Registry, TrayApps.RunningPaths(), p => _names.TryGetValue(p, out var name) ? name : _names[p] = TrayApps.NameOf(p)) };
        }
        return _last;
    }
}

/// <summary>Barra superior: menú del equipo, app activa y estado del PC.</summary>
public sealed class TopBarWindow : Window
{
    private const double BarHeight = 30;
    private readonly TextBlock _app = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _battery = new() { VerticalAlignment = VerticalAlignment.Center }, _clock = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Avalonia.Controls.Shapes.Path _network, _volume;
    private readonly TextBlock _language = new() { FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _promoted = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Button _trayButton, _languageButton, _bluetoothButton;
    private IReadOnlyList<TrayApp> _tray = [];
    private readonly Border _charge = new() { Height = 6, CornerRadius = new(1.5), Margin = new(3, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _batteryButton;
    private BarPanel? _panel;
    private (string? Title, DateTime At) _closed;
    private nint _handle;

    private readonly Core.Monitor _screen;

    public TopBarWindow(Core.Monitor screen, Action toggleLaunchpad, Action close, Action showTaskbar)
    {
        _screen = screen;
        Position = new PixelPoint(screen.Area.Left, screen.Area.Top);
        Title = "Barra de Axentra";
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Classes.Add("topbar");
        Background = Brushes.Transparent;
        // Tapa del todo lo que hay debajo: las ventanas maximizadas meten ahí unos píxeles y se verían.
        var glass = new LiquidGlass { FollowsWallpaper = true, Radius = 0, Rim = 0, Strength = 0.22 };
        glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("BarBg"));
        glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));

        var logo = Button(new Image { Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Axentra/Assets/logo.png"))), Width = 18, Height = 18 }, "Menú de Axentra", null);
        logo.Flyout = Menu(close, showTaskbar);
        _network = Line(Icons.Wifi);
        _volume = Line(Icons.ForAction("subir-volumen"));
        var charge = new Panel { Width = 24, Height = 12, VerticalAlignment = VerticalAlignment.Center, Children = { BatteryShape(), _charge } };
        _charge.Bind(Border.BackgroundProperty, this.GetResourceObservable("Ink"));
        _batteryButton = PanelButton(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { charge, _battery } }, "Batería", () => new BatteryPanel());
        _trayButton = PanelButton(Line("M5,7.5 L10,12.5 L15,7.5"), "Apps en segundo plano", () => new TrayPanel(_tray, showTaskbar));
        _languageButton = PanelButton(_language, "Idioma del teclado", () => new LanguagePanel(OpenWindows.Foreground));
        _bluetoothButton = PanelButton(Line(Icons.Bluetooth), "Bluetooth", () => new BluetoothPanel());
        foreach (var hidden in new[] { _trayButton, _languageButton, _bluetoothButton }) hidden.IsVisible = false;
        var networkButton = PanelButton(_network, "Red", () => new WifiPanel());
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { logo, _app } };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right,
            Children =
            {
                _trayButton,
                _promoted,
                Button(Line(Icons.Search), "Buscar una app", toggleLaunchpad),
                _languageButton,
                _bluetoothButton,
                networkButton,
                PanelButton(_volume, "Volumen", () => new VolumePanel()),
                _batteryButton,
                PanelButton(Line(Icons.Controls), "Centro de control", () => new ControlPanel(() => networkButton.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)))),
                Button(Line(Icons.Bell), "Avisos", () => Desktop.PressWindowsKey('N')),
                PanelButton(_clock, "Calendario", () => new CalendarPanel()),
            },
        };
        // Windows no deja que la ventana sea más baja de unos 39 píxeles: lo que sobra se recorta al abrirla.
        Content = new Panel { Height = BarHeight, VerticalAlignment = VerticalAlignment.Top, Children = { glass, new Panel { Margin = new(8, 0), Children = { left, right } } } };
    }

    private static Avalonia.Controls.Shapes.Path Line(string data)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data), Width = 20, Height = 20, StrokeThickness = 1.5, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        path.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, path.GetResourceObservable("Ink"));
        return path;
    }

    private static Avalonia.Controls.Shapes.Path BatteryShape()
    {
        var shape = Line("M2.5,0.5 H18.5 A2,2 0 0 1 20.5,2.5 V9.5 A2,2 0 0 1 18.5,11.5 H2.5 A2,2 0 0 1 0.5,9.5 V2.5 A2,2 0 0 1 2.5,0.5 Z M22.8,4.5 V7.5");
        (shape.Width, shape.Height, shape.StrokeThickness) = (24, 12, 1.2);
        return shape;
    }

    private static Button Button(Control content, string tip, Action? action)
    {
        var button = new Button { Content = content, Classes = { "flat" }, Padding = new(10, 2), CornerRadius = new(12), Height = 24, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Un botón que abre su panel debajo; al volver a pulsarlo lo cierra.</summary>
    private Button PanelButton(Control content, string name, Func<BarPanel> create)
    {
        var button = Button(content, name, null);
        button.Click += (_, _) =>
        {
            // Al pulsar el botón el panel pierde el foco y se cierra solo: eso ya es el segundo clic.
            var same = _panel?.Title == name || _closed.Title == name && DateTime.UtcNow - _closed.At < TimeSpan.FromMilliseconds(400);
            _panel?.Close();
            if (same) return;
            var panel = _panel = create();
            panel.Closed += (_, _) =>
            {
                _closed = (panel.Title, DateTime.UtcNow);
                if (_panel == panel) _panel = null;
            };
            var corner = button.PointToScreen(new Point(button.Bounds.Width, 0));
            panel.ShowUnder(corner.X, Position.Y + (int)Math.Round(BarHeight * _screen.Scale), Bounds(_screen), _screen.Scale);
        };
        return button;
    }

    private static MenuFlyout Menu(Action close, Action showTaskbar)
    {
        static MenuItem Item(string text, Action? action)
        {
            var item = new MenuItem { Header = text };
            if (action is not null) item.Click += (_, _) => action();
            return item;
        }
        static MenuItem Confirm(string text, string yes, Action action)
        {
            var item = Item(text, null);
            item.Items.Add(Item(yes, action));
            return item;
        }
        return new MenuFlyout
        {
            Items =
            {
                Item("Abrir Axentra", () => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--page apariencia") { UseShellExecute = false })?.Dispose()),
                Item("Configuración de Windows", () => Process.Start(new ProcessStartInfo("explorer.exe", "ms-settings:"))?.Dispose()),
                new Separator(),
                Item("Bloquear", Desktop.Lock),
                Item("Suspender", Desktop.Sleep),
                Confirm("Reiniciar", "Sí, reiniciar ahora", () => Desktop.PowerOff(restart: true)),
                Confirm("Apagar", "Sí, apagar ahora", () => Desktop.PowerOff(restart: false)),
                new Separator(),
                Item("Ver la barra de Windows 20 segundos", showTaskbar),
                Item("Quitar el estilo Mac", () =>
                {
                    DockSettings.Change(Services.DockFile, s => s.Enabled = false);
                    DockControl.SetLogin();
                    close();
                }),
            },
        };
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        var (area, scale) = (Bounds(_screen), _screen.Scale);
        (Width, Height) = (area.Width / scale, BarHeight);
        _handle = TryGetPlatformHandle()!.Handle;
        OpenWindows.MakePanel(_handle);
        Taskbar.Reserve(_handle, Taskbar.Top, new() { Left = area.X, Right = area.Right, Top = area.Y, Bottom = area.Y + (int)Math.Round(BarHeight * scale) });
        OpenWindows.Clip(_handle, new() { Right = area.Width, Bottom = (int)Math.Round(BarHeight * scale) });
        Position = new PixelPoint(area.X, area.Y);
        Backdrop.Changed += FitColors;
        FitColors();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        Backdrop.Changed -= FitColors;
        _panel?.Close();
        Taskbar.Release(_handle);
        base.OnClosing(e);
    }

    private void FitColors() =>
        RequestedThemeVariant = Backdrop.VariantFor(new(Position, PixelSize.FromSize(new Size(Width, BarHeight), _screen.Scale)), Bounds(_screen));

    private static new PixelRect Bounds(Core.Monitor screen) => new(screen.Area.Left, screen.Area.Top, screen.Area.Width, screen.Area.Height);

    public void Refresh(BarState state)
    {
        var now = DateTime.Now;
        _clock.Text = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(now.ToString("ddd d MMM")) + now.ToString("   HH:mm");
        if (state.App is not null) _app.Text = state.App;
        _battery.Text = state.Battery is { } battery ? $"{battery.Percent} %{(battery.Charging ? " ⚡" : "")}" : "";
        _batteryButton.IsVisible = _battery.Text.Length > 0;
        _charge.Width = 15.0 * (state.Battery?.Percent ?? 0) / 100;
        Show(_volume, Icons.ForAction(state.Volume switch { null or { Muted: true } or { Percent: 0 } => "silenciar", { Percent: < 50 } => "bajar-volumen", _ => "subir-volumen" }));
        Show(_network, state.ShowsCable ? Icons.Cable : Icons.Wifi);
        _network.Opacity = state.HasNetwork ? 1 : 0.35;
        _bluetoothButton.IsVisible = state.Bluetooth;
        _language.Text = state.Language?.Short;
        _languageButton.IsVisible = state.Language is not null;
        ShowTray(state.Tray);
    }

    // Solo si es otro dibujo: cambiarlo repinta la barra entera.
    private static void Show(Avalonia.Controls.Shapes.Path path, string data)
    {
        if (path.Tag as string == data) return;
        path.Tag = data;
        path.Data = Geometry.Parse(data);
    }

    private void ShowTray(IReadOnlyList<TrayApp> apps)
    {
        if (apps.Select(a => (a.Path, a.IsPromoted)).SequenceEqual(_tray.Select(a => (a.Path, a.IsPromoted)))) return;
        _tray = apps;
        _trayButton.IsVisible = apps.Count > 0;
        _promoted.Children.Clear();
        const int most = 6;
        foreach (var app in apps.Where(a => a.IsPromoted).Take(most))
        {
            var button = Button(TrayPanel.Picture(app, 16), app.Name, () => TrayPanel.Open(app));
            button.Padding = new(6, 2);
            _promoted.Children.Add(button);
        }
    }
}
