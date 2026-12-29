using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Axentra.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Panel que cuelga de un botón de la barra superior. Se cierra al pulsar fuera o con Esc.</summary>
public abstract class BarPanel : Window
{
    protected const double Shadow = 14;
    /// <summary>Cuánto se redondean los paneles y menús, las tarjetas de dentro y lo que va en ellas.</summary>
    public const double Corner = 10, CardCorner = 8, ItemCorner = 7;
    /// <summary>Cuánto tapa el tinte de los paneles lo que hay detrás.</summary>
    public const double Cover = 0.26;
    private const double Near = 6;
    private readonly DispatcherTimer _timer = new();
    private readonly Panel _card;
    private readonly LiquidGlass _glass = new() { Radius = Corner, Strength = Cover, Adapts = true };
    protected StackPanel Body { get; } = new() { Spacing = 10 };
    private readonly LayoutTransformControl _scaled = new();
    private readonly Border _shade = new() { CornerRadius = new(Corner), BoxShadow = BoxShadows.Parse("0 4 12 0 #40000000") };

    protected BarPanel(string title, double width, TimeSpan refresh)
    {
        Title = title;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.Height;
        Width = width + 2 * Shadow;
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));
        _glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("Card"));
        _glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        Body.Margin = new(18, 14, 18, 18); // el título ya trae algo de aire encima: así se ve igual por los cuatro lados
        _card = new Panel { Margin = new(Shadow, 6, Shadow, Shadow), Children = { _shade, _glass, _scaled } };
        _scaled.Child = new Border { Child = Body }; // el margen, por dentro: el de lo que se reduce se queda sin reducir y descuadra los lados
        Content = _card;
        if (Motion.IsEnabled)
        {
            _card.Opacity = 0;
            _card.Transitions = Moves(coming: true);
        }
        _timer.Interval = refresh;
        _timer.Tick += (_, _) => Refresh();
        Deactivated += (_, _) => { if (!Stays && !IsQuiet) Close(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    // Llega frenando y se va un poco más deprisa.
    private static Transitions Moves(bool coming) =>
    [
        new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(coming ? 110 : LeaveTime) },
        new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(coming ? 260 : LeaveTime), Easing = coming ? new SpringEasing() : new CubicEaseIn() },
    ];

    private const int LeaveTime = 120;
    private bool _isLeaving, _isGone;
    private TransformOperations _away = TransformOperations.Parse("translateY(-12px) scale(0.93)");

    /// <summary>Sin despedida: otro ocupa ya su sitio.</summary>
    public void CloseNow()
    {
        _isGone = true;
        Close();
    }

    // Vuelve hacia la barra de la que ha salido y entonces se cierra.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_isGone || !IsVisible || !Motion.IsEnabled || e.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)) return;
        e.Cancel = true;
        if (_isLeaving) return;
        (_isLeaving, _card.IsHitTestVisible) = (true, false);
        _timer.Stop();
        _card.Transitions = Moves(coming: false);
        (_card.Opacity, _card.RenderTransform) = (0, _away);
        DispatcherTimer.RunOnce(CloseNow, TimeSpan.FromMilliseconds(LeaveTime + 20));
    }

    /// <summary>Cuánto se reduce un panel para ir con el tamaño de la barra de cristal.</summary>
    public static double SizeFor(int bar) => Math.Clamp(0.86 * bar / DockSettings.NormalBar, 0.8, 1);

    /// <summary>Ha salido solo, al pasar el ratón: no coge el foco y lo cierra quien lo ha abierto.</summary>
    public bool IsQuiet { get; private set; }

    /// <summary>Pasa a ser un panel como los demás: se queda hasta que se pulsa fuera.</summary>
    public void Hold()
    {
        IsQuiet = false;
        Activate();
    }

    /// <summary>El ratón está encima, en píxeles de la pantalla.</summary>
    public bool IsUnder(int x, int y) => x >= Position.X && y >= Position.Y && x < Position.X + Bounds.Width * RenderScaling && y < Position.Y + Bounds.Height * RenderScaling;

    /// <summary>No se cierra al perder el foco.</summary>
    protected bool Stays { get; set; }

    /// <summary>Lo más ancho que puede llegar a ser abierto: el cristal enseña lo que hay detrás hasta ahí.</summary>
    protected virtual double Widest => 0;
    private double _size = 1;
    private int _top;
    private Action? _place, _rest;

    /// <summary>Uno que sale por encima de algo que cambia de alto lo sigue.</summary>
    public void Follow(int top)
    {
        if (top == _top) return;
        _top = top;
        _rest?.Invoke();
    }

    /// <summary>Cambia de ancho ya abierto, sin despegarse de su botón.</summary>
    protected void Resize(double width)
    {
        Width = width * _size + 2 * Shadow;
        _place?.Invoke();
    }

    /// <summary>Vuelve a leer lo que enseña.</summary>
    protected abstract void Refresh();

    /// <param name="right">Borde derecho del botón, en píxeles de la pantalla.</param>
    /// <param name="screen">Pantalla donde está la barra.</param>
    /// <param name="isCentered"><paramref name="right"/> es el centro del panel.</param>
    /// <param name="isSwap">Sustituye a otro que ya estaba abierto.</param>
    /// <param name="bar">Alto de la barra de cristal con la que va el panel, para que salga igual de grande con los dos estilos.</param>
    /// <param name="above">Sale por encima de <paramref name="top"/>, en vez de colgar de ahí.</param>
    public void ShowUnder(int right, int top, PixelRect screen, double scale, int bar, bool above, bool isCentered = false, bool isQuiet = false, bool isSwap = false)
    {
        // Al pasar de un título a otro no se vuelve a presentar.
        if (isSwap) (_card.Transitions, _card.Opacity) = (null, 1);
        IsQuiet = isQuiet;
        ShowActivated = !isQuiet;
        _size = SizeFor(bar);
        _scaled.LayoutTransform = new ScaleTransform(_size, _size);
        CrispText.SetScale(Body, _size * scale);
        Width = (Width - 2 * Shadow) * _size + 2 * Shadow;
        _glass.Radius = Corner * _size;
        _shade.CornerRadius = new(Corner * _size);
        _top = top;
        if (above) _card.Margin = new(Shadow, Shadow, Shadow, Near); // casi tocando la barra
        if (above) _away = TransformOperations.Parse("translateY(14px) scale(0.93)");
        _card.RenderTransformOrigin = new(0.5, above ? 1 : 0, RelativeUnit.Relative);
        if (Motion.IsEnabled) _card.RenderTransform = _away;
        Refresh();
        var width = (int)Math.Round(Width * scale);
        var margin = (int)Math.Round(Shadow * scale);
        int Left(int wide) => Math.Clamp(isCentered ? right - wide / 2 : right - wide + margin, screen.X, Math.Max(screen.X, screen.Right - wide));
        Position = new PixelPoint(Left(width), top);
        _place = () => Position = Position.WithX(Left((int)Math.Round(Width * scale)));
        // Se mira lo que hay debajo justo antes de taparlo.
        const double tallest = 720;
        var tall = (int)Math.Min(tallest * scale, above ? top - screen.Y : screen.Bottom - top);
        if (above) Position = Position.WithY(top - tall);
        var widest = Math.Max(width, (int)Math.Round((Widest * _size + 2 * Shadow) * scale));
        _glass.Behind = Backdrop.Capture(new PixelRect(Left(widest), Position.Y, widest, tall));
        // Sobre un fondo oscuro, cristal oscuro: uno claro tendría que taparlo casi entero para poder leerse.
        void Match(double light) => RequestedThemeVariant = light < 0.55 ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        if (_glass.Behind is { } behind) Match(behind.Light);
        Show();
        if (above)
        {
            // Se apoya en la barra, también si cambia de alto al desplegar algo.
            _rest = () => Position = Position.WithY(Math.Max(screen.Y, _top - (int)Math.Round(Bounds.Height * scale)));
            _rest();
            SizeChanged += (_, _) => _rest();
        }
        // Ya se sabe lo que mide: cuenta solo lo que de verdad queda debajo del panel.
        if (_glass.Behind is { } covered) Match(covered.LightAt(new PixelRect(Position, new PixelSize(width, Math.Max(1, (int)(Bounds.Height * scale))))));
        if (!isQuiet) Activate();
        (_card.Opacity, _card.RenderTransform) = (1, TransformOperations.Parse("translateY(0px) scale(1)"));
        _timer.Start();
    }

    /// <summary>Junto a un dock que está a un lado de la pantalla.</summary>
    /// <param name="middle">El centro del icono, de arriba abajo.</param>
    /// <param name="edge">Dónde acaba el dock.</param>
    public void ShowBeside(DockSide side, int middle, int edge, PixelRect screen, double scale, int bar, bool isQuiet)
    {
        const double tallest = 720;
        var isLeft = side == DockSide.Left;
        IsQuiet = isQuiet;
        ShowActivated = !isQuiet;
        _size = SizeFor(bar);
        _scaled.LayoutTransform = new ScaleTransform(_size, _size);
        CrispText.SetScale(Body, _size * scale);
        Width = (Width - 2 * Shadow) * _size + Shadow + Near;
        (_glass.Radius, _shade.CornerRadius) = (Corner * _size, new(Corner * _size));
        _card.Margin = isLeft ? new(Near, Shadow, Shadow, Shadow) : new(Shadow, Shadow, Near, Shadow);
        _away = TransformOperations.Parse($"translateX({(isLeft ? -14 : 14)}px) scale(0.93)");
        _card.RenderTransformOrigin = new(isLeft ? 0 : 1, 0.5, RelativeUnit.Relative);
        if (Motion.IsEnabled) _card.RenderTransform = _away;
        Refresh();
        _top = edge;
        PixelPoint At(int tall) => new(isLeft ? _top : _top - (int)Math.Round(Width * scale), Math.Clamp(middle - tall / 2, screen.Y, Math.Max(screen.Y, screen.Bottom - tall)));
        var most = (int)Math.Min(tallest * scale, screen.Height);
        Position = At(most);
        _glass.Behind = Backdrop.Capture(new PixelRect(Position.X, Position.Y, (int)Math.Round(Width * scale), most));
        void Match(double light) => RequestedThemeVariant = light < 0.55 ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        if (_glass.Behind is { } behind) Match(behind.Light);
        Show();
        _place = _rest = () => Position = At((int)Math.Round(Bounds.Height * scale));
        _rest();
        SizeChanged += (_, _) => _rest();
        if (_glass.Behind is { } covered) Match(covered.LightAt(new PixelRect(Position, new PixelSize((int)Math.Round(Width * scale), Math.Max(1, (int)(Bounds.Height * scale))))));
        if (!isQuiet) Activate();
        (_card.Opacity, _card.RenderTransform) = (1, TransformOperations.Parse("translateX(0px) scale(1)"));
        _timer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }

    internal static TextBlock Text(string text, params string[] classes)
    {
        var block = new FineText { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        block.Classes.AddRange(classes);
        return block;
    }

    /// <summary>Abre la página de Configuración de Windows para lo que no cabe aquí.</summary>
    protected Button SettingsLink(string text, string page)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += (_, _) =>
        {
            Process.Start(new ProcessStartInfo("explorer.exe", page))?.Dispose();
            Close();
        };
        return button;
    }

    internal static Grid Row(Control left, Control right)
    {
        Grid.SetColumn(right, 1);
        return new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10, Children = { left, right } };
    }

    /// <summary>Convierte un botón en la cruz pequeña de una esquina.</summary>
    internal static void MakeCross(Button button, string name, string tip) => MakeSign(button, "M0,0 L8,8 M8,0 L0,8", name, tip);

    /// <summary>Un botón pequeño con un signo dibujado en un cuadro de 8.</summary>
    internal static void MakeSign(Button button, string drawing, string name, string? tip = null)
    {
        var cross = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(drawing), StrokeThickness = 1.4 };
        cross.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, cross.GetResourceObservable("Ink"));
        button.Classes.Add("flat");
        (button.Content, button.Width, button.Height, button.MinWidth, button.MinHeight, button.Padding, button.CornerRadius) = (cross, 24, 24, 0, 0, new(0), new(8));
        (button.HorizontalAlignment, button.HorizontalContentAlignment) = (HorizontalAlignment.Right, HorizontalAlignment.Center);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, tip ?? name);
    }

    internal static Avalonia.Controls.Shapes.Path Line(string data)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data) };
        path.Classes.Add("line");
        return path;
    }
}

public sealed class VolumePanel : BarPanel
{
    private readonly SoundBar _level = new();
    private readonly TextBlock _none = Text("No hay altavoces ni auriculares conectados.", "muted");
    private readonly OutputPicker _outputs = new();
    private readonly MusicCard _music = new();
    private readonly AppVolumeList _apps = new();

    private readonly Func<bool>? _songIsInBar;

    /// <param name="songIsInBar">La canción ya está a la vista en la barra: aquí no se repite.</param>
    public VolumePanel(Func<bool>? songIsInBar = null) : base("Volumen", 350, TimeSpan.FromSeconds(1))
    {
        _songIsInBar = songIsInBar;
        Body.Children.AddRange([Text("Volumen", "h2"), _level, _none, _outputs, _music, _apps, SettingsLink("Ajustes de sonido", "ms-settings:sound")]);
        _level.Moved += Volume.Set;
        _level.MutePressed += () =>
        {
            if (Volume.Read() is { } now) Volume.Mute(!now.Muted);
            Refresh();
        };
    }

    protected override void Refresh()
    {
        var now = Volume.Read();
        _outputs.Refresh();
        if (_songIsInBar?.Invoke() == true) _music.IsVisible = false;
        else _music.Refresh();
        _apps.Refresh();
        (_level.IsVisible, _none.IsVisible) = (now is not null, now is null);
        if (now is { } read) _level.Show(read.Percent, read.Muted);
    }
}

public sealed class BatteryPanel : BarPanel
{
    private readonly TextBlock _percent = Text("", "strong"), _detail = Text("", "muted");
    private readonly ProgressBar _bar = new() { Maximum = 100 };
    private readonly StackPanel _bright = new() { Spacing = 2 };
    private readonly Slider _level = new() { Minimum = 0, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true };
    private bool _reading;

    public BatteryPanel() : base("Batería", 280, TimeSpan.FromSeconds(5))
    {
        Avalonia.Automation.AutomationProperties.SetName(_level, "Brillo");
        _bright.Children.AddRange([Text("Brillo de la pantalla"), _level]);
        Body.Children.AddRange([Row(Text("Batería", "h2"), _percent), _bar, _detail, _bright, SettingsLink("Ajustes de batería", "ms-settings:batterysaver")]);
        _level.ValueChanged += (_, e) => { if (!_reading) Brightness.Set((int)e.NewValue); };
    }

    protected override void Refresh()
    {
        var battery = Desktop.Battery();
        _bar.IsVisible = battery is not null;
        _bar.Value = battery?.Percent ?? 0;
        _percent.Text = battery is { } b ? $"{b.Percent} %" : "";
        _detail.Text = battery switch
        {
            null => "Este PC no tiene batería.",
            { Percent: 100, Charging: true } => "Cargada y enchufada.",
            { Charging: true } => "Enchufada.",
            _ => Desktop.BatteryLeft() is { } left ? $"Quedan unas {(int)left.TotalHours} h {left.Minutes} min." : "Con batería.",
        };
        var brightness = Brightness.Read();
        _bright.IsVisible = brightness is not null;
        _reading = true;
        if (brightness is { } level && Math.Abs(_level.Value - level) > 5) _level.Value = level;
        _reading = false;
    }
}

public sealed class CalendarPanel : BarPanel
{
    private readonly TextBlock _time = Text("", "figure"), _date = Text("", "muted");

    private readonly bool _hours24;

    public CalendarPanel(bool hours24) : base("Calendario", 292, TimeSpan.FromSeconds(1))
    {
        _hours24 = hours24;
        _date.TextAlignment = TextAlignment.Right;
        Body.Children.AddRange([Row(_time, _date), new Calendar { Classes = { "small" }, HorizontalAlignment = HorizontalAlignment.Center, DisplayDate = DateTime.Today, SelectedDate = DateTime.Today }, Text("Recordatorios", "strong"), new ScrollViewer { MaxHeight = 260, Content = new ReminderList(hours24) }]);
    }

    protected override void Refresh()
    {
        // «p. m.» más pequeño: con una fecha larga al lado no cabría.
        var time = Format.Time(DateTime.Now, _hours24).Split('\u00a0', 2);
        _time.Inlines = [new Run(time[0])];
        if (time.Length > 1) _time.Inlines.Add(new Run('\u00a0' + time[1]) { FontSize = 13 });
        var date = DateTime.Now.ToString("dddd\nd 'de' MMMM");
        _date.Text = char.ToUpper(date[0]) + date[1..];
    }
}

public sealed class WifiPanel : BarPanel
{
    private readonly Wifi? _wifi = Wifi.Open();
    private readonly ToggleSwitch _on = new();
    private readonly TextBlock _message = Text("", "muted"), _cable = Text("");
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly Button _location;
    private IReadOnlyList<WifiNetwork> _shown = [];
    private string? _asking;
    private bool _reading, _busy;
    private DateTime _messageUntil;

    public WifiPanel() : base("Red", 320, TimeSpan.FromSeconds(3))
    {
        Avalonia.Automation.AutomationProperties.SetName(_on, "Wifi");
        _location = SettingsLink("Dar permiso de ubicación", "ms-settings:privacy-location");
        Body.Children.AddRange([Row(Text("Red", "h2"), _on), _cable, _message, _location, new ScrollViewer { MaxHeight = 340, Content = _list }, SettingsLink("Ajustes de red", "ms-settings:network")]);
        _on.IsCheckedChanged += (_, _) =>
        {
            if (!_reading) Try(() => _wifi!.Turn(_on.IsChecked == true), _on.IsChecked == true ? "Encendiendo…" : "");
        };
        Try(() => _wifi?.Scan(), "");
    }

    protected override async void Refresh()
    {
        var cable = Wifi.Cable;
        _cable.IsVisible = cable is not null;
        if (cable is { } card) _cable.Text = $"Conectado por cable, {Wifi.SpeedText(card.Speed)}\n{card.Name}";
        if (_wifi is null)
        {
            (_on.IsVisible, _location.IsVisible) = (false, false);
            _message.IsVisible = true;
            _message.Text = cable is null ? "El cable de red no está conectado y este PC no tiene wifi." : "Este PC no tiene wifi.";
            return;
        }
        if (_busy) return;
        _busy = true;
        // Windows puede tardar en contestar y no debe parar el dock.
        var (on, networks) = await Task.Run(() => (_wifi.IsOn, _wifi.List()));
        _busy = false;
        _reading = true;
        _on.IsChecked = on;
        _reading = false;
        _location.IsVisible = on && networks is null;
        if (DateTime.UtcNow > _messageUntil)
            _message.Text = !on ? "El wifi está apagado." : networks is null ? "Windows no deja ver las redes sin permiso de ubicación. Axentra no usa tu ubicación."
                : networks.Count == 0 ? "Buscando redes…" : "";
        _message.IsVisible = _message.Text?.Length > 0;
        var now = on ? networks ?? [] : [];
        // Mientras se escribe la clave la lista no se mueve.
        if (_asking is not null || now.SequenceEqual(_shown)) return;
        _shown = now;
        ShowList();
    }

    private void ShowList()
    {
        _list.Children.Clear();
        foreach (var network in _shown)
        {
            _list.Children.Add(Item(network));
            if (_asking == network.Name) _list.Children.Add(PasswordBox(network));
        }
    }

    private Button Item(WifiNetwork network)
    {
        const string arcs = "M7.5,13.3 C9,12.2 11,12.2 12.5,13.3 M10,16 V16.3";
        var signal = Line(network.Signal > 66 ? "M2.5,7.5 C7,3.5 13,3.5 17.5,7.5 M5,10.5 C8,8 12,8 15,10.5 " + arcs : network.Signal > 33 ? "M5,10.5 C8,8 12,8 15,10.5 " + arcs : arcs);
        var detail = network.IsConnected ? "Conectada. Pulsa para desconectar." : network.IsKnown ? "Guardada" : network.Security == WifiSecurity.Open ? "Abierta, sin clave" : "Con clave";
        var name = new FineText { Text = network.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = network.IsConnected ? FontWeight.SemiBold : FontWeight.Normal };
        var texts = new StackPanel { Children = { name, Text(detail, "muted") } };
        Grid.SetColumn(texts, 1);
        var button = new Button
        {
            Classes = { "flat" }, CornerRadius = new(ItemCorner), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new(10, 7),
            Content = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { signal, texts } },
        };
        Avalonia.Automation.AutomationProperties.SetName(button, network.Name);
        button.Click += (_, _) =>
        {
            if (network.IsConnected) Try(_wifi!.Disconnect, "Desconectando…");
            else if (network.IsKnown || network.Security == WifiSecurity.Open) Try(() => _wifi!.Connect(network), $"Conectando con {network.Name}…");
            else if (network.Security == WifiSecurity.Password)
            {
                _asking = _asking == network.Name ? null : network.Name;
                ShowList();
            }
            else Say("Esta red pide usuario u otros datos. Conéctate desde «Ajustes de red».");
        };
        return button;
    }

    private StackPanel PasswordBox(WifiNetwork network)
    {
        var box = new TextBox { PasswordChar = '•', PlaceholderText = "Clave de la red", MaxLength = 63 };
        var connect = new Button { Content = "Conectar", IsEnabled = false };
        connect.Classes.Add("primary");
        box.TextChanged += (_, _) => connect.IsEnabled = Wifi.IsValidPassword(box.Text ?? "");
        void Go()
        {
            if (!connect.IsEnabled) return;
            _asking = null;
            Try(() => _wifi!.Connect(network, box.Text), $"Conectando con {network.Name}… Si no conecta, revisa la clave.");
            ShowList();
        }
        connect.Click += (_, _) => Go();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
        box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => box.Focus());
        return new StackPanel { Margin = new(8, 0, 8, 8), Spacing = 8, Children = { box, connect } };
    }

    private void Say(string text)
    {
        (_message.Text, _message.IsVisible) = (text, text.Length > 0);
        _messageUntil = text.Length > 0 ? DateTime.UtcNow.AddSeconds(8) : default;
    }

    private void Try(Action action, string text)
    {
        try
        {
            action();
            Say(text);
        }
        catch (Win32Exception e) { Say($"Windows no lo ha permitido: {e.Message}"); }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        // Puede haber una lectura en marcha: se cierra cuando termine.
        DispatcherTimer.RunOnce(() => _wifi?.Dispose(), TimeSpan.FromSeconds(10));
    }
}

/// <summary>Programas abiertos que en Windows están junto al reloj.</summary>
public sealed class TrayPanel : BarPanel
{
    private const double Air = 18, Narrowest = 132;
    private const int MostColumns = 5;
    public const string PanelName = "Programas activos";
    private readonly Avalonia.Controls.Primitives.UniformGrid _grid = new();
    /// <summary>Está abierto: la lista se lee más a menudo.</summary>
    public static bool IsWatched { get; private set; }
    private readonly Func<IReadOnlyList<TrayApp>> _read;
    private readonly double _scale;
    private readonly int _side;
    private List<string>? _shown;
    private readonly ClickCounter _clicks = new();

    /// <param name="read">Los que hay ahora: mientras está abierto, salen y se van con sus programas.</param>
    /// <param name="scale">Píxeles de la pantalla por cada unidad del panel: los iconos se piden con sus píxeles justos para que salgan nítidos.</param>
    /// <param name="side">Lado de los iconos.</param>
    public TrayPanel(Func<IReadOnlyList<TrayApp>> read, double scale, int side) : base(PanelName, WidthFor(read().Count, side), TimeSpan.FromSeconds(1))
    {
        (_read, _scale, _side, IsWatched) = (read, scale, side, true);
        Closed += (_, _) => { IsWatched = false; _clicks.Dispose(); };
        Body.Margin = new(12);
        var title = Text(PanelName);
        (title.FontSize, title.FontWeight, title.Margin, title.TextWrapping) = (13, FontWeight.SemiBold, new(6, 0, 0, 0), TextWrapping.NoWrap);
        Body.Children.AddRange([title, _grid]);
    }

    private static int Columns(int count) => Math.Clamp(count, 1, MostColumns);
    private static double WidthFor(int count, int side) => 24 + Math.Max(Narrowest, Columns(count) * (side + Air));
    protected override double Widest => WidthFor(MostColumns, DockSettings.LargestTray);

    protected override void Refresh()
    {
        var apps = _read();
        if (Stays || _shown is not null && _shown.SequenceEqual(apps.Select(a => a.Path))) return;
        if (apps.Count == 0) { Close(); return; }
        _shown = apps.Select(a => a.Path).ToList();
        _grid.Columns = Columns(apps.Count);
        _grid.Children.Clear();
        foreach (var app in apps) _grid.Children.Add(Icon(app));
        if (IsVisible) Resize(WidthFor(apps.Count, _side));
    }

    private Button Icon(TrayApp app)
    {
        var lazy = LazyIcon.ForTray(app, (int)Math.Round(_side * _scale));
        var side = Math.Round(_side * _scale) / _scale;
        var image = new Image { Width = side, Height = side, Source = lazy.Image, UseLayoutRounding = true };
        if (lazy.IsMissing) lazy.PropertyChanged += (_, _) => image.Source = lazy.Image;
        var button = new Button { Content = image, Classes = { "flat" }, Width = _side + Air, Height = _side + Air, MinWidth = 0, Padding = new(0), CornerRadius = new(8), HorizontalContentAlignment = HorizontalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(button, app.Name);
        ToolTip.SetTip(button, app.Name);
        button.Click += (_, _) => _ = PressAsync(app, false);
        button.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) _ = PressAsync(app, true); };
        return button;
    }

    // El de Windows tarda un instante en estar listo: el panel espera quieto y se va cuando ya se ha pulsado.
    private async Task PressAsync(TrayApp app, bool isRight)
    {
        if (Stays) return;
        Stays = true;
        if (await Task.Run(() => TrayApps.Press(app, isRight, _clicks, () => Dispatcher.UIThread.Post(Close)))) return;
        Services.Log.Write($"No se ha podido pulsar el icono de {app.Name} en Windows: {WindowsTray.Problem}");
        Close();
        Open(app);
    }

    /// <summary>Para la barra: suelto y pequeño, sin base.</summary>
    public static Image Picture(TrayApp app, double size, double scale)
    {
        var pixels = (int)Math.Round(size * scale);
        var image = new Image { Width = pixels / scale, Height = pixels / scale, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = true };
        RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.MediumQuality);
        if (IconReader.HasOwn(app.Path)) image.Source = LazyIcon.Convert(IconReader.LargeForPath(app.Path)?.Shrink(pixels));
        try { if (image.Source is null && app.Icon is { Length: > 0 } png) image.Source = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(png)); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        image.Source ??= LazyIcon.Convert(IconReader.ForPath(app.Path)?.Shrink(pixels));
        return image;
    }

    public static void Open(TrayApp app) => _ = Task.Run(() =>
    {
        try { TrayApps.Open(app); }
        catch (Exception e) when (e is IOException or Win32Exception) { Services.Log.Write($"Error al abrir {app.Name} desde la barra: {e.Message}"); }
    });
}

public sealed class BluetoothPanel : BarPanel
{
    private readonly StackPanel _list = new() { Spacing = 4 };
    private readonly TextBlock _message = Text("Buscando…", "muted");
    private IReadOnlyList<BluetoothDevice>? _shown;
    private (ulong Address, bool Connects, DateTime Until)? _waiting;
    private bool _reading;

    public BluetoothPanel() : base("Bluetooth", 300, TimeSpan.FromSeconds(1)) =>
        Body.Children.AddRange([Row(Text("Bluetooth", "h2"), Text("Encendido", "muted")), _list, _message, SettingsLink("Ajustes de Bluetooth", "ms-settings:bluetooth")]);

    protected override async void Refresh()
    {
        if (_reading) return;
        _reading = true;
        var devices = await Task.Run(Bluetooth.Devices);
        _reading = false;
        if (_waiting is { } asked)
        {
            if (devices.Any(d => d.Address == asked.Address && d.IsConnected == asked.Connects)) (_waiting, _message.Text, _shown) = (null, "", null);
            else if (DateTime.UtcNow > asked.Until) (_waiting, _message.Text, _shown) = (null, asked.Connects ? "No contesta. Comprueba que está encendido y cerca." : "Sigue conectado. Prueba en los ajustes.", null);
        }
        else if (devices.Count == 0) _message.Text = "No hay nada conectado.";
        else if (_shown is null || _shown.Count == 0) { if (_message.Text is "Buscando…" or "No hay nada conectado.") _message.Text = ""; }
        _message.IsVisible = _message.Text?.Length > 0;
        if (_shown is not null && devices.SequenceEqual(_shown)) return;
        _shown = devices;
        _list.Children.Clear();
        foreach (var device in devices) _list.Children.Add(Item(device));
        _list.IsVisible = devices.Count > 0;
    }

    private Border Item(BluetoothDevice device)
    {
        var name = Text(device.Name);
        (name.TextWrapping, name.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        ToolTip.SetTip(name, device.Name);
        var busy = _waiting?.Address == device.Address;
        var state = Text(busy ? device.IsConnected ? "Desconectando…" : "Conectando…" : device.IsConnected ? "Conectado" : "Sin conectar", "muted");
        var button = new Button { Content = device.IsConnected ? "Desconectar" : "Conectar", MinWidth = 0, MinHeight = 0, Height = 28, Padding = new(10, 0), FontSize = 12, IsEnabled = _waiting is null };
        Avalonia.Automation.AutomationProperties.SetName(button, $"{button.Content} {device.Name}");
        button.Click += (_, _) => Switch(device);
        var card = new Border { CornerRadius = new(CardCorner), Padding = new(12, 8, 8, 8), Child = Row(new StackPanel { Children = { name, state } }, button) };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("Pressable"));
        return card;
    }

    private void Switch(BluetoothDevice device)
    {
        _waiting = (device.Address, !device.IsConnected, DateTime.UtcNow.AddSeconds(12));
        (_shown, _message.Text) = (null, "");
        Refresh();
        _ = Task.Run(() => device.IsConnected ? BluetoothLink.Disconnect(device) : BluetoothLink.Connect(device));
    }
}

public sealed class LanguagePanel : BarPanel
{
    /// <param name="window">Ventana en la que se estaba escribiendo: el idioma se cambia en ella.</param>
    public LanguagePanel(nint window) : base("Idioma del teclado", 260, TimeSpan.FromMinutes(1))
    {
        Body.Children.Add(Text("Idioma del teclado", "h2"));
        var current = InputLanguages.Current(window).Layout;
        foreach (var language in InputLanguages.All())
        {
            var button = new Button { Content = language.Name, HorizontalAlignment = HorizontalAlignment.Stretch };
            if (language.Layout == current) button.Classes.Add("primary");
            button.Click += (_, _) => { InputLanguages.Use(language, window); Close(); };
            Body.Children.Add(button);
        }
        Body.Children.Add(Text("También con Windows + Espacio.", "muted"));
    }

    protected override void Refresh() { }
}
