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
using Avalonia.Styling;
using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Lo que enseña la barra en un momento dado.</summary>
public sealed record BarState(bool HasNetwork, bool ShowsCable, (int Percent, bool Muted)? Volume, (int Percent, bool Charging)? Battery,
    bool Bluetooth, InputLanguage? Language, IReadOnlyList<TrayApp> Tray, bool HasNews, IReadOnlyDictionary<string, int> Counts, bool HasBrightness, IReadOnlyList<CaptureUse> Uses);

/// <summary>Lee el estado del PC fuera del hilo que dibuja. Lo que cambia poco se mira cada varios segundos.</summary>
public sealed class BarReader
{
    private BarState _last = new(true, false, null, null, false, null, [], false, new Dictionary<string, int>(), false, []);
    private readonly InUse _uses = new(Services.Registry, IsRunning);
    private bool? _hasBrightness;

    private static bool IsRunning(string path)
    {
        var found = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        foreach (var process in found) process.Dispose();
        return found.Length > 0;
    }
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _read, _trayRead, _noticesRead;
    private bool _hasWifi = true;

    public BarState Read(nint foreground, DockSettings settings)
    {
        var owner = OpenWindows.ProcessOf(foreground);
        if (owner != Environment.ProcessId) _last = _last with { Language = InputLanguages.All().Count > 1 ? InputLanguages.Current(foreground) : null };
        var now = DateTime.UtcNow;
        // Una notificación tiene que salir casi al llegar.
        if (now - _noticesRead > TimeSpan.FromSeconds(1)) { _noticesRead = now; NoticeBoard.Read(); _last = _last with { HasNews = !settings.Silent && NoticeBoard.HasNew }; }
        if (_noticesRead == now) _last = _last with { Counts = settings is { IsBar: true, BarCounts: true, Silent: false } ? NoticeBoard.Counts() : new Dictionary<string, int>() };
        if (settings is { IsBar: true, BarMusic: true }) MusicFeed.Read(TimeSpan.FromSeconds(MusicFeed.ForBar is null ? 3 : 0.9));
        if (now - _read > TimeSpan.FromSeconds(3))
        {
            _read = now;
            using (var wifi = Wifi.Open()) _hasWifi = wifi is not null;
            _last = _last with
            {
                HasNetwork = NetworkInterface.GetIsNetworkAvailable(), ShowsCable = !_hasWifi || Wifi.HasCable, Battery = Desktop.Battery(), Bluetooth = Core.Bluetooth.IsOn,
                Volume = Core.Volume.Read() is { } volume ? (volume.Percent, volume.Muted) : null, HasBrightness = _hasBrightness ??= Brightness.Read() is not null, Uses = _uses.Now(),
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

/// <summary>Barra superior, como la del Mac: a la izquierda el programa que se usa y sus menús, y a la derecha el estado del PC.</summary>
public sealed class TopBarWindow : Window
{
    private readonly bool _atBottom;
    private DockSettings _settings;
    private double BarHeight => _atBottom ? _settings.BarTall : _settings.TopTall;
    private double Growth => BarHeight / (_atBottom ? DockSettings.NormalBar : DockSettings.NormalTop);
    private readonly LiquidGlass _glass;
    private readonly LayoutTransformControl _scaled;
    private readonly Button _skyButton, _bellButton;
    private readonly Avalonia.Controls.Shapes.Ellipse _news = new() { Width = 6, Height = 6, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 1, 0, 0) };
    private readonly StackPanel _right;
    private readonly Panel _row, _root, _body;
    // Lo de la izquierda de la barra de cristal: el tiempo y lo que suena.
    private readonly StackPanel _lead = new() { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly BarMusic _music = new();
    private readonly Button _corner;
    private readonly FineText _degrees = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Avalonia.Controls.Shapes.Path _sky;
    private readonly Weather _weather;
    private readonly FineText _battery = new() { VerticalAlignment = VerticalAlignment.Center }, _clock = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly BarGlyph _network = new(BarDrawing.Wifi), _volume = new(BarDrawing.Loud);
    private readonly FineText _language = new() { FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _promoted = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Button _trayButton, _languageButton, _bluetoothButton, _usesButton, _lightButton;
    private readonly BarGlyph _uses = new(BarDrawing.Microphone, InUsePanel.Ink);
    private readonly LayoutTransformControl _chargeSize;
    private IReadOnlyList<TrayApp> _tray = [];
    private IReadOnlyList<string> _inBar = [];
    private readonly Border _charge = new() { Height = 6, CornerRadius = new(1.5), Margin = new(3, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _batteryButton;
    private BarPanel? _panel;
    private (string? Title, DateTime At) _closed;
    private nint _handle;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Button _power, _nameButton, _moreTitles;
    private readonly FineText _name = new() { FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _left = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left }, _titles = new() { Orientation = Orientation.Horizontal };
    private bool _isAway, _isCalled;
    private int _ticks, _fitting;

    private readonly Core.Monitor _screen;

    /// <param name="settings">Con la barra de cristal va abajo, más alta y con las apps en medio, que las pone el dock.</param>
    public TopBarWindow(Core.Monitor screen, Weather weather, DockSettings settings, Action openApps, Action openSearch, Action close, Action showTaskbar)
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
        // El nombre sale fuera de la barra: abajo no cabe debajo del ratón, y tapaba el icono y se quedaba con el clic.
        Styles.Add(new Style(x => x.OfType<Button>()) { Setters = { new Setter(ToolTip.PlacementProperty, atBottom ? PlacementMode.Top : PlacementMode.Bottom), new Setter(ToolTip.VerticalOffsetProperty, atBottom ? -8.0 : 8.0) } });
        Background = Brushes.Transparent;
        // Tapa del todo lo que hay debajo: las ventanas maximizadas meten ahí unos píxeles y se verían.
        var glass = new LiquidGlass { FollowsWallpaper = true, SeesThrough = true, Reflects = true, Radius = 0, Rim = atBottom ? 1 : 0, IsStrip = atBottom, Strength = 0.22, Surface = Surface.Bar };
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));

        var power = Button(new BarGlyph(atBottom ? BarDrawing.Power : BarDrawing.Axentra), "Equipo", null);
        _nameButton = Button(_name, "Programa", () => ShowMenu(_nameButton!, _front?.Name ?? "", () => _front is { IsClosed: false } app ? AppMenus.Own(app) : null));
        _nameButton.IsVisible = false;
        _moreTitles = Button(new FineText { Text = "»", VerticalAlignment = VerticalAlignment.Center }, "Más menús", () => ShowMenu(_moreTitles!, "Más menús", () => _front?.Menus.Skip(_fitting).ToList()));
        _moreTitles.PointerEntered += (_, _) => PassTo(_moreTitles);
        _nameButton.PointerEntered += (_, _) => PassTo(_nameButton);
        power.Click += (_, _) => ShowMenu(power, "Equipo", () => AppMenus.Principal(atBottom, a => Dispatcher.UIThread.Post(a), openApps, showTaskbar, close));
        if (!atBottom) power.PointerEntered += (_, _) => PassTo(power);
        _power = power;
        _watch.Tick += (_, _) => Watch();
        _sky = Line(Icons.ForSky(Sky.Partly, true));
        var sky = PanelButton(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { _sky, _degrees } }, "El tiempo", () => new WeatherPanel(weather));
        _chargeSize = new() { VerticalAlignment = VerticalAlignment.Center, Child = new Panel { Width = 24, Height = 12, VerticalAlignment = VerticalAlignment.Center, Children = { BatteryShape(), _charge } } };
        _charge.Bind(Border.BackgroundProperty, this.GetResourceObservable("Ink"));
        _batteryButton = PanelButton(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { _chargeSize, _battery } }, "Batería", () => new BatteryPanel());
        _trayButton = Button(new BarGlyph(BarDrawing.More), TrayPanel.PanelName, () => TogglePanel(_trayButton!, TrayPanel.PanelName, () => new TrayPanel(() => Hidden, _screen.Scale * (_atBottom ? BarPanel.SizeFor(_settings.BarTall) : 1),
            DockSettings.Load(Services.DockFile).TraySide), isCentered: true));
        _news.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, this.GetResourceObservable("Accent"));
        _bellButton = Button(new Panel { Children = { new BarGlyph(BarDrawing.Bell), _news } }, NoticesPanel.PanelName, ShowNotices);
        _languageButton = PanelButton(_language, "Idioma del teclado", () => new LanguagePanel(OpenWindows.Foreground));
        _bluetoothButton = PanelButton(new BarGlyph(BarDrawing.Bluetooth), "Bluetooth", () => new BluetoothPanel());
        _copiedButton = PanelButton(new BarGlyph(BarDrawing.Copied), CopiedPanel.PanelName, () => new CopiedPanel());
        _usesButton = PanelButton(_uses, "Micrófono y cámara", () => new InUsePanel(() => _inUse));
        _lightButton = PanelButton(new BarGlyph(BarDrawing.Sun), "Brillo", () => new LightPanel());
        foreach (var hidden in new[] { _usesButton, _lightButton, _copiedButton, _trayButton, _languageButton, _bluetoothButton }) hidden.IsVisible = false;
        var networkButton = PanelButton(_network, "Red", () => new WifiPanel());
        sky.HorizontalAlignment = HorizontalAlignment.Left;
        var search = Button(new BarGlyph(BarDrawing.Search), "Buscar", openSearch);
        Button controls = null!;
        controls = PanelButton(new BarGlyph(BarDrawing.Controls), "Centro de control", () => new ControlPanel(_screen.Device, Tallest, name =>
        {
            // Cuelga de su icono, si está a la vista.
            var from = _indicators[name] is { IsVisible: true } own ? own : controls;
            TogglePanel(from, name, () => name switch { "Red" => new WifiPanel(), "Bluetooth" => new BluetoothPanel(), _ => new VolumePanel(() => _music.IsEffectivelyVisible, showsApps: true) });
        }, () => _music.IsEffectivelyVisible));
        _music.Opener.Click += (_, _) => TogglePanel(_music.Opener, SongPanel.PanelName, () => new SongPanel());
        var volume = PanelButton(_volume, "Volumen", () => new VolumePanel(() => _music.IsEffectivelyVisible));
        var calendar = PanelButton(_clock, "Calendario", () => new CalendarPanel(_settings.Hours24));
        _indicators = new()
        {
            ["Micrófono y cámara"] = _usesButton, ["Brillo"] = _lightButton, ["El tiempo"] = sky, ["Programas activos"] = _trayButton, ["Copiado"] = _copiedButton, ["Buscar"] = search, ["Idioma del teclado"] = _languageButton, ["Bluetooth"] = _bluetoothButton, ["Red"] = networkButton,
            ["Volumen"] = volume, ["Batería"] = _batteryButton, ["Centro de control"] = controls, ["Fecha y hora"] = calendar, ["Notificaciones"] = _bellButton,
        };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 1, HorizontalAlignment = HorizontalAlignment.Right,
        };
        // Windows no deja que la ventana sea más baja de unos 39 píxeles: lo que sobra se recorta al abrirla.
        (_glass, _skyButton, _right) = (glass, sky, right);
        _row = new Panel { Margin = new(8, 0), Children = { right } };
        if (atBottom) _row.Children.Add(_lead);
        else
        {
            _left.Children.AddRange([power, _nameButton, _titles]);
            _row.Children.Add(_left);
        }
        _scaled = new LayoutTransformControl { Child = new Border { Child = _row } };
        var edge = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Left };
        edge.Bind(Border.BackgroundProperty, this.GetResourceObservable("Off"));
        // La hora y la temperatura de la barra, con la letra y la negrilla de la muestra.
        _corner = Button(edge, "Ver el escritorio", Taskbar.ToggleDesktop);
        (_corner.Width, _corner.MinWidth, _corner.Height, _corner.Padding, _corner.IsVisible) = (CornerWidth, 0, double.NaN, new(0), false);
        (_corner.HorizontalAlignment, _corner.VerticalAlignment, _corner.HorizontalContentAlignment, _corner.VerticalContentAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Stretch, HorizontalAlignment.Left, VerticalAlignment.Stretch);
        _body = new Panel { Children = { glass, _scaled, _corner } };
        Content = _root = new Panel { VerticalAlignment = VerticalAlignment.Top, Children = { _body } };
        if (atBottom)
        {
            PointerWheelChanged += (_, e) => TurnVolume(e.Delta.Y);
            PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed) ToggleSound(); };
        }
        Arrange();
        // Los botones son más bajos que la barra: el clic en su borde, o en el de la pantalla, también es para ellos.
        PointerPressed += (_, e) => {
            _missed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? ButtonAt(e.GetPosition(this)) : null;
            if (_missed is null && _panel is TitleMenu open) open.Close();
        };
        PointerReleased += (_, e) =>
        {
            if (_missed is { } button && ButtonAt(e.GetPosition(this)) == button) Push(button);
            _missed = null;
        };
    }

    private readonly Button _copiedButton;
    private Button? _missed;
    private readonly Dictionary<string, Button> _indicators;

    // Lo que se ha quitado en Apariencia no sale aunque tenga algo que decir.
    private void Reveal(string name, bool isWanted) => _indicators[name].IsVisible = isWanted && !_settings.HiddenIndicators.Contains(name);

    private Button? ButtonAt(Point position)
    {
        const double most = 12; // con la barra pegada al borde de la pantalla
        double Distance(Button button)
        {
            if (button.TranslatePoint(default, this) is not { } start || button.TranslatePoint(new(button.Bounds.Width, 0), this) is not { } end) return double.MaxValue;
            return Math.Max(0, Math.Max(start.X - position.X, position.X - end.X));
        }
        return _right.Children.OfType<Button>().Concat(_promoted.Children.OfType<Button>()).Concat(_left.Children.OfType<Button>()).Concat(_titles.Children.OfType<Button>()).Concat(_music.Buttons).Append(_skyButton).Append(_corner).Distinct().Where(b => b.IsEffectivelyVisible && Distance(b) <= most).MinBy(Distance);
    }

    private static void Push(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    }

    /// <summary>Lo que queda libre para los iconos entre el tiempo y los botones de la derecha.</summary>
    public (double Left, double Right) Room
    {
        get
        {
            const double air = BarRow.Apart;
            var left = _settings.BarAtLeft ? 0 : _lead.TranslatePoint(new(_lead.Bounds.Width, 0), this)?.X + air ?? 0;
            return (left, _right.Bounds.Width > 0 && _right.TranslatePoint(default, this) is { } start ? start.X - air : double.PositiveInfinity);
        }
    }

    // En la barra de cristal todo crece y mengua con ella.
    private void Arrange()
    {
        _root.Height = BarHeight;
        foreach (var name in new[] { "El tiempo", "Red", "Volumen", "Centro de control", "Fecha y hora", "Notificaciones" }) Reveal(name, true);
        Reveal("Buscar", !_atBottom); // en la pequeña ya está junto a las apps
        _promoted.IsVisible = !_settings.HiddenIndicators.Contains("Programas activos");
        Order();
        ShowLogo();
        var scale = Growth;
        _scaled.LayoutTransform = scale == 1 ? null : new ScaleTransform(scale, scale);
        CrispText.SetScale(_row, scale * _screen.Scale);
        if (!_atBottom)
        {
            Color();
            (_glass.HasOwnBlur, _glass.Frosts) = (_settings.DockBlur != DockSettings.NormalBlur, _settings.DockBlur > DockSettings.NormalBlur);
            _glass.InvalidateVisual();
            foreach (var button in _left.Children.Concat(_right.Children).Concat(_titles.Children).OfType<Button>()) button.Padding = new(Air, 2);
            _right.Spacing = Air < 8 ? 0 : 1;
            return;
        }
        foreach (var bond in _bonds) bond.Dispose();
        _bonds = [];
        (_glass.Tint, _glass.Plain) = (Avalonia.Media.Color.FromUInt32(GlassKind.BarTint), new SolidColorBrush(GlassKind.BarTint));
        (_glass.Strength, _glass.Look) = (_settings.BarStrength, GlassLook.Vivid);
        // Con las apps a la izquierda, el tiempo pasa con lo demás.
        _corner.IsVisible = _settings.BarCorner;
        _row.Margin = new(8, 0, _settings.BarCorner ? 4 + CornerWidth / scale : 8, 0);
        _music.Fit(_screen.Area.Width / _screen.Scale / scale);
        if (!_settings.BarMusic) _music.Show(null);
    }

    private string? _lined;

    // Los iconos de la derecha, en el orden y con el tamaño elegidos. En la barra de cristal el tiempo y la música van al otro lado, salvo que ahí estén las apps.
    private void Order()
    {
        var wanted = $"{string.Join('|', _settings.OrderedIndicators)}|{_atBottom && _settings.BarAtLeft}";
        if (wanted != _lined)
        {
            _lined = wanted;
            _lead.Children.Clear();
            _right.Children.Clear();
            var leads = _atBottom && !_settings.BarAtLeft;
            if (leads) _lead.Children.AddRange([_skyButton, _music]);
            else if (_atBottom) _right.Children.Add(_music);
            foreach (var name in _settings.OrderedIndicators)
            {
                if (leads && name == "El tiempo") continue;
                _right.Children.Add(_indicators[name]);
                if (name == "Programas activos") _right.Children.Add(_promoted);
                if (_atBottom && name == "Centro de control") _right.Children.Add(_power);
            }
        }
        var size = _settings.SignScale;
        foreach (var glyph in _indicators.Values.Select(b => b.Content).SelectMany(c => c is Panel panel ? panel.Children.OfType<BarGlyph>() : c is BarGlyph one ? [one] : [])) (glyph.Width, glyph.Height) = (16 * size, 16 * size);
        (_sky.Width, _sky.Height) = (18 * size, 18 * size);
        _chargeSize.LayoutTransform = size == 1 ? null : new ScaleTransform(size, size);
    }

    /// <summary>Cambia el tamaño, la transparencia y el sitio de las apps sin cerrarla.</summary>
    public void Apply(DockSettings settings)
    {
        var resized = (_atBottom ? settings.BarTall : settings.TopTall) != BarHeight;
        _settings = settings;
        Arrange();
        ShowTime();
        FitTitles();
        ShowTray(_tray);
        if (_handle == 0) return;
        FitColors();
        if (!resized) return;
        Height = BarHeight;
        if (_atBottom) Position = new PixelPoint(_screen.Area.Left, _screen.Area.Bottom - Tall);
        if (!_isFree) ReserveSpace();
        if (_isAway) Slide();
        else ShowArea(true);
    }

    private const double CornerWidth = 12;
    private double _turned;
    private bool _isTurning;

    /// <summary>Una muesca de la rueda, o parte de ella con un panel táctil.</summary>
    public async void TurnVolume(double notches)
    {
        if (!_atBottom || !_settings.BarWheel) return;
        const int step = 4;
        _turned += notches;
        if (_isTurning) return;
        _isTurning = true;
        try
        {
            while ((int)(_turned * step) is not 0 and var by)
            {
                _turned -= (double)by / step;
                ShowLevel(await Task.Run(() => Core.Volume.Turn(by)));
            }
        }
        finally { _isTurning = false; }
    }

    public async void ToggleSound()
    {
        if (_atBottom && _settings.BarWheel) ShowLevel(await Task.Run(Core.Volume.ToggleMute));
    }

    private void ShowLevel((int Percent, bool Muted)? now)
    {
        if (now is not { } level || !IsVisible) return;
        _volume.Drawing = DrawingFor(level);
        VolumeLevel.Show(level, _screen, _settings.BarTall, PanelEdge, _volume.IsEffectivelyVisible ? _volume.PointToScreen(new(_volume.Bounds.Width / 2, 0)).X : null);
    }

    private static BarDrawing DrawingFor((int Percent, bool Muted)? volume) => volume switch { null or { Muted: true } or { Percent: 0 } => BarDrawing.Silent, { Percent: < 50 } => BarDrawing.Low, _ => BarDrawing.Loud };

    private double Air => _settings.TopSpace switch { DockSettings.Tight => 5, DockSettings.Wide => 13, _ => 8 };
    private bool HasOwnColor => !_atBottom && _settings.TopColor != DockSettings.FromWallpaper;

    // Con un color elegido hace falta algo más de tinte: si no, las letras no se leerían sobre un fondo del color contrario.
    private void Color()
    {
        const double least = 0.55;
        var strength = 1 - Math.Clamp(_settings.TopClear, 0, 100) / 100.0;
        _glass.Strength = HasOwnColor ? least + (1 - least) * strength : strength;
        if (_settings.TopColor == DockSettings.Accent && Avalonia.Application.Current!.TryGetResource("Accent", ThemeVariant.Light, out var found) && found is ISolidColorBrush accent)
        {
            // Si no se suelta, el tema volvería a poner el suyo al cambiar entre claro y oscuro.
            foreach (var bond in _bonds) bond.Dispose();
            _bonds = [];
            _glass.Tint = accent.Color;
            _glass.Plain = accent;
            return;
        }
        FollowTheme();
    }

    private IDisposable[] _bonds = [];

    private void FollowTheme()
    {
        if (_bonds.Length == 0) _bonds = [_glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("BarBg")), _glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"))];
    }

    private (string, long?, Avalonia.Media.Imaging.Bitmap?)? _logo;

    /// <summary>El icono del programa que se usa, el de Axentra o una imagen propia. En el escritorio, el de Axentra.</summary>
    private void ShowLogo()
    {
        var kind = _atBottom && _settings.ShownLogo == DockSettings.AppLogo ? DockSettings.OwnLogo : _settings.ShownLogo; // en la de abajo las apps ya están al lado
        var wanted = (kind, kind == DockSettings.PictureLogo ? _settings.LogoStamp : null, kind == DockSettings.AppLogo ? _front?.Icon : null);
        if (wanted == _logo) return;
        _logo = wanted;
        var source = wanted.Item3;
        if (kind == DockSettings.PictureLogo)
            try
            {
                using var file = File.OpenRead(Services.LogoFile);
                source = Avalonia.Media.Imaging.Bitmap.DecodeToHeight(file, 96);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException) { Services.Log.Write($"Error al leer el logotipo de la barra: {e.Message}"); }
        if (source is null) { _power.Content = new BarGlyph(_atBottom ? BarDrawing.Power : BarDrawing.Axentra); return; }
        const double size = 20;
        var picture = new Image { Source = source, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapInterpolationMode(picture, Avalonia.Media.Imaging.BitmapInterpolationMode.MediumQuality);
        _power.Content = picture;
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
        button.PointerEntered += async (_, _) =>
        {
            const int calm = 140; // al cruzar la barra no se abre uno detrás de otro
            if (!_settings.PanelsFollow || _panel is null or TitleMenu || _panel.Title == name) return;
            await Task.Delay(calm);
            if (button.IsPointerOver && _panel is not null and not TitleMenu && _panel.Title != name) TogglePanel(button, name, create);
        };
        return button;
    }

    private FrontApp? _front;

    /// <summary>El programa que se está usando: su nombre y sus menús.</summary>
    public void ShowApp(FrontApp? app)
    {
        if (_atBottom || app is null) return;
        if (app.Window != _front?.Window && _panel is TitleMenu old) old.Close();
        var same = app.Name == _front?.Name && _front.Menus.Select(m => m.Text).SequenceEqual(app.Menus.Select(m => m.Text));
        _front = app;
        ShowLogo();
        if (!same)
        {
            const int longest = 28;
            _name.Text = app.Name.Length > longest ? app.Name[..(longest - 1)].TrimEnd() + "…" : app.Name;
            ToolTip.SetTip(_nameButton, null);
            Avalonia.Automation.AutomationProperties.SetName(_nameButton, app.Name);
            _nameButton.IsVisible = true;
            _titles.Children.Clear();
            foreach (var (title, at) in app.Menus.Select((m, i) => (m.Text, i)))
            {
                Button button = null!;
                button = Button(new FineText { Text = title, VerticalAlignment = VerticalAlignment.Center }, title, () => ShowMenu(button, title, () => _front is { } now && now.Menus.ElementAtOrDefault(at)?.More is { } more ? more() : null));
                ToolTip.SetTip(button, null);
                button.PointerEntered += (_, _) => PassTo(button);
                button.Padding = new(Air, 2);
                _titles.Children.Add(button);
            }
            _moreTitles.Padding = new(Air, 2);
            _titles.Children.Add(_moreTitles);
        }
        FitTitles();
    }

    // Los que no caben antes de lo de la derecha pasan al último botón, en vez de montarse encima.
    private void FitTitles()
    {
        const double air = 16;
        if (_row.Bounds.Width <= 0) return;
        double Wide(Control control) { control.IsVisible = true; control.Measure(Size.Infinity); return control.DesiredSize.Width; }
        var free = _row.Bounds.Width - _right.Bounds.Width - air - _power.Bounds.Width - Wide(_nameButton);
        var titles = _titles.Children.Where(c => c != _moreTitles).ToList();
        var widths = titles.Select(Wide).ToList();
        var fitting = titles.Count;
        if (widths.Sum() > free)
        {
            free -= Wide(_moreTitles);
            for (fitting = 0; fitting < titles.Count && (free -= widths[fitting]) >= 0;) fitting++;
        }
        for (var i = 0; i < titles.Count; i++) titles[i].IsVisible = i < fitting;
        (_moreTitles.IsVisible, _fitting) = (fitting < titles.Count, fitting);
    }

    // Con un menú abierto, basta con pasar por encima de otro título.
    private void PassTo(Button button)
    {
        if (_panel is TitleMenu open && open.Title != TitleMenu.TitleFor(Avalonia.Automation.AutomationProperties.GetName(button) ?? ""))
        {
            _passed = Environment.TickCount64;
            Push(button);
        }
    }

    private int _asked;
    // Cuándo se ha abierto uno solo por pasar por encima.
    private long _passed;

    private async void ShowMenu(Button button, string name, Func<IReadOnlyList<MenuEntry>?> read)
    {
        var (turn, isOpen) = (++_asked, _panel?.Title == TitleMenu.TitleFor(name));
        // Quien va al título y lo pulsa quiere abrirlo, aunque al llegar ya se haya abierto solo.
        const int justPassed = 600;
        if (isOpen && Environment.TickCount64 - _passed < justPassed) return;
        if (isOpen) { _panel!.Close(); return; }
        try
        {
            var entries = await Task.Run(read); // el programa puede tardar en contestar
            if (turn != _asked || entries is null || !IsVisible) return;
            var old = _panel;
            var menu = new TitleMenu(name, entries, _screen.Area.Height / _screen.Scale - BarHeight - 60);
            _panel = menu;
            menu.Closed += (_, _) => { if (_panel == menu) _panel = null; };
            var right = _atBottom ? button.PointToScreen(new(button.Bounds.Width, 0)).X : button.PointToScreen(default).X + (int)Math.Round(menu.CardWidth * BarPanel.SizeFor(PanelBar) * _screen.Scale);
            menu.ShowUnder(right, PanelEdge, Bounds(_screen), _screen.Scale, PanelBar, _atBottom, isQuiet: true, isSwap: old is TitleMenu);
            if (old is TitleMenu) old.CloseNow(); else old?.Close();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error al abrir el menú {name}: {e.Message}"); }
    }

    /// <summary>Los paneles crecen con la barra, la de abajo o la de arriba.</summary>
    /// <summary>Lo más alto que puede ser un panel sin salirse de la pantalla.</summary>
    private double Tallest => (_screen.Area.Height / _screen.Scale - PanelBar - 48) / BarPanel.SizeFor(PanelBar);
    private int PanelBar => _atBottom ? _settings.BarTall : _settings.TopTall * DockSettings.NormalBar / DockSettings.NormalTop;
    private int PanelEdge => _atBottom ? _screen.Area.Bottom - (int)Math.Round(BarHeight * _screen.Scale) : Position.Y + Tall;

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
        panel.ShowUnder(corner.X, PanelEdge, Bounds(_screen), _screen.Scale, PanelBar, _atBottom, isCentered);
    }

    /// <summary>Enseña una notificación recién llegada, salvo que su panel ya esté abierto.</summary>
    public void ShowToast(Notice notice, Action? open = null)
    {
        if (_panel is not NoticesPanel) NoticeToast.Show(notice, _screen, _atBottom ? _settings.BarTall : null, PanelEdge, open);
    }

    private IReadOnlyList<TrayApp> Hidden => _tray.Where(a => !a.IsPromoted).ToList();

    // Si este Windows no deja leer las notificaciones, sale su propio centro.
    private void ShowNotices()
    {
        NoticeToast.CloseAll();
        if (NoticeBoard.Now is not null) { TogglePanel(_bellButton, NoticesPanel.PanelName, () => new NoticesPanel(_screen.Scale * (_atBottom ? BarPanel.SizeFor(_settings.BarTall) : 1), Tallest, _weather)); return; }
        const byte windows = 0x5B;
        _panel?.Close();
        var key = (byte)(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? 'N' : 'A');
        Task.Run(() => KeySender.Press(windows, key));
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
        GlassReflection.Changed += FitColors;
        _weather.Changed += ShowWeather;
        ShowWeather();
        FitColors();
    }

    private int Tall => (int)Math.Round(BarHeight * _screen.Scale);
    // Las ventanas maximizadas llegan hasta la barra pegada: al separarse no se mueven.
    private int Kept => (int)Math.Round(BarHeight * _screen.Scale);
    private void ReserveSpace() => Taskbar.Reserve(_handle, _atBottom ? Taskbar.Bottom : Taskbar.Top, Taken);
    /// <summary>Lo que ocupa de alto.</summary>
    public double Space => BarHeight;
    private ScreenRect Taken => _atBottom ? _screen.Area with { Top = _screen.Area.Bottom - Kept } : _screen.Area with { Bottom = _screen.Area.Top + Kept };

    /// <summary>Windows pone su barra encima al cerrar un juego, y aunque no se vea se queda con los clics.</summary>
    public bool IsCovered => _handle != 0 && IsVisible && !_isAway && OpenWindows.IsUnderTaskbar(Taken);
    public void Raise() => OpenWindows.Raise(_handle);
    public void ReserveAgain() { if (!_isFree) ReserveSpace(); }

    /// <summary>A la vista, sin contar cuando está escondida arriba.</summary>
    public bool IsShown => IsVisible && (!_isAway || _isCalled);
    // Escondida no ocupa nada: los clics llegan a la ventana maximizada.
    private void ShowArea(bool all) => OpenWindows.Clip(_handle, all ? new() { Right = _screen.Area.Width, Bottom = Tall } : new ScreenRect());

    /// <summary>Está escondida y sale al parar el ratón en el borde de arriba.</summary>
    public bool IsAway => _isAway;
    private bool _isFree, _hasCorner;

    /// <param name="frees">Las ventanas maximizadas se quedan con su sitio. En pantalla completa no hace falta, y las demás se moverían.</param>
    /// <param name="hasCorner">En la esquina de arriba están los botones de minimizar y cerrar de una ventana.</param>
    public void StepAside(bool isAway, bool frees, bool hasCorner)
    {
        if (_handle == 0) return;
        _hasCorner = hasCorner;
        if (frees != _isFree)
        {
            _isFree = frees;
            if (frees) Taskbar.Release(_handle);
            else ReserveSpace();
        }
        if (isAway == _isAway) return;
        _isAway = _watch.IsEnabled = isAway;
        (_isCalled, _ticks) = (false, 0);
        Slide();
    }

    private async void Slide()
    {
        var isOut = _isAway && !_isCalled;
        if (!isOut) { ShowTime(); ShowArea(true); }
        Glide.Move(_root, !isOut ? 0 : _atBottom ? BarHeight : -BarHeight - 1, isOut);
        if (!isOut) OpenWindows.Raise(_handle);
        Called?.Invoke(_isCalled);
        if (!isOut) return;
        await Task.Delay(Glide.TimeFor(true) + TimeSpan.FromMilliseconds(40));
        if (_isAway && !_isCalled && IsVisible) ShowArea(false);
    }

    /// <summary>Escondida, ha salido al llevar el ratón al borde o se ha vuelto a ir.</summary>
    public event Action<bool>? Called;
    /// <summary>Los iconos tienen algo abierto y la barra no se puede ir.</summary>
    public Func<bool> IsHeld { get; set; } = () => false;

    // Se mira dónde está el ratón en vez de dejar una tira arriba, que se quedaría con los clics de las pestañas del navegador.
    private void Watch()
    {
        if (!IsVisible) return; // hay un juego: ni se mira el ratón
        var (toCall, toLeave) = (_atBottom ? 2 : 3, 4); // veces seguidas
        const double windowButtons = 240;
        var (x, y, isPressed) = Core.Monitor.Pointer;
        var area = _screen.Area;
        var isInside = x >= area.Left && x < area.Right && y >= area.Top && y < area.Bottom;
        // En la esquina están los botones de minimizar y cerrar: ahí no sale, para no taparlos.
        const int strip = 3; // con otra pantalla debajo el ratón no se para justo en el borde
        var isWanted = _atBottom ? _isCalled ? isInside && y >= area.Bottom - Tall - 6 || _panel is not null || IsHeld() : isInside && y >= area.Bottom - strip && !isPressed
            : _isCalled ? isInside && y < area.Top + Tall + 6 || _panel is not null
            : isInside && y <= area.Top && x < area.Right - (_hasCorner ? windowButtons * _screen.Scale : 0) && !isPressed;
        _ticks = isWanted != _isCalled ? _ticks + 1 : 0;
        if (_ticks < (_isCalled ? toLeave : toCall)) return;
        (_isCalled, _ticks) = (isWanted, 0);
        Slide();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        Backdrop.Changed -= FitColors;
        GlassReflection.Changed -= FitColors;
        GlassReflection.Forget(Bounds(_screen), !_atBottom);
        _weather.Changed -= ShowWeather;
        _watch.Stop();
        _panel?.Close();
        Taskbar.Release(_handle);
        base.OnClosing(e);
    }

    private void FitColors() =>
        RequestedThemeVariant = Materials.Variant(Surface.Bar) is { } chosen ? chosen : _atBottom ? ThemeVariant.Dark : HasOwnColor ? _settings.TopColor == DockSettings.Light ? ThemeVariant.Light : ThemeVariant.Dark : Backdrop.VariantFor(new(Position, PixelSize.FromSize(new Size(Width, BarHeight), _screen.Scale)), Bounds(_screen));

    /// <summary>El cristal refleja la ventana que llega hasta la barra.</summary>
    public void LookBeside()
    {
        if (IsShown && _panel is null) GlassReflection.Look(Bounds(_screen), !_atBottom, Tall);
    }

    private static new PixelRect Bounds(Core.Monitor screen) => new(screen.Area.Left, screen.Area.Top, screen.Area.Width, screen.Area.Height);

    private void ShowWeather()
    {
        _degrees.Text = _weather.Now is { } now ? $"{now.Degrees}°" : _weather.City is null ? "Elige tu ciudad" : "";
        if (_weather.Now is { } shown) Show(_sky, Icons.ForSky(shown.Sky, shown.IsDay));
    }

    private (string, FontFamily)? _shaped;

    // Un uno es más estrecho que un cuatro: se deja sitio para la hora más ancha, y lo de al lado no se mueve cada minuto.
    private void KeepWidth(string text)
    {
        if (_handle == 0) return; // aún no tiene su letra
        var shape = (new string([.. text.Select(c => char.IsAsciiDigit(c) ? '0' : c)]), _clock.FontFamily);
        if (shape == _shaped) return;
        _shaped = shape;
        _clock.MinWidth = 0;
        var widest = 0.0;
        for (var digit = '0'; digit <= '9'; digit++)
        {
            _clock.Text = shape.Item1.Replace('0', digit);
            _clock.Measure(Size.Infinity);
            widest = Math.Max(widest, _clock.DesiredSize.Width);
        }
        _clock.MinWidth = Math.Ceiling(widest);
    }

    private void ShowTime()
    {
        var now = DateTime.Now;
        var text = Format.BarTime(now, _settings.DateStyle, _settings.Hours24);
        if (text == _clock.Text && _shaped is not null) return;
        KeepWidth(text);
        _clock.Text = text;
    }

    public void Refresh(BarState state)
    {
        ShowTime();
        _battery.Text = state.Battery is { } battery ? $"{battery.Percent} %{(battery.Charging ? " ⚡" : "")}" : "";
        Reveal("Batería", _battery.Text.Length > 0);
        _charge.Width = 15.0 * (state.Battery?.Percent ?? 0) / 100;
        if (!_isTurning) _volume.Drawing = DrawingFor(state.Volume);
        _music.Show(_settings is { IsBar: true, BarMusic: true } ? MusicFeed.ForBar : null);
        _network.Drawing = state.ShowsCable ? BarDrawing.Cable : BarDrawing.Wifi;
        _network.Opacity = state.HasNetwork ? 1 : 0.35;
        Reveal("Bluetooth", state.Bluetooth || _panel is BluetoothPanel);
        _language.Text = state.Language?.Short;
        Reveal("Idioma del teclado", state.Language is not null);
        _news.IsVisible = state.HasNews && _panel is not NoticesPanel;
        ShowTray(state.Tray);
        ShowCopied();
        _inUse = state.Uses;
        Reveal("Micrófono y cámara", _inUse.Count > 0 || _panel is InUsePanel);
        if (_inUse.Count > 0) _uses.Drawing = _inUse.Any(u => u.IsCamera) ? BarDrawing.Camera : BarDrawing.Microphone;
        Reveal("Brillo", state.HasBrightness);
        Tell("Micrófono y cámara", InUsePanel.Tell(_inUse));
        Tell("Red", !state.HasNetwork ? "Sin red" : state.ShowsCable ? "Red: por cable" : "Red: wifi");
        Tell("Volumen", state.Volume is not { } sound ? "Volumen: sin salida de sonido" : sound.Muted ? "Volumen: en silencio" : $"Volumen: {sound.Percent} %");
        if (state.Battery is { } charge) Tell("Batería", $"Batería: {charge.Percent} %{(charge.Charging ? ", enchufada" : "")}");
        Tell("Notificaciones", state.HasNews ? "Notificaciones: hay nuevas" : "Notificaciones");
    }

    private IReadOnlyList<CaptureUse> _inUse = [];

    // Al dejar el ratón encima dice cómo está de verdad.
    private void Tell(string name, string text)
    {
        if (ToolTip.GetTip(_indicators[name]) as string != text) ToolTip.SetTip(_indicators[name], text);
    }

    /// <summary>El botón de lo copiado sale en cuanto hay algo.</summary>
    public void ShowCopied() => Reveal("Copiado", CopiedPanel.Watch?.List.Items.Count > 0 || _panel is CopiedPanel);

    // Solo si es otro dibujo: cambiarlo repinta la barra entera.
    private static void Show(Avalonia.Controls.Shapes.Path path, string data)
    {
        if (path.Tag as string == data) return;
        path.Tag = data;
        path.Data = Geometry.Parse(data);
    }

    private bool _inColor;

    private void ShowTray(IReadOnlyList<TrayApp> apps)
    {
        _tray = apps;
        Reveal("Programas activos", apps.Any(a => !a.IsPromoted));
        const int most = 6;
        var shown = apps.Where(a => a.IsPromoted).Take(most).ToList();
        if (_inColor == !_settings.MacIcons && shown.Select(a => a.Path).SequenceEqual(_inBar)) return;
        _inColor = !_settings.MacIcons;
        _inBar = shown.Select(a => a.Path).ToList();
        _promoted.Children.Clear();
        foreach (var app in shown)
        {
            var picture = TrayPanel.Picture(app, 16, _screen.Scale * Growth);
            if (_settings.MacIcons && picture.Source is Avalonia.Media.Imaging.Bitmap color) picture.Source = BarGlyph.WithoutColor(color);
            var button = Button(picture, app.Name, () => TrayPanel.Open(app));
            button.Padding = new(6, 2);
            _promoted.Children.Add(button);
        }
    }
}
