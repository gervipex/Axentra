using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Barra superior: menú del equipo, app activa y estado del PC.</summary>
public sealed class TopBarWindow : Window
{
    private const double BarHeight = 30;
    private readonly TextBlock _app = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _battery = new() { VerticalAlignment = VerticalAlignment.Center }, _clock = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Avalonia.Controls.Shapes.Path _network, _volume;
    private readonly Border _charge = new() { Height = 6, CornerRadius = new(1.5), Margin = new(3, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _batteryButton;
    private BarPanel? _panel;
    private (string? Title, DateTime At) _closed;
    private nint _handle, _shown = -1;
    private DateTime _slowRead;

    public TopBarWindow(Action toggleLaunchpad, Action close, Action showTaskbar)
    {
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
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { logo, _app } };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right,
            Children =
            {
                Button(Line(Icons.Search), "Buscar una app", toggleLaunchpad),
                PanelButton(_network, "Wifi", () => new WifiPanel()),
                PanelButton(_volume, "Volumen", () => new VolumePanel()),
                _batteryButton,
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
            var screen = Screens.ScreenFromWindow(this) ?? Screens.All[0];
            var corner = button.PointToScreen(new Point(button.Bounds.Width, 0));
            panel.ShowUnder(corner.X, Position.Y + (int)Math.Round(BarHeight * screen.Scaling), screen.Bounds, screen.Scaling);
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
        var screen = Screens.Primary ?? Screens.All[0];
        var (area, scale) = (screen.Bounds, screen.Scaling);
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
        RequestedThemeVariant = Backdrop.VariantFor(new(Position, PixelSize.FromSize(new Size(Width, BarHeight), RenderScaling)));

    public void Refresh(nint foreground)
    {
        var now = DateTime.Now;
        _clock.Text = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(now.ToString("ddd d MMM")) + now.ToString("   HH:mm");
        if (foreground != _shown && OpenWindows.ProcessOf(foreground) != Environment.ProcessId)
        {
            _shown = foreground;
            var path = ProcessService.PathOf(OpenWindows.ProcessOf(foreground));
            var name = path is not null && File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileDescription : null;
            _app.Text = string.IsNullOrWhiteSpace(name) ? "Escritorio" : name;
        }
        if (now - _slowRead < TimeSpan.FromSeconds(5)) return;
        _slowRead = now;
        _battery.Text = Desktop.Battery() is { } battery ? $"{battery.Percent} %{(battery.Charging ? " ⚡" : "")}" : "";
        _batteryButton.IsVisible = _battery.Text.Length > 0;
        _charge.Width = 15.0 * (Desktop.Battery()?.Percent ?? 0) / 100;
        _volume.Data = Geometry.Parse(Icons.ForAction(Volume.Read() switch { null or { Muted: true } or { Percent: 0 } => "silenciar", { Percent: < 50 } => "bajar-volumen", _ => "subir-volumen" }));
        _network.Data = Geometry.Parse(Wifi.HasCable ? Icons.Cable : Icons.Wifi);
        _network.Opacity = NetworkInterface.GetIsNetworkAvailable() ? 1 : 0.35;
    }
}
