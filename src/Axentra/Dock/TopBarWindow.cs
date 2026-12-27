using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Axentra.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Lo que enseña la barra en un momento dado.</summary>
public sealed record BarState(bool HasNetwork, bool ShowsCable, (int Percent, bool Muted)? Volume, (int Percent, bool Charging)? Battery,
    bool Bluetooth, InputLanguage? Language, IReadOnlyList<TrayApp> Tray, bool HasNews);

/// <summary>Lee el estado del PC fuera del hilo que dibuja. Lo que cambia poco se mira cada varios segundos.</summary>
public sealed class BarReader
{
    private BarState _last = new(true, false, null, null, false, null, [], false);
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _read, _trayRead, _noticesRead;
    private bool _hasWifi = true;

    public BarState Read(nint foreground)
    {
        var owner = OpenWindows.ProcessOf(foreground);
        if (owner != Environment.ProcessId) _last = _last with { Language = InputLanguages.All().Count > 1 ? InputLanguages.Current(foreground) : null };
        var now = DateTime.UtcNow;
        // Una notificación tiene que salir casi al llegar.
        if (now - _noticesRead > TimeSpan.FromSeconds(1)) { _noticesRead = now; NoticeBoard.Read(); _last = _last with { HasNews = NoticeBoard.HasNew }; }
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
        if (now - _trayRead > TimeSpan.FromSeconds(TrayPanel.IsWatched ? 1.5 : 10))
        {
            _trayRead = now;
            _last = _last with { Tray = TrayApps.Now(Services.Registry, p => _names.TryGetValue(p, out var name) ? name : _names[p] = TrayApps.NameOf(p)) };
        }
        return _last;
    }
}

/// <summary>Barra superior: el tiempo a la izquierda y el estado del PC a la derecha.</summary>
public sealed class TopBarWindow : Window
{
    private readonly bool _atBottom;
    private DockSettings _settings;
    private double BarHeight => _atBottom ? _settings.BarTall : 30;
    private readonly LiquidGlass _glass;
    private readonly LayoutTransformControl _scaled;
    private readonly Button _skyButton, _bellButton;
    private readonly Avalonia.Controls.Shapes.Ellipse _news = new() { Width = 6, Height = 6, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 1, 0, 0) };
    private readonly StackPanel _right;
    private readonly Panel _row, _root;
    private readonly FineText _degrees = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Avalonia.Controls.Shapes.Path _sky;
    private readonly Weather _weather;
    private readonly FineText _battery = new() { VerticalAlignment = VerticalAlignment.Center }, _clock = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly BarGlyph _network = new(BarDrawing.Wifi), _volume = new(BarDrawing.Loud);
    private readonly FineText _language = new() { FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _promoted = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Button _trayButton, _languageButton, _bluetoothButton;
    private IReadOnlyList<TrayApp> _tray = [];
    private IReadOnlyList<string> _inBar = [];
    private readonly Border _charge = new() { Height = 6, CornerRadius = new(1.5), Margin = new(3, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _batteryButton;
    private BarPanel? _panel;
    private (string? Title, DateTime At) _closed;
    private nint _handle;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Button _power;
    private bool _isAway, _isCalled;
    private int _ticks;

    private readonly Core.Monitor _screen;

    /// <param name="settings">Con la barra de cristal va abajo, más alta y con las apps en medio, que las pone el dock.</param>
    public TopBarWindow(Core.Monitor screen, Weather weather, DockSettings settings, Action openSearch, Action close, Action showTaskbar)
    {
        (_screen, _weather, _settings, _atBottom) = (screen, weather, settings, settings.IsBar);
        var atBottom = _atBottom;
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
        var glass = new LiquidGlass { FollowsWallpaper = true, SeesThrough = true, Radius = 0, Rim = 0, Strength = 0.22 };
        glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("BarBg"));
        glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));

        var power = Button(new BarGlyph(BarDrawing.Power), "Equipo", null);
        power.Flyout = Menu(atBottom ? "Quitar esta barra" : "Quitar el estilo Mac", close, showTaskbar);
        _power = power;
        _watch.Tick += (_, _) => Watch();
        _sky = Line(Icons.ForSky(Sky.Partly, true));
        var sky = PanelButton(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { _sky, _degrees } }, "El tiempo", () => new WeatherPanel(weather));
        var charge = new Panel { Width = 24, Height = 12, VerticalAlignment = VerticalAlignment.Center, Children = { BatteryShape(), _charge } };
        _charge.Bind(Border.BackgroundProperty, this.GetResourceObservable("Ink"));
        _batteryButton = PanelButton(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { charge, _battery } }, "Batería", () => new BatteryPanel());
        _trayButton = Button(new BarGlyph(BarDrawing.More), TrayPanel.PanelName, () => TogglePanel(_trayButton!, TrayPanel.PanelName, () => new TrayPanel(() => Hidden, _screen.Scale * (_atBottom ? BarPanel.SizeFor(_settings.BarTall) : 1)), isCentered: true));
        _news.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, this.GetResourceObservable("Accent"));
        _bellButton = Button(new Panel { Children = { new BarGlyph(BarDrawing.Bell), _news } }, NoticesPanel.PanelName, ShowNotices);
        _languageButton = PanelButton(_language, "Idioma del teclado", () => new LanguagePanel(OpenWindows.Foreground));
        _bluetoothButton = PanelButton(new BarGlyph(BarDrawing.Bluetooth), "Bluetooth", () => new BluetoothPanel());
        foreach (var hidden in new[] { _trayButton, _languageButton, _bluetoothButton }) hidden.IsVisible = false;
        var networkButton = PanelButton(_network, "Red", () => new WifiPanel());
        sky.HorizontalAlignment = HorizontalAlignment.Left;
        var search = Button(new BarGlyph(BarDrawing.Search), "Buscar", openSearch);
        search.IsVisible = !atBottom; // ya está junto a las apps
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 1, HorizontalAlignment = HorizontalAlignment.Right,
            Children =
            {
                _trayButton,
                _promoted,
                search,
                _languageButton,
                _bluetoothButton,
                networkButton,
                PanelButton(_volume, "Volumen", () => new VolumePanel()),
                _batteryButton,
                PanelButton(new BarGlyph(BarDrawing.Controls), "Centro de control", () => new ControlPanel(() => networkButton.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)))),
                power,
                PanelButton(_clock, "Calendario", () => new CalendarPanel(_settings.Hours24)),
                _bellButton,
            },
        };
        // Windows no deja que la ventana sea más baja de unos 39 píxeles: lo que sobra se recorta al abrirla.
        (_glass, _skyButton, _right) = (glass, sky, right);
        _row = new Panel { Margin = new(8, 0), Children = { sky, right } };
        _scaled = new LayoutTransformControl { Child = _row };
        Content = _root = new Panel { VerticalAlignment = VerticalAlignment.Top, Children = { glass, _scaled } };
        Arrange();
        // Los botones son más bajos que la barra: el clic en su borde, o en el de la pantalla, también es para ellos.
        PointerPressed += (_, e) => _missed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? ButtonAt(e.GetPosition(this)) : null;
        PointerReleased += (_, e) =>
        {
            if (_missed is { } button && ButtonAt(e.GetPosition(this)) == button) Push(button);
            _missed = null;
        };
        power.Flyout.Opened += (_, _) => MenuGuard.Watch(power.Flyout.Hide);
    }

    private Button? _missed;

    private Button? ButtonAt(Point position)
    {
        const double most = 12; // con la barra pegada al borde de la pantalla
        double Distance(Button button)
        {
            if (button.TranslatePoint(default, this) is not { } start || button.TranslatePoint(new(button.Bounds.Width, 0), this) is not { } end) return double.MaxValue;
            return Math.Max(0, Math.Max(start.X - position.X, position.X - end.X));
        }
        return _right.Children.OfType<Button>().Concat(_promoted.Children.OfType<Button>()).Append(_skyButton).Distinct().Where(b => b.IsVisible && Distance(b) <= most).MinBy(Distance);
    }

    private static void Push(Button button)
    {
        if (button.Flyout is { } flyout) flyout.ShowAt(button);
        else button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    }

    /// <summary>Lo que queda libre para los iconos entre el tiempo y los botones de la derecha.</summary>
    public (double Left, double Right) Room
    {
        get
        {
            const double air = 10;
            var left = _settings.BarAtLeft ? 0 : _skyButton.TranslatePoint(new(_skyButton.Bounds.Width, 0), this)?.X + air ?? 0;
            return (left, _right.Bounds.Width > 0 && _right.TranslatePoint(default, this) is { } start ? start.X - air : double.PositiveInfinity);
        }
    }

    // En la barra de cristal todo crece y mengua con ella.
    private void Arrange()
    {
        _root.Height = BarHeight;
        if (!_atBottom) return;
        _glass.Strength = _settings.BarStrength;
        var scale = BarHeight / DockSettings.NormalBar;
        _scaled.LayoutTransform = scale == 1 ? null : new ScaleTransform(scale, scale);
        CrispText.SetScale(_row, scale * _screen.Scale);
        // Con las apps a la izquierda, el tiempo pasa con lo demás.
        _row.Children.Remove(_skyButton);
        _right.Children.Remove(_skyButton);
        if (_settings.BarAtLeft) _right.Children.Insert(0, _skyButton); else _row.Children.Insert(0, _skyButton);
    }

    /// <summary>Cambia el tamaño, la transparencia y el sitio de las apps sin cerrarla.</summary>
    public void Apply(DockSettings settings)
    {
        var resized = settings.BarTall != _settings.BarTall;
        _settings = settings;
        ShowTime();
        if (!_atBottom) return;
        Arrange();
        if (!resized || _handle == 0) return;
        Height = BarHeight;
        Position = new PixelPoint(_screen.Area.Left, _screen.Area.Bottom - Tall);
        ShowArea(true);
        ReserveSpace();
        FitColors();
    }

    private static Avalonia.Controls.Shapes.Path Line(string data)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data), Width = 18, Height = 18, Stretch = Stretch.Uniform, StrokeThickness = 1.3, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        path.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, path.GetResourceObservable("Ink"));
        return path;
    }

    private static Avalonia.Controls.Shapes.Path BatteryShape()
    {
        var shape = Line("M2.5,0.5 H18.5 A2,2 0 0 1 20.5,2.5 V9.5 A2,2 0 0 1 18.5,11.5 H2.5 A2,2 0 0 1 0.5,9.5 V2.5 A2,2 0 0 1 2.5,0.5 Z M22.8,4.5 V7.5");
        (shape.Width, shape.Height, shape.StrokeThickness, shape.Stretch) = (24, 12, 1.1, Stretch.None);
        return shape;
    }

    private static Button Button(Control content, string tip, Action? action)
    {
        var button = new Button { Content = content, Classes = { "flat" }, Padding = new(8, 2), CornerRadius = new(7), Height = 24, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    /// <summary>Un botón que abre su panel debajo; al volver a pulsarlo lo cierra.</summary>
    private Button PanelButton(Control content, string name, Func<BarPanel> create)
    {
        var button = Button(content, name, null);
        button.Click += (_, _) => TogglePanel(button, name, create);
        return button;
    }

    private int PanelEdge => _atBottom ? Position.Y : Position.Y + Tall;

    private void TogglePanel(Button button, string name, Func<BarPanel> create, bool isCentered = false)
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
        var corner = button.PointToScreen(new Point(isCentered ? button.Bounds.Width / 2 : button.Bounds.Width, 0));
        panel.ShowUnder(corner.X, PanelEdge, Bounds(_screen), _screen.Scale, _atBottom ? _settings.BarTall : null, isCentered);
    }

    /// <summary>Enseña una notificación recién llegada, salvo que su panel ya esté abierto.</summary>
    public void ShowToast(Notice notice)
    {
        if (_panel is not NoticesPanel) NoticeToast.Show(notice, _screen, _atBottom ? _settings.BarTall : null, PanelEdge);
    }

    private IReadOnlyList<TrayApp> Hidden => _tray.Where(a => !a.IsPromoted).ToList();

    // Si este Windows no deja leer las notificaciones, sale su propio centro.
    private void ShowNotices()
    {
        NoticeToast.CloseAll();
        if (NoticeBoard.Now is not null) { TogglePanel(_bellButton, NoticesPanel.PanelName, () => new NoticesPanel(_screen.Scale * (_atBottom ? BarPanel.SizeFor(_settings.BarTall) : 1))); return; }
        const byte windows = 0x5B;
        _panel?.Close();
        var key = (byte)(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? 'N' : 'A');
        Task.Run(() => KeySender.Press(windows, key));
    }

    private static MenuFlyout Menu(string remove, Action close, Action showTaskbar)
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
        void Remove(bool keepsLauncher)
        {
            DockControl.Save(macStyle: false, launcher: keepsLauncher);
            DockControl.SetLogin();
            close();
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
                new MenuItem { Header = remove, Items = { Item("Y desactivar el lanzador", () => Remove(false)), Item("Y dejar el lanzador", () => Remove(true)) } },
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
        ReserveSpace();
        ShowArea(true);
        Position = new PixelPoint(area.X, _atBottom ? area.Bottom - Tall : area.Y);
        Backdrop.Changed += FitColors;
        _weather.Changed += ShowWeather;
        ShowWeather();
        FitColors();
    }

    private int Tall => (int)Math.Round(BarHeight * _screen.Scale);
    private void ReserveSpace() => Taskbar.Reserve(_handle, _atBottom ? Taskbar.Bottom : Taskbar.Top, Taken);
    private ScreenRect Taken => _atBottom ? _screen.Area with { Top = _screen.Area.Bottom - Tall } : _screen.Area with { Bottom = _screen.Area.Top + Tall };

    /// <summary>Windows pone su barra encima al cerrar un juego, y aunque no se vea se queda con los clics.</summary>
    public bool IsCovered => _handle != 0 && IsVisible && !_isAway && OpenWindows.IsUnderTaskbar(Taken);
    public void Raise() => OpenWindows.Raise(_handle);
    public void ReserveAgain() { if (!_isAway) ReserveSpace(); }
    // Escondida no ocupa nada: los clics llegan a la ventana maximizada.
    private void ShowArea(bool all) => OpenWindows.Clip(_handle, all ? new() { Right = _screen.Area.Width, Bottom = Tall } : new ScreenRect());

    /// <summary>Hay una ventana maximizada: la barra le deja su sitio y sale al parar el ratón en el borde de arriba.</summary>
    public bool IsAway
    {
        get => _isAway;
        set
        {
            if (value == _isAway || _handle == 0 || _atBottom) return;
            _isAway = _watch.IsEnabled = value;
            (_isCalled, _ticks) = (false, 0);
            if (value) Taskbar.Release(_handle);
            else ReserveSpace();
            Slide();
        }
    }

    private async void Slide()
    {
        var isOut = _isAway && !_isCalled;
        if (!isOut) ShowArea(true);
        Glide.Move(_root, isOut ? -BarHeight - 1 : 0, isOut);
        if (!isOut) { OpenWindows.Raise(_handle); return; }
        await Task.Delay(Glide.TimeFor(true) + TimeSpan.FromMilliseconds(40));
        if (_isAway && !_isCalled && IsVisible) ShowArea(false);
    }

    // Se mira dónde está el ratón en vez de dejar una tira arriba, que se quedaría con los clics de las pestañas del navegador.
    private void Watch()
    {
        const int toCall = 3, toLeave = 4; // veces seguidas
        const double windowButtons = 240;
        var (x, y, isPressed) = Core.Monitor.Pointer;
        var area = _screen.Area;
        var isInside = x >= area.Left && x < area.Right && y >= area.Top;
        // En la esquina están los botones de minimizar y cerrar: ahí no sale, para no taparlos.
        var isWanted = _isCalled ? isInside && y < area.Top + Tall + 6 || _panel is not null || _power.Flyout!.IsOpen
            : isInside && y <= area.Top && x < area.Right - windowButtons * _screen.Scale && !isPressed;
        _ticks = isWanted != _isCalled ? _ticks + 1 : 0;
        if (_ticks < (_isCalled ? toLeave : toCall)) return;
        (_isCalled, _ticks) = (isWanted, 0);
        Slide();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        Backdrop.Changed -= FitColors;
        _weather.Changed -= ShowWeather;
        _watch.Stop();
        _panel?.Close();
        Taskbar.Release(_handle);
        base.OnClosing(e);
    }

    private void FitColors() =>
        RequestedThemeVariant = Backdrop.VariantFor(new(Position, PixelSize.FromSize(new Size(Width, BarHeight), _screen.Scale)), Bounds(_screen));

    private static new PixelRect Bounds(Core.Monitor screen) => new(screen.Area.Left, screen.Area.Top, screen.Area.Width, screen.Area.Height);

    private void ShowWeather()
    {
        _degrees.Text = _weather.Now is { } now ? $"{now.Degrees}°" : _weather.City is null ? "Elige tu ciudad" : "";
        if (_weather.Now is { } shown) Show(_sky, Icons.ForSky(shown.Sky, shown.IsDay));
    }

    private void ShowTime()
    {
        var now = DateTime.Now;
        _clock.Text = $"{CultureInfo.CurrentCulture.TextInfo.ToTitleCase(now.ToString("ddd d MMM"))}   {Format.Time(now, _settings.Hours24)}";
    }

    public void Refresh(BarState state)
    {
        ShowTime();
        _battery.Text = state.Battery is { } battery ? $"{battery.Percent} %{(battery.Charging ? " ⚡" : "")}" : "";
        _batteryButton.IsVisible = _battery.Text.Length > 0;
        _charge.Width = 15.0 * (state.Battery?.Percent ?? 0) / 100;
        _volume.Drawing = state.Volume switch { null or { Muted: true } or { Percent: 0 } => BarDrawing.Silent, { Percent: < 50 } => BarDrawing.Low, _ => BarDrawing.Loud };
        _network.Drawing = state.ShowsCable ? BarDrawing.Cable : BarDrawing.Wifi;
        _network.Opacity = state.HasNetwork ? 1 : 0.35;
        _bluetoothButton.IsVisible = state.Bluetooth;
        _language.Text = state.Language?.Short;
        _languageButton.IsVisible = state.Language is not null;
        _news.IsVisible = state.HasNews && _panel is not NoticesPanel;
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
        _tray = apps;
        _trayButton.IsVisible = apps.Any(a => !a.IsPromoted);
        const int most = 6;
        var shown = apps.Where(a => a.IsPromoted).Take(most).ToList();
        if (shown.Select(a => a.Path).SequenceEqual(_inBar)) return;
        _inBar = shown.Select(a => a.Path).ToList();
        _promoted.Children.Clear();
        foreach (var app in shown)
        {
            var picture = TrayPanel.Picture(app, 16, _screen.Scale * (_atBottom ? BarHeight / DockSettings.NormalBar : 1));
            if (picture.Source is Avalonia.Media.Imaging.Bitmap color) picture.Source = BarGlyph.WithoutColor(color);
            var button = Button(picture, app.Name, () => TrayPanel.Open(app));
            button.Padding = new(6, 2);
            _promoted.Children.Add(button);
        }
    }
}
