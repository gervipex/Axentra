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
    private readonly Avalonia.Controls.Shapes.Path _network;
    private readonly Button _batteryButton;
    private BarPanel? _panel;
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
        this.Bind(BackgroundProperty, this.GetResourceObservable("DockBg"));
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));

        var logo = Button(new Image { Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Axentra/Assets/logo.png"))), Width = 18, Height = 18 }, "Menú de Axentra", null);
        logo.Flyout = Menu(close, showTaskbar);
        _network = Line("M2.5,7.5 C7,3.5 13,3.5 17.5,7.5 M5,10.5 C8,8 12,8 15,10.5 M7.5,13.3 C9,12.2 11,12.2 12.5,13.3 M10,16 V16.3");
        var volume = Line("M3,7.5 H6 L10,4 V16 L6,12.5 H3 Z M13,7.5 C14.5,9 14.5,11 13,12.5 M15.5,5.5 C18,8 18,12 15.5,14.5");
        _batteryButton = PanelButton(_battery, "Batería", () => new BatteryPanel());
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { logo, _app } };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right,
            Children =
            {
                Button(Line(Icons.Search), "Buscar una app", toggleLaunchpad),
                PanelButton(_network, "Wifi", () => new WifiPanel()),
                PanelButton(volume, "Volumen", () => new VolumePanel()),
                _batteryButton,
                PanelButton(_clock, "Calendario", () => new CalendarPanel()),
            },
        };
        Content = new Panel { Margin = new(8, 0), Children = { left, right } };
    }

    private static Avalonia.Controls.Shapes.Path Line(string data)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data), Width = 20, Height = 20, StrokeThickness = 1.5, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        path.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, path.GetResourceObservable("Ink"));
        return path;
    }

    private static Button Button(Control content, string tip, Action? action)
    {
        var button = new Button { Content = content, Background = Brushes.Transparent, Padding = new(9, 3), CornerRadius = new(6), Height = 26, VerticalAlignment = VerticalAlignment.Center };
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
            var same = _panel?.Title == name;
            _panel?.Close();
            if (same) return;
            var panel = _panel = create();
            panel.Closed += (_, _) => { if (_panel == panel) _panel = null; };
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
        Position = new PixelPoint(area.X, area.Y);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _panel?.Close();
        Taskbar.Release(_handle);
        base.OnClosing(e);
    }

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
        _network.Opacity = NetworkInterface.GetIsNetworkAvailable() ? 1 : 0.35;
    }
}
