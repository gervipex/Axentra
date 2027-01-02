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
    private readonly LiquidGlass _glass = new() { Radius = Corner, Strength = Cover, Adapts = true, Surface = Surface.Panel };
    protected StackPanel Body { get; } = new() { Spacing = 10 };
    private readonly LayoutTransformControl _scaled = new();
    private readonly Border _shade = new() { CornerRadius = new(Corner), BoxShadow = Materials.Shadow("0 4 12 0", 0x40) };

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
        Deactivated += (_, _) => { if (!Stays && !IsQuiet && !_isLeaving && !_isGone) Close(); }; // al cerrarse también pierde el foco: cerrarla otra vez dejaría la barra atascada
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
        if (_isGone || !IsVisible || !Motion.IsEnabled || e.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)) { _isGone = true; return; }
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
        _glass.Behind = Materials.Behind(new PixelRect(Left(widest), Position.Y, widest, tall));
        // Sobre un fondo oscuro, cristal oscuro: uno claro tendría que taparlo casi entero para poder leerse.
        void Match(double? light) => Materials.Match(this, light);
        Match(_glass.Behind?.Light);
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
        _glass.Behind = Materials.Behind(new PixelRect(Position.X, Position.Y, (int)Math.Round(Width * scale), most));
        void Match(double? light) => Materials.Match(this, light);
        Match(_glass.Behind?.Light);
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
    protected Button SettingsLink(string text, string page) => Link(text, () => Process.Start(new ProcessStartInfo("explorer.exe", page))?.Dispose());

    /// <summary>Una línea al final del panel que lleva a otro sitio y lo cierra.</summary>
    protected Button Link(string text, Action open)
    {
        var button = LineButton(new FineText { Text = text + "…", FontWeight = FontWeight.Medium }, text);
        button.Click += (_, _) => { open(); Close(); };
        return button;
    }

    /// <summary>Un botón que ocupa todo el ancho, con lo suyo a la izquierda.</summary>
    internal static Button LineButton(Control content, string name, double height = 32)
    {
        var button = new Button { Classes = { "flat" }, Content = content, Height = height, MinHeight = 0, Padding = new(8, 0), CornerRadius = new(ItemCorner), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        return button;
    }

    /// <summary>El margen de los paneles hechos con tarjetas.</summary>
    protected const double Around = 12;

    /// <summary>El título del panel, con lo que lleve a la derecha, a la altura de lo que hay dentro de las tarjetas.</summary>
    internal static Control Head(string title, Control? right = null)
    {
        Control head = Text(title, "h2");
        if (right is not null) head = Row(head, right);
        (head.Margin, head.MinHeight) = (new(8, 2, 8, 0), 24);
        return head;
    }

    /// <summary>Cada grupo de cosas de un panel va en su tarjeta.</summary>
    internal static Border Card(Control content, double padding = 6)
    {
        var card = new Border { CornerRadius = new(CardCorner), Padding = new(padding), Child = content };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("Pressable"));
        return card;
    }

    /// <summary>Un icono en su círculo, relleno si eso está encendido o conectado.</summary>
    internal static Border Round(string icon, bool isOn, IBrush? fill = null)
    {
        const double side = 34;
        var drawing = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(icon), Width = 20, Height = 20, StrokeThickness = 1.5, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        var circle = new Border { Width = side, Height = side, CornerRadius = new(side / 2), Child = drawing };
        if (fill is null) circle.Bind(Border.BackgroundProperty, circle.GetResourceObservable(isOn ? "Accent" : "Groove"));
        else (circle.Background, drawing.Stroke) = (fill, Brushes.White);
        if (fill is null) drawing.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, drawing.GetResourceObservable(isOn ? "PrimaryInk" : "Ink"));
        return circle;
    }

    /// <summary>Círculo, nombre y estado, y algo a la derecha.</summary>
    internal static Grid Item(Border circle, string name, string detail, Control? right = null)
    {
        var title = new FineText { Text = name, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        var state = new FineText { Text = detail, FontSize = 12, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        state.Classes.Add("muted");
        ToolTip.SetTip(title, name);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, state } };
        Grid.SetColumn(texts, 1);
        var row = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Children = { circle, texts } };
        if (right is null) return row;
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 2);
        row.Children.Add(right);
        return row;
    }

    internal static TextBlock Small(string text)
    {
        var small = Text(text, "muted");
        small.FontSize = 12;
        return small;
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

/// <summary>Programas abiertos que en Windows están junto al reloj.</summary>
public sealed class TrayPanel : BarPanel
{
    private const double Air = 18, Narrowest = 196;
    private const int MostColumns = 5;
    public const string PanelName = "Programas activos";
    private readonly Avalonia.Controls.Primitives.UniformGrid _grid = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Button _choose;
    private readonly FineText _chooseText = new() { Text = "Elegir", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hint = Small("");
    private bool _isChoosing;
    private DockSettings _settings = DockSettings.Load(Services.DockFile);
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
    public TrayPanel(Func<IReadOnlyList<TrayApp>> read, double scale, int side) : base(PanelName, WidthFor(MostColumns, side), TimeSpan.FromSeconds(1))
    {
        (_read, _scale, _side, IsWatched) = (read, scale, side, true);
        Closed += (_, _) => { IsWatched = false; _clicks.Dispose(); };
        Body.Margin = new(12);
        var title = Text(PanelName);
        (title.FontSize, title.FontWeight, title.Margin, title.TextWrapping) = (13, FontWeight.SemiBold, new(6, 0, 0, 0), TextWrapping.NoWrap);
        _choose = new Button { Content = _chooseText, Classes = { "flat" }, Height = 26, MinWidth = 0, MinHeight = 0, Padding = new(8, 0), CornerRadius = new(ItemCorner) };
        ToolTip.SetTip(_choose, "Qué programas salen aquí");
        _choose.Click += (_, _) => Choose(!_isChoosing);
        (_hint.Margin, _hint.IsVisible) = (new(6, 0), false);
        Body.Children.AddRange([Row(title, _choose), _grid, _hint]);
        Width = WidthFor(Seen(read()).Count, side) + 2 * Shadow;
    }

    private List<TrayApp> Seen(IReadOnlyList<TrayApp> apps) => [.. apps.Where(a => _isChoosing || _settings.ShowsInTray(a.Path))];

    // Mientras se elige salen todos, los quitados apagados, y un clic pone o quita en vez de abrir.
    private void Choose(bool isOn)
    {
        if (Stays) return;
        (_isChoosing, _shown, _chooseText.Text) = (isOn, null, isOn ? "Listo" : "Elegir");
        Avalonia.Automation.AutomationProperties.SetName(_choose, _chooseText.Text);
        Refresh();
    }

    private void Toggle(TrayApp app)
    {
        _settings = DockSettings.Change(Services.DockFile, s => s.ShowInTray(app.Path, !s.ShowsInTray(app.Path)));
        foreach (var button in _grid.Children.OfType<Button>()) if (button.Tag is TrayApp shown) Mark(button, shown);
    }

    private void Mark(Button button, TrayApp app)
    {
        var isIn = _settings.ShowsInTray(app.Path);
        if (button.Content is not Panel { Children: [Image image, Border sign] }) return;
        (image.Opacity, sign.IsVisible) = (isIn || !_isChoosing ? 1 : 0.35, _isChoosing && isIn);
        Avalonia.Automation.AutomationProperties.SetName(button, !_isChoosing ? app.Name : isIn ? $"{app.Name}, se ve" : $"{app.Name}, no se ve");
    }

    // La marca de los que salen, en la esquina del icono.
    private static Border Sign()
    {
        var tick = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M2,6 L5,9 L10,3"), StrokeThickness = 1.6, Width = 12, Height = 12, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        tick.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, tick.GetResourceObservable("PrimaryInk"));
        var sign = new Border { Width = 14, Height = 14, CornerRadius = new(7), Child = tick, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, -5, -5), IsHitTestVisible = false };
        sign.Bind(Border.BackgroundProperty, sign.GetResourceObservable("Accent"));
        return sign;
    }

    private static int Columns(int count) => Math.Clamp(count, 1, MostColumns);
    private static double WidthFor(int count, int side) => 24 + Math.Max(Narrowest, Columns(count) * (side + Air));
    protected override double Widest => WidthFor(MostColumns, DockSettings.LargestTray);

    protected override void Refresh()
    {
        var all = _read();
        var apps = Seen(all);
        if (Stays || _shown is not null && _shown.SequenceEqual(apps.Select(a => a.Path))) return;
        if (all.Count == 0) { Close(); return; }
        _hint.Text = _isChoosing ? "Toca los que quieras ver." : "Los has quitado todos. Toca «Elegir» para volver a verlos.";
        _hint.IsVisible = _isChoosing || apps.Count == 0;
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
        var button = new Button { Content = new Panel { Width = side, Height = side, ClipToBounds = false, Children = { image, Sign() } }, Tag = app, Classes = { "flat" }, Width = _side + Air, Height = _side + Air, MinWidth = 0, Padding = new(0), CornerRadius = new(8), HorizontalContentAlignment = HorizontalAlignment.Center };
        Mark(button, app);
        ToolTip.SetTip(button, app.Name);
        // Encima del icono: abajo no cabe, y si cae debajo del ratón se queda con el clic.
        ToolTip.SetPlacement(button, PlacementMode.Top);
        ToolTip.SetVerticalOffset(button, -4);
        button.Click += (_, _) => { if (_isChoosing) Toggle(app); else _ = PressAsync(app, false); };
        button.PointerReleased += (_, e) => { if (!_isChoosing && e.InitialPressMouseButton == MouseButton.Right) _ = PressAsync(app, true); };
        return button;
    }

    // El de Windows tarda un instante en estar listo: el panel espera quieto y se va cuando ya se ha pulsado.
    private async Task PressAsync(TrayApp app, bool isRight)
    {
        if (Stays) return;
        if (!isRight && TrayApps.IsAxentra(app)) { Close(); Presence.Open(); return; }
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
        if (TrayApps.IsAxentra(app)) { Presence.Open(); return; }
        try { TrayApps.Open(app); }
        catch (Exception e) when (e is IOException or Win32Exception) { Services.Log.Write($"Error al abrir {app.Name} desde la barra: {e.Message}"); }
    });
}

public sealed class LanguagePanel : BarPanel
{
    /// <param name="window">Ventana en la que se estaba escribiendo: el idioma se cambia en ella.</param>
    public LanguagePanel(nint window) : base("Idioma del teclado", 260, TimeSpan.FromMinutes(1))
    {
        var current = InputLanguages.Current(window).Layout;
        var list = new StackPanel { Spacing = 1 };
        foreach (var language in InputLanguages.All())
        {
            var isNow = language.Layout == current;
            var button = LineButton(Row(new FineText { Text = language.Name, FontWeight = isNow ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis }, new FineText { Text = isNow ? "✓" : "" }), language.Name, 34);
            button.Click += (_, _) => { InputLanguages.Use(language, window); Close(); };
            list.Children.Add(button);
        }
        var hint = Small("También con Windows + Espacio.");
        hint.Margin = new(8, 0, 8, 2);
        Body.Margin = new(Around);
        Body.Children.AddRange([Head("Idioma del teclado"), Card(list, 4), hint]);
    }

    protected override void Refresh() { }
}
