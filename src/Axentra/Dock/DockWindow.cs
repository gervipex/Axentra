using Avalonia.Platform.Storage;
using Axentra.Controls;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Un icono del dock con su nombre y el punto de «abierto».</summary>
public sealed class DockIcon : Canvas
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    // Uno por ventana abierta, hasta tres.
    private const int MostDots = 3;
    private readonly Panel _dotRow = new(), _lineRow = new() { IsHitTestVisible = false };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };

    public DockIcon(string key, string title, string? path, Bitmap? image)
    {
        (Key, Title, Path) = (key, title, path);
        _image.Source = image;
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.HighQuality);
        for (var i = 0; i < MostDots; i++)
        {
            var dot = new Ellipse { IsVisible = i == 0 };
            dot.Bind(Shape.FillProperty, dot.GetResourceObservable("Ink"));
            _dots.Children.Add(dot);
        }
        Children.Add(_image);
        _lineRow.Children.Add(_line);
        Children.Add(_lineRow);
        _dotRow.Children.Add(_dots);
        Children.Add(_dotRow);
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public string Key { get; }
    public string Title
    {
        get;
        set => Avalonia.Automation.AutomationProperties.SetName(this, field = value);
    }
    /// <summary>Lo que se abre al pulsarlo; null en los iconos propios del dock.</summary>
    public string? Path { get; }
    public bool IsPinned { get; init; }
    public Action? Custom { get; init; }
    /// <summary>La ventana minimizada que enseña; 0 si es otra cosa.</summary>
    public nint Window { get; init; }
    /// <summary>La carpeta propia que abre.</summary>
    public string? Folder { get; init; }
    /// <summary>Su ventana viene de camino, o acaba de salir: el sitio está guardado y aún no se ve nada.</summary>
    public bool IsAwaited { get; set; }
    /// <summary>Cuántas veces salta, como poco.</summary>
    public int Jumps { get; set; } = 1;
    /// <summary>Lleva puntos cuando está abierto.</summary>
    public bool HasDots { get; set { if (value == field) return; field = value; ShowDot(); } } = true;
    public long BounceStart { get; set; }
    /// <summary>Salta por haberse mandado abrir, en vez de hundirse al apretarlo.</summary>
    public bool Hops { get; set; }
    /// <summary>Se hunde porque una ventana acaba de entrar en él.</summary>
    public bool Gulps { get; set; }
    /// <summary>De 0 a 1, cuánto se levanta con el ratón encima.</summary>
    public Core.Spring Lift { get; } = new();
    /// <summary>Lleva debajo la marca del que se usa en vez de sus puntos.</summary>
    public bool IsMarked { get; set { if (value == field) return; field = value; ShowDot(); } }
    /// <summary>Se ha mandado abrir y su ventana aún no ha salido.</summary>
    public DateTime Opening { get; set; }
    public Bitmap? Image { get => _image.Source as Bitmap; set => _image.Source = value; }
    /// <summary>Centro del icono dentro de la ventana del dock.</summary>
    public double Middle { get; private set; }
    /// <summary>Tamaño con el que se ve ahora.</summary>
    public double Shown { get; private set; }
    public IReadOnlyList<OpenWindow> Windows { get; private set; } = [];

    public void SetWindows(IReadOnlyList<OpenWindow> windows)
    {
        // Cada ventana conserva su sitio aunque cambie cuál está delante; las nuevas van detrás.
        var before = Windows.Select(w => w.Handle).ToList();
        Windows = [.. windows.OrderBy(w => before.IndexOf(w.Handle) is >= 0 and var at ? at : int.MaxValue)];
        if (windows.Count > 0) Opening = default;
        ShowDot();
    }

    /// <summary>El punto sale apagado mientras se abre, para que se vea que el clic ha llegado.</summary>
    public void ShowDot()
    {
        const int longest = 8;
        var isRunning = Windows.Count > 0 || DateTime.UtcNow - Opening < TimeSpan.FromSeconds(longest);
        ShowLine(isRunning);
        _dots.IsVisible = HasDots && !IsMarked && isRunning;
        _dots.Opacity = Windows.Count > 0 ? 1 : 0.4;
        for (var i = 1; i < MostDots; i++) _dots.Children[i].IsVisible = i < Windows.Count && !_isBar;
    }

    // En la barra de cristal, una línea debajo de cada programa abierto, como en la de Windows: larga en el que se usa y corta en los demás.
    private const double LineTall = 3;
    private readonly Border _line = new() { IsVisible = false, IsHitTestVisible = false, Height = LineTall, CornerRadius = new(LineTall / 2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
    private static readonly Avalonia.Animation.Transitions Grows = [new Avalonia.Animation.DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }, new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) }];

    private void ShowLine(bool isRunning)
    {
        // Al cambiar de programa una crece y la otra mengua; al abrir sale ya en su sitio.
        _line.Transitions = _line.IsVisible && Motion.IsEnabled ? Grows : null;
        _line.IsVisible = _isBar && isRunning;
        Recolor();
        _line.Width = LineWidth;
        _line.Opacity = Windows.Count == 0 ? 0.35 : IsMarked ? 1 : 0.6;
    }

    /// <summary>La línea, del color de las letras de la barra.</summary>
    public void Recolor() => _line.Background = Materials.Bars is { IsDark: false } ? DarkLine : Brushes.White;
    private static readonly IBrush DarkLine = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(0xFF15191E);

    private double LineWidth => Math.Max(2 * LineTall, Math.Round(_size * (IsMarked ? 0.72 : 0.27)));

    /// <summary>Lo que hay entre el icono y el borde de la barra: la línea va en medio.</summary>
    public double Under { get; set { if (value == field) return; field = value; PlaceLine(); } }

    private void PlaceLine()
    {
        _line.Transitions = null;
        _line.Width = LineWidth;
        SetTop(_lineRow, _size + Math.Max(1, (Under - LineTall) / 2));
        _lineRow.Width = _size;
    }

    private Viewbox? _drawing;

    /// <summary>Un dibujo del color del tema en lugar de una imagen.</summary>
    public void Draw(BarDrawing drawing, string color)
    {
        Show(null);
        var glyph = new BarGlyph(drawing);
        glyph.Bind(BarGlyph.InkProperty, glyph.GetResourceObservable(color));
        Children.Add(_drawing = new Viewbox { Child = glyph, Width = _size, Height = _size });
    }

    /// <summary>Una imagen en lugar del dibujo.</summary>
    public void Show(Bitmap? image)
    {
        if (_drawing is not null) Children.Remove(_drawing);
        (_drawing, Image) = (null, image);
    }

    /// <summary>Lo que le falta para llegar a su sitio, al ordenarlos o al salir otro a su lado.</summary>
    public double Slip { get; set; }
    /// <summary>De 0 a 1 mientras aparece en el dock.</summary>
    public double Arrival { get; set; } = 1;

    private Border? _count;
    private int _counted;
    /// <summary>Cuándo se han visto sus notificaciones por última vez al usarlo.</summary>
    public DateTime Noticed { get; set; }

    /// <summary>Notificaciones sin ver: un número rojo en la esquina.</summary>
    public int Count
    {
        get => _counted;
        set
        {
            if (value == _counted) return;
            _counted = value;
            Avalonia.Automation.AutomationProperties.SetHelpText(this, value == 0 ? "" : Core.Format.Count(value, "aviso", "avisos"));
            if (_count is null)
            {
                if (value == 0) return;
                _count = new() { Background = new SolidColorBrush(Avalonia.Media.Color.FromRgb(0xE0, 0x2F, 0x3C)), Child = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                Children.Add(_count);
                FitCount();
            }
            const int most = 99;
            ((TextBlock)_count.Child!).Text = value > most ? $"{most}+" : $"{value}";
            _count.IsVisible = value > 0;
        }
    }

    /// <summary>El número sale creciendo.</summary>
    public void PopCount()
    {
        if (!Motion.IsEnabled) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_count is null) return;
            (_count.Transitions, _count.RenderTransform) = (null, Avalonia.Media.Transformation.TransformOperations.Parse("scale(0.1)"));
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _count.Transitions = [new Avalonia.Animation.TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(260), Easing = new Avalonia.Animation.Easings.BackEaseOut() }];
                _count.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)");
            }, Avalonia.Threading.DispatcherPriority.Background);
        });
    }

    private void FitCount()
    {
        if (_count is null) return;
        var tall = Math.Clamp(Math.Round(_size * 0.64), 12, 22);
        (_count.Height, _count.MinWidth, _count.CornerRadius, _count.Padding) = (tall, tall, new(tall / 2), new(tall * 0.26, 0));
        var text = (TextBlock)_count.Child!;
        (text.FontSize, text.LineHeight) = (tall * 0.72, tall);
        SetLeft(_count, _size - tall * 0.58);
        SetTop(_count, -tall * 0.36);
    }

    private double _size;
    private bool _isBar; // en la barra, un punto por programa
    private readonly MatrixTransform _place = new();

    /// <summary>Tamaño en reposo. Solo cambia al elegir otro tamaño de dock.</summary>
    public void Resize(double size, bool isBar, DockSide side = DockSide.Bottom)
    {
        if (_isBar != isBar) { _isBar = isBar; ShowDot(); }
        if (size == _size) return;
        _size = size;
        RenderTransformOrigin = RelativePoint.TopLeft;
        RenderTransform = _place;
        (Width, Height) = (size, size + 9);
        (_image.Width, _image.Height) = (size, size);
        PlaceLine();
        if (_drawing is not null) (_drawing.Width, _drawing.Height) = (size, size);
        // Debajo de los iconos pequeños no cabe un punto entero.
        foreach (var dot in _dots.Children) (dot.Width, dot.Height) = size <= 20 ? (5, 3) : (5, 5);
        _dots.Spacing = isBar || size <= 20 ? 2 : 3;
        // Mide lo mismo que el icono, y los puntos quedan en el centro.
        _dotRow.Width = size;
        SetTop(_dotRow, size + 3);
        if (side != DockSide.Bottom)
        {
            // A un lado, los puntos van entre el icono y el borde de la pantalla.
            (_dots.Orientation, _dots.VerticalAlignment) = (Orientation.Vertical, VerticalAlignment.Center);
            (_dotRow.Width, _dotRow.Height) = (5, size);
            SetLeft(_dotRow, side == DockSide.Left ? -8 : size + 3);
            SetTop(_dotRow, 0);
        }
        FitCount();
    }

    // Al moverse solo cambia la transformación: colocarlo de nuevo en cada fotograma lo ajustaría a píxeles enteros y temblaría.
    public void Place(double along, double down, double size, DockFrame frame)
    {
        var at = frame.Place(along, down, size, size);
        (Middle, Shown, _place.Matrix) = (along + size / 2, size, Matrix.CreateScale(size / _size, size / _size) * Matrix.CreateTranslation(at.X, at.Y));
    }
}

public sealed class DockWindow : Window
{
    private const double LargestInset = 12, LabelSpace = 44, Separator = 1;
    private DockSettings _settings;
    /// <summary>Hueco bajo el dock. La barra de cristal llega hasta el borde.</summary>
    private double Edge => _settings.IsBar ? 0 : _settings.ShownEdge;

    // Todo se calcula como si estuviera abajo; a un lado, se gira al ponerlo.
    private DockSide Side => _settings.Side;
    private bool IsUpright => Side != DockSide.Bottom;
    private DockFrame Frame => new(Side, _tall);
    /// <summary>Lo largo que puede ser.</summary>
    private double Length => IsUpright ? Height : Width;
    private Point Flat(Point at) => Frame.Flat(at.X, at.Y) is var (along, down) ? new(along, down) : at;
    private Point Pointer(PointerEventArgs e) => Flat(e.GetPosition(this));

    // La ventana entera, en píxeles de la pantalla.
    private ScreenRect _zone;

    /// <summary>Un trozo del dock, en píxeles de la pantalla.</summary>
    private ScreenRect OnScreen(double along, double down, double wide, double tall)
    {
        var (x, y, w, h) = Frame.Place(along, down, wide, tall);
        int At(int start, double value) => start + (int)Math.Round(value * _screen.Scale);
        return new() { Left = At(_zone.Left, x), Right = At(_zone.Left, x + w), Top = At(_zone.Top, y), Bottom = At(_zone.Top, y + h) };
    }

    private void Put(Control part, double along, double down, double wide, double tall)
    {
        var (x, y, w, h) = Frame.Place(along, down, wide, tall);
        (part.Width, part.Height) = (w, h);
        Canvas.SetLeft(part, x);
        Canvas.SetTop(part, y);
    }

    /// <summary>El tamaño con el que caben todos; a un lado hay menos sitio.</summary>
    private double IconGoal => _settings.IsBar ? BarRow.Size(_icons.Count + Starts.Count, _settings.ShownIcon, BarSide, _room.Left, _room.Right) : DockFrame.Fit(_settings.ShownIcon, Length - 24, Row().Count(c => c is DockIcon), 0.19 * _settings.SpaceScale, _zoom);

    // Lo largo que se ve el cristal.
    private double _span;

    /// <summary>Hay que traer una ventana minimizada que sale de ahí, en píxeles de la pantalla.</summary>
    public Action<nint, ScreenRect, DockSide>? Restoring { get; set; }

    private nint _front;
    /// <summary>La ventana que se está usando: su programa lleva un cristal más claro debajo en la barra.</summary>
    public nint Front
    {
        set
        {
            // Al abrir un menú o un panel de Axentra se sigue usando el mismo programa.
            if (value == _front || OpenWindows.ProcessOf(value) == Environment.ProcessId) return;
            _front = value;
            if (_settings.IsBar) Arrange();
        }
    }

    /// <summary>La rueda, y el clic en ella donde no hay un programa: cambian el volumen.</summary>
    public Action<double>? Wheeled { get; set; }
    public Action? WheelPressed { get; set; }
    // La marca del programa que se usa, que resbala de uno a otro.
    private double MarkWidth => _settings.IsBar ? 5 : 18;
    private double MarkHeight => _settings.IsBar && _settings.ShownIcon > 20 ? 5 : 3;
    private readonly Border _mark = new() { CornerRadius = new(2.5), IsVisible = false, IsHitTestVisible = false, Child = new SoftShadow { Radius = 1.5, Look = new(0, 6, 0, Avalonia.Media.Color.Parse("#80FFFFFF")) } };
    private readonly Core.Spring _markSlip = new(); // lo que le falta para estar debajo de su icono
    private double _markSeen;
    private DockIcon? _marked;
    private readonly Canvas _canvas = new();
    private readonly LiquidGlass _back = new() { Reflects = true, FollowsWallpaper = true, SeesThrough = true, Strength = 0.2, Surface = Surface.Bar };
    private readonly SoftShadow _shade = new();
    // Una entre lo fijado y lo que solo está abierto, y otra antes de los accesos rápidos.
    private readonly Border _split = new() { Width = Separator }, _line = new() { Width = Separator };
    private readonly Border _label = new() { CornerRadius = new(14), Padding = new(0, 5), BorderThickness = new(1), ClipToBounds = true, IsVisible = false, IsHitTestVisible = false };
    private readonly FineText _labelText = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = LongestName - 30 };
    private const double LongestName = 340, LabelTall = 30;
    private readonly List<DockIcon> _icons = [];
    private readonly DockIcon _launchpad, _downloads, _documents, _trash, _search, _mission;
    private double _zoom, _size;
    private double _pointer, _aim, _amount, _goal;
    private bool _isLow, _isCalled, _isDown, _isSliding;
    private int _slides;
    // El nombre del icono: si toca que esté, cuánto se ve, y dónde está y dónde tiene que quedar.
    private bool _isNamed;
    private double _named, _nameAt, _nameGoal, _wide, _wideGoal;
    private bool _animating, _menuOpen;
    private DockIcon? _pressed;
    private (int, int, int, int, int) _clipped;
    private TimeSpan? _frame;
    private bool? _trashFull;
    private DateTime _trashRead, _pinsRead;
    private nint _handle;

    private readonly Core.Monitor _screen;
    private ScreenRect ScreenArea => _screen.Area;

    public DockWindow(DockSettings settings, Core.Monitor screen, Action openApps, Action search, Action openMission)
    {
        (_settings, _screen) = (settings, screen);
        _size = settings.ShownIcon;
        Position = new PixelPoint(ScreenArea.Left, ScreenArea.Top); // así nace con la escala de su pantalla
        Title = "Dock de Axentra";
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = false; // redondear cada icono por su lado los hace temblar
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        ReadLook();
        _label.Bind(Border.BorderBrushProperty, this.GetResourceObservable("GlassEdge"));
        foreach (var line in new[] { _split, _line }) line.Bind(Border.BackgroundProperty, this.GetResourceObservable("Off"));
        _label.Bind(Border.BackgroundProperty, this.GetResourceObservable("DockBg"));
        _labelText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Ink"));
        _label.Child = _labelText;
        _canvas.Children.AddRange([_shade, _back, _split, _line, _label]);
        Content = _canvas;

        var isBar = settings.IsBar;
        _launchpad = new DockIcon("launchpad", "Todas las apps", null, isBar ? null : Artwork.Launchpad()) { Custom = openApps };
        _search = new DockIcon("search", "Buscador", null, isBar ? null : Artwork.Spotlight()) { Custom = search };
        _mission = new DockIcon("mission", "Ventanas y escritorios", null, isBar ? null : Artwork.Mission()) { Custom = openMission };
        _downloads = new DockIcon("downloads", "Descargas", null, null) { Custom = () => OpenPlace("shell:Downloads") };
        _documents = new DockIcon("documents", "Documentos", null, null) { Custom = () => OpenPlace("shell:Personal") };
        _trash = new DockIcon("trash", "Papelera", null, null) { Custom = () => OpenPlace("shell:RecycleBinFolder") };
        foreach (var icon in isBar ? new[] { _launchpad, _search, _mission } : [_launchpad, _search, _mission, _downloads, _documents, _trash]) Attach(icon);
        _back.IsVisible = _shade.IsVisible = !isBar; // la barra pone el cristal
        DrawPlaces();
        LoadFolders();
        _canvas.Children.Add(_mark);
        _mark.Bind(Border.BackgroundProperty, this.GetResourceObservable("Ink"));

        PointerMoved += (_, e) => { if (!Drag(Pointer(e), e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)) Point(Pointer(e)); };
        PointerCaptureLost += (_, _) => Drop();
        PointerEntered += (_, e) => Point(Pointer(e));
        PointerWheelChanged += (_, e) => Wheeled?.Invoke(e.Delta.Y);
        PointerExited += (_, _) => { if (!_menuOpen) Leave(); };
        // Los clics se atienden aquí y no en cada icono: así también valen en el hueco que lo rodea y en el borde de la pantalla.
        PointerPressed += (_, e) => PressDown(IconAt(Pointer(e)), e.GetCurrentPoint(this).Properties.IsLeftButtonPressed, Pointer(e));
        DragDrop.SetAllowDrop(this, !isBar);
        AddHandler(DragDrop.DragEnterEvent, (_, e) => _incoming = [.. (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()]);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = Receive(Flat(e.GetPosition(this))));
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => EndIncoming());
        AddHandler(DragDrop.DropEvent, (_, e) => Take(Flat(e.GetPosition(this))));
        PointerReleased += (_, e) => { if (!Drop()) Release(IconAt(Pointer(e)), e.InitialPressMouseButton, e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.Timestamp); };
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        FitHeight();
        _handle = TryGetPlatformHandle()!.Handle;
        OpenWindows.MakePanel(_handle);
        ReserveSpace();
        OpenWindows.ListenLikeTaskbar(_handle);
        Win32Properties.AddWndProcHookCallback(this, (nint _, uint message, nint w, nint l, ref bool _) => { if (OpenWindows.AsksForAttention(message, w, l) is not 0 and var asking) Attend(asking); return 0; });
        Backdrop.Changed += FitColors;
        GlassReflection.Changed += FitColors;
        FitColors();
        FitLow();
        Arrange();
    }

    private double _tall;

    /// <summary>Alto de la ventana: el dock, el icono ampliado y su nombre. Va a saltos y no se encoge, para que no parpadee al mover una opción.</summary>
    private void FitHeight()
    {
        const double step = 64, jump = 26, least = 192;
        var icon = _settings.ShownIcon;
        var needed = Math.Max(icon * _zoom, icon + jump) + (IsUpright ? LongestName + 20 : LabelSpace) + 2 * (LargestInset + _settings.ShownAir) + Edge;
        var tall = Math.Max(_tall, Math.Max(least, Math.Ceiling(needed / step) * step));
        var zone = DockFrame.Strip(Side, ScreenArea, (int)Math.Round(tall * _screen.Scale), IsUpright && _settings.TopBar ? (int)Math.Round(_settings.TopTall * _screen.Scale) : 0);
        if (_tall == tall && zone.Equals(_zone)) return;
        (_tall, _zone, _clipped) = (tall, zone, default);
        (Width, Height) = IsUpright ? (tall, zone.Height / _screen.Scale) : (zone.Width / _screen.Scale, tall);
        Position = new PixelPoint(zone.Left, zone.Top);
    }

    private IDisposable[] _bonds = [];

    // Con un color elegido hace falta algo más de tinte, como en la barra de arriba.
    private void Color()
    {
        const double least = 0.55;
        var strength = 1 - Math.Clamp(_settings.DockClear, 0, 100) / 100.0;
        _back.Strength = _settings.DockColor == DockSettings.FromWallpaper ? strength : least + (1 - least) * strength;
        foreach (var bond in _bonds) bond.Dispose();
        _bonds = [];
        if (_settings.DockColor == DockSettings.Accent && Application.Current!.TryGetResource("Accent", Avalonia.Styling.ThemeVariant.Light, out var found) && found is ISolidColorBrush accent) (_back.Tint, _back.Plain) = (accent.Color, accent);
        else _bonds = [_back.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("DockBg")), _back.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"))];
    }

    private void FitColors()
    {
        if (Materials.Variant(Surface.Bar) is { } chosen)
        {
            RequestedThemeVariant = chosen;
            return;
        }
        if (!_settings.IsBar && _settings.DockColor != DockSettings.FromWallpaper)
        {
            RequestedThemeVariant = _settings.DockColor == DockSettings.Light ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark;
            return;
        }
        if (_settings.IsBar)
        {
            RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; // sus letras son siempre claras
            return;
        }
        if (IsUpright)
        {
            var at = OnScreen(Length / 4, _tall - Edge - BarHeight, Length / 2, BarHeight);
            RequestedThemeVariant = Backdrop.VariantFor(new(at.Left, at.Top, at.Width, at.Height), ScreenBounds);
            return;
        }
        var tall = (int)Math.Round(BarHeight * _screen.Scale);
        var width = (ScreenArea.Right - ScreenArea.Left) / 2;
        RequestedThemeVariant = Backdrop.VariantFor(new(ScreenArea.Left + width / 2, ScreenArea.Bottom - tall, width, tall), new(ScreenArea.Left, ScreenArea.Top, ScreenArea.Width, ScreenArea.Height));
    }

    public void ReserveSpace()
    {
        Taskbar.Release(_handle);
        var taken = (int)Math.Round(TakenHeight * _screen.Scale);
        if (_settings.StepsAside || _settings.IsBar) return;
        if (Side == DockSide.Left) Taskbar.Reserve(_handle, Taskbar.Left, ScreenArea with { Right = ScreenArea.Left + taken });
        else if (Side == DockSide.Right) Taskbar.Reserve(_handle, Taskbar.Right, ScreenArea with { Left = ScreenArea.Right - taken });
        else Taskbar.Reserve(_handle, Taskbar.Bottom, ScreenArea with { Top = ScreenArea.Bottom - taken });
    }

    /// <summary>Hay una ventana maximizada: según lo elegido, el dock se baja y sale al llevar el ratón al borde.</summary>
    public bool IsLow
    {
        get => _isLow;
        set
        {
            _isUnderWindow = value;
            FitLow();
        }
    }

    private bool _isUnderWindow;

    private void FitLow()
    {
        var low = _settings.StepsAside && (_isUnderWindow || !_settings.IsBar && _settings.DockHiding == DockSettings.Always);
        if (low == _isLow) return;
        (_isLow, _isCalled) = (low, false);
        Animate();
    }

    /// <summary>La barra de cristal escondida ha salido, o se ha vuelto a ir: los iconos van con ella.</summary>
    public bool IsCalled
    {
        set
        {
            if (value == _isCalled) return;
            _isCalled = value;
            if (!value) (_goal, _amount) = (0, 0);
            Animate();
        }
    }

    /// <summary>Tiene algo abierto o a medias, y no se puede ir.</summary>
    public bool IsHeld => _menuOpen || _windows is not null || _isDragging;

    /// <summary>Sin el lanzador, sus botones abren el menú Inicio y el buscador de Windows.</summary>
    public bool HasLauncher
    {
        set => _launchpad.Title = value ? "Todas las apps" : "Menú Inicio";
    }

    /// <summary>Lo que ocupa abajo; nada si está a un lado.</summary>
    public double SpaceBelow => Side == DockSide.Bottom ? TakenHeight : 0;

    /// <summary>El lanzador ocupa la pantalla: el dock se baja del todo, y no sale al llevar el ratón al borde.</summary>
    public bool IsAway
    {
        get => _isAway;
        set
        {
            if (value == _isAway) return;
            _isAway = value;
            if (value) Leave();
            else Animate();
        }
    }

    private bool _isAway;

    // Lo mueve el hilo que dibuja; aquí solo se sabe si va o viene.
    private async void Slide()
    {
        var isDown = _isAway || _isLow && !_isCalled && !_menuOpen;
        if (isDown == _isDown || _handle == 0) return;
        (_isDown, _isSliding) = (isDown, true);
        var turn = ++_slides;
        Hide(isDown);
        await Task.Delay(Glide.TimeFor(isDown) / Speed + TimeSpan.FromMilliseconds(isDown ? 40 : 0));
        if (turn != _slides) return;
        _isSliding = false;
        Arrange();
    }

    private double Speed => _settings.SpeedScale;

    // Se va por su borde.
    private void Hide(bool isDown)
    {
        var far = isDown ? TakenHeight + ShadowReach : 0;
        Glide.Move(_canvas, Side switch { DockSide.Left => -far, DockSide.Right => far, _ => 0 }, IsUpright ? 0 : far, isDown, Speed);
    }

    private void ReadLook()
    {
        _zoom = _settings.Zoom && Motion.IsEnabled ? _settings.ZoomScale : 1;
        _shade.Look = Materials.Bars is { } material ? new(3, 12, 1, Avalonia.Media.Color.FromArgb((byte)Math.Round(material.Shade * 2.55), 0, 0, 0)) : _settings.DockShadow switch { DockSettings.StrongShadow => new(3, 12, 1, Avalonia.Media.Color.FromArgb(0x73, 0, 0, 0)), DockSettings.SoftShadow => new(1, 7, 0, Avalonia.Media.Color.FromArgb(0x4D, 0, 0, 0)), _ => default };
        (_back.HasOwnBlur, _back.Frosts) = (_settings.DockBlur != DockSettings.NormalBlur, _settings.DockBlur > DockSettings.NormalBlur);
        Color();
        _back.InvalidateVisual();
    }

    /// <summary>Lo que sobresale la sombra.</summary>
    private double ShadowReach => _settings.IsBar ? 0 : Materials.Bars is { } material ? material.Shade > 0 ? 13 : 0 : _settings.DockShadow switch { DockSettings.StrongShadow => 13, DockSettings.SoftShadow => 7, _ => 0 };

    /// <summary>Cambia las opciones con el dock a la vista; el tamaño llega poco a poco.</summary>
    public void Apply(DockSettings settings)
    {
        var (tall, stepped) = (TakenHeight, _settings.StepsAside);
        var redraws = settings.MacIcons != _settings.MacIcons;
        if (redraws)
        {
            // Se vuelven a crear con la otra forma.
            foreach (var icon in _icons) _canvas.Children.Remove(icon);
            _icons.Clear();
        }
        _settings = settings;
        foreach (var icon in _icons.Concat([_launchpad, _downloads, _documents, _trash, _search, _mission]).Concat(_minis).Concat(_folders)) { (icon.HasDots, _) = (settings.HasDots, Fit(icon)); icon.Recolor(); }
        ReadLook();
        LoadFolders();
        if (redraws) DrawPlaces();
        if (!Motion.IsEnabled) _size = IconGoal;
        if (_handle != 0)
        {
            FitHeight();
            if (tall != TakenHeight || stepped != settings.StepsAside) ReserveSpace();
            FitColors();
            FitLow();
        }
        if (_isDown) Hide(true);
        Arrange();
        Animate();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        Backdrop.Changed -= FitColors;
        GlassReflection.Changed -= FitColors;
        if (!_settings.IsBar) GlassReflection.Forget(ScreenBounds, false);
        _windows?.Close();
        Taskbar.Release(_handle);
        base.OnClosing(e);
    }

    // Un dock pequeño también lleva menos aire.
    private static double InsetFor(double size) => Math.Clamp(size * 0.25, 5, LargestInset);
    private double BarSide => (_settings.BarTall - _settings.ShownIcon) / 2.0;
    private double Inset => _settings.IsBar ? (_settings.BarTall - _size) / 2 : InsetFor(_size) + _settings.ShownAir;
    private double Gap => _settings.IsBar ? BarGap : Math.Clamp(Math.Clamp(_size * 0.19, 4, 9) * _settings.SpaceScale, 1, Math.Max(1, MostGap));
    // Con muchas apps se juntan antes de salirse de la pantalla.
    private double MostGap => Length is > 0 ? (Length - 2 * Inset - 24 - (_icons.Count + Quick.Count() + Starts.Count) * _size) / (_icons.Count + Quick.Count() + Starts.Count + 1) : double.MaxValue;
    // Se juntan si no caben entre el tiempo y los botones de la derecha.
    private double BarGap => BarRow.Gap(_icons.Count + Starts.Count, _size, BarSide, _room.Left, _room.Right, Math.Round(_settings.BarTall * 0.31));

    private (double Left, double Right) _room = (0, double.PositiveInfinity);
    /// <summary>Sitio que deja la barra de cristal para los iconos, desde el borde de la pantalla.</summary>
    public (double Left, double Right) Room
    {
        set
        {
            const double same = 5; // la hora no mide igual en cada minuto: los iconos no se mueven por eso
            if (Math.Abs(value.Left - _room.Left) < same && Math.Abs(value.Right - _room.Right) < same) return;
            _room = value;
            Arrange();
        }
    }

    /// <summary>Centro de la fila de iconos dentro de la ventana, que va de lado a lado.</summary>
    private double Middle
    {
        get
        {
            if (!_settings.IsBar) return Length / 2;
            var count = _icons.Count + Starts.Count;
            return _settings.BarAtLeft ? 6 + BarRow.Half(count, _size, Gap, BarSide) : BarRow.Middle(count, _size, Gap, BarSide, _room.Left, _room.Right, Width / 2);
        }
    }
    private double Reach => Math.Max(50, _size * 1.9);
    private double BarHeight => _size + 2 * Inset;

    /// <summary>Alto de pantalla que ocupa en reposo.</summary>
    public double TakenHeight => _settings.IsBar ? _settings.BarTall : _settings.ShownIcon + 2 * (InsetFor(_settings.ShownIcon) + _settings.ShownAir) + Edge + Math.Min(Edge, 6);

    /// <summary>Los iconos no se esconden detrás de la barra de cristal, que es otra ventana y pasa delante al abrir un panel.</summary>
    public void StayAbove(TopBarWindow bar) => OpenWindows.KeepAbove(_handle, bar.TryGetPlatformHandle()!.Handle);

    public void Raise() => OpenWindows.Raise(_handle);

    private PixelRect ScreenBounds => new(ScreenArea.Left, ScreenArea.Top, ScreenArea.Width, ScreenArea.Height);

    /// <summary>El cristal del dock refleja la ventana que llega hasta él; en la barra de cristal lo hace ella.</summary>
    public void LookBeside()
    {
        if (_settings.IsBar || IsUpright || _handle == 0 || !IsVisible || _isDown || _isSliding || _amount != 0) return;
        GlassReflection.Look(ScreenBounds, false, (int)Math.Round((Edge + BarHeight) * _screen.Scale), (int)Math.Round((ShadowReach + 1) * _screen.Scale));
    }

    /// <summary>La barra de Windows, que no se ve, se queda con sus clics.</summary>
    public bool IsCovered
    {
        get
        {
            if (_handle == 0 || !IsVisible || _isDown || _isSliding || _span <= 0) return false;
            return OpenWindows.IsUnderTaskbar(OnScreen(Middle - _span / 2, _tall - TakenHeight, _span, TakenHeight));
        }
    }

    public void SetVisible(bool visible)
    {
        IsVisible = visible;
        if (!visible) return;
        // Lo que se movía al esconderlo ha podido quedarse a medias.
        _animating = false;
        _clipped = default;
        Leave();
        Arrange();
        Animate();
    }

    public void Refresh(IReadOnlyList<OpenWindow> windows, IReadOnlyDictionary<string, int> counts)
    {
        if (_isDragging) return; // se están ordenando
        var written = File.GetLastWriteTimeUtc(Services.DockFile);
        if (written != _pinsRead) (_pinsRead, _settings.Pinned) = (written, DockSettings.Load(Services.DockFile).Pinned);
        var wanted = new List<(string Key, string Title, string Path, string? Store, bool Pinned)>();
        foreach (var pin in _settings.Pinned ?? [])
        {
            if (Gone.Contains(pin)) continue;
            var target = Targets.TryGetValue(pin, out var known) ? known : Targets[pin] = DockApps.KeyOf(ShellLink.Read(pin));
            if (wanted.All(w => !w.Key.Equals(target, StringComparison.OrdinalIgnoreCase))) wanted.Add((target, PinName(pin), pin, null, true));
        }
        var pins = wanted.Select(w => w.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = windows.GroupBy(w => DockApps.KeyOf(w, pins), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var (key, list) in groups)
            if (wanted.All(w => !w.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
                wanted.Add(WebApp(list[0]) is { } web ? (key, PinName(web), web, null, false) : ((key, TitleOf(list[0]), list[0].Path, list[0].StoreFolder, false)));
        var recent = Recents.Note([.. wanted.Where(w => !w.Pinned).Select(w => new RecentApp(w.Key, w.Title, w.Path, w.Store))], pins);
        if (_settings.ShowsRecent) wanted.AddRange(RecentApps.Shown(recent, wanted.Select(w => w.Key).ToHashSet(StringComparer.OrdinalIgnoreCase)).Select(r => (r.Key, r.Store is { } store && PackageFamily.Of(store) is { } family && StoreNames.FirstOrDefault(n => PackageFamily.Of(n.Key) == family).Value is { } name ? name : r.Title, r.Path, r.Store, false)));

        // Windows las da por orden de uso: cada una se queda donde está, y las nuevas van al final.
        var places = _icons.Select((icon, i) => (icon.Key, i)).DistinctBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(p => p.Key, p => p.i, StringComparer.OrdinalIgnoreCase);
        wanted = [.. wanted.Where(w => w.Pinned), .. wanted.Where(w => !w.Pinned).OrderBy(w => places.GetValueOrDefault(w.Key, int.MaxValue))];

        var changed = _icons.Count != wanted.Count || _icons.Where((icon, i) => icon.Key != wanted[i].Key || icon.IsPinned != wanted[i].Pinned).Any();
        if (changed)
        {
            var before = Motion.IsEnabled && _icons.Count > 0 && _amount == 0 && _handle != 0 ? Row().OfType<DockIcon>().ToDictionary(i => i, i => i.Middle) : null;
            var width = _span;
            var old = _icons.ToDictionary(i => (i.Key, i.IsPinned));
            _icons.Clear();
            foreach (var w in wanted)
            {
                if (!old.Remove((w.Key, w.Pinned), out var icon))
                {
                    icon = new DockIcon(w.Key, w.Title, w.Path, Picture(w.Path, w.Store, _settings.MacIcons)) { IsPinned = w.Pinned };
                    Attach(icon);
                }
                _icons.Add(icon);
            }
            foreach (var gone in old.Values) _canvas.Children.Remove(gone);
            if (before is not null) MakeRoom(before, width);
        }
        foreach (var icon in _icons) icon.SetWindows(groups.GetValueOrDefault(icon.Key) ?? []);
        ShowMinimized(windows);
        ShowCounts(counts);
        RefreshTrash();
        if (changed) Arrange();
    }

    // Lo suyo ya se ha visto.
    private static void Notice(DockIcon icon)
    {
        (icon.Noticed, icon.Count) = (DateTime.UtcNow, 0);
        _ = Task.Run(() => NoticeBoard.MarkOpened(icon.Key));
    }

    private void ShowCounts(IReadOnlyDictionary<string, int> counts)
    {
        var shows = _settings.IsBar && _settings.BarCounts;
        var changed = false;
        var front = shows && counts.Count > 0 ? OpenWindows.Foreground : 0;
        foreach (var icon in _icons)
        {
            var count = shows ? counts.GetValueOrDefault(icon.Key.ToLowerInvariant()) : 0;
            // Al usar el programa ya se han visto.
            if (count > 0 && icon.Windows.Any(w => w.Handle == front))
            {
                count = 0;
                Notice(icon);
            }
            else if (DateTime.UtcNow - icon.Noticed < TimeSpan.FromSeconds(3)) count = 0; // la cuenta se lee cada segundo: puede ser la de antes
            changed |= icon.Count != count;
            if (count > icon.Count && _hasCounted) icon.PopCount();
            icon.Count = count;
        }
        _hasCounted |= shows;
        if (changed) Arrange();
    }

    private bool _hasCounted; // los que ya había al abrir no son nuevos

    // Lo que falta por ensanchar o encoger el cristal.
    private double _stretch;

    /// <summary>Al entrar o salir un icono, los demás se corren hasta su sitio nuevo en vez de saltar.</summary>
    private void MakeRoom(Dictionary<DockIcon, double> before, double width)
    {
        var (row, rest) = (Row(), RestPlaces());
        for (var i = 0; i < row.Count; i++)
        {
            if (row[i] is not DockIcon icon) continue;
            if (before.TryGetValue(icon, out var old)) icon.Slip = old - Middle - rest[i].Center;
            else icon.Arrival = 0;
        }
        _stretch = width - (rest.Sum(p => p.Size) + Gap * (rest.Length - 1) + 2 * Inset);
        Run();
    }

    /// <summary>Apps desinstaladas. No se borran de lo guardado: si solo se estaban actualizando, vuelven a su sitio.</summary>
    public static IReadOnlySet<string> Gone { get; set; } = new HashSet<string>();
    /// <summary>Pone los nombres y los iconos de la tienda que al abrir aún no se sabían.</summary>
    public void Rename()
    {
        foreach (var icon in _icons.Where(i => i.Path is { } path && StoreNames.ContainsKey(path)).ToList())
        {
            _canvas.Children.Remove(icon);
            _icons.Remove(icon);
        }
    }

    private static readonly Dictionary<string, string> Targets = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Nombre de cada app de la tienda por su ruta.</summary>
    public static IReadOnlyDictionary<string, string> StoreNames { get; set; } = new Dictionary<string, string>();

    // Una página instalada como app se abre con su acceso del menú Inicio: el programa a secas abriría el navegador.
    private static readonly Dictionary<string, string?> WebApps = new(StringComparer.OrdinalIgnoreCase);
    private static string? WebApp(OpenWindow window)
    {
        if (window.AppId is not { } id || !DockApps.IsWebApp(id)) return null;
        return WebApps.TryGetValue(id, out var known) ? known : WebApps[id] = Core.Launcher.StartMenu().FirstOrDefault(i => id.Equals(ShellLink.Read(i.Path).AppId, StringComparison.OrdinalIgnoreCase))?.Path;
    }

    // Las de la tienda no se abren por su archivo, que Windows protege, sino por su identificador.
    private static string Openable(DockIcon icon) => icon.Path is { } path && !path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal) && PackageFamily.Of(path) is { } family
        ? StoreNames.Keys.FirstOrDefault(p => PackageFamily.Of(p) == family) ?? path : icon.Path!;

    private static string PinName(string pin) => StoreNames.TryGetValue(pin, out var name) ? name
        : pin.StartsWith(StoreApps.Prefix, StringComparison.Ordinal) ? pin[StoreApps.Prefix.Length..].Split('_')[0].Split('.')[^1]
        : Core.Launcher.FromPath(pin).Name is "explorer" ? "Explorador de archivos" : Core.Launcher.FromPath(pin).Name;

    private static string TitleOf(OpenWindow window) => window.StoreFolder is not null || !File.Exists(window.Path) ? window.Title
        : FileVersionInfo.GetVersionInfo(window.Path).FileDescription is { Length: > 0 } name ? WindowsNames.Translate(name, window.Path) : window.Title;

    private static Bitmap? Picture(string path, string? store, bool likeMac)
    {
        const int size = 160; // el icono más grande, ampliado
        if (store is not null && StoreNames.Keys.FirstOrDefault(p => PackageFamily.Of(p) == PackageFamily.Of(store)) is { } id) (path, store) = (id, null);
        if (likeMac && store is null)
        {
            if (WindowsArt.For(path, size) is { } own) return own;
            var icon = path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal) ? IconReader.ForShellItem(path, 256) : IconReader.LargeForPath(path);
            return LazyIcon.MacTile(icon, size) ?? Artwork.Letter(PinName(path));
        }
        if (store is not null && PackageInfo.Read(store, "", "").LogoFile is { } logo)
            try { return new Bitmap(logo); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        if (path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal)) return LazyIcon.Convert(IconReader.ForShellItem(path, 256)) ?? Artwork.Letter(PinName(path));
        return LazyIcon.Convert(IconReader.LargeForPath(path)) ?? Artwork.Letter(Core.Launcher.FromPath(path).Name);
    }

    // Contar la papelera recorre todos los discos: basta con mirarla de vez en cuando.
    private async void RefreshTrash()
    {
        if (_settings.IsBar || !_settings.ShowsTrash) return;
        if (DateTime.UtcNow - _trashRead < TimeSpan.FromSeconds(8)) return;
        _trashRead = DateTime.UtcNow;
        var full = await Task.Run(() => RecycleBin.Query().Items > 0);
        if (full == _trashFull) return;
        _trashFull = full;
        _trash.Image = _settings.MacIcons ? WindowsArt.Trash(full, 160) : LazyIcon.Convert(IconReader.RecycleBin(full)) ?? Artwork.Letter(_trash.Title);
    }

    // Con el nombre que les da Windows se abren donde estén de verdad, también si se han pasado a otro disco o a OneDrive.
    private static void OpenPlace(string place) => Process.Start(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), place)?.Dispose();

    private void DrawPlaces()
    {
        const int size = 160;
        if (_settings.IsBar)
        {
            if (_settings.MacIcons)
            {
                _launchpad.Show(WindowsArt.Start(size));
                _search.Show(WindowsArt.Search(size));
                _mission.Show(WindowsArt.Mission(size));
                return;
            }
            _launchpad.Draw(BarDrawing.Start, "Accent");
            _search.Draw(BarDrawing.Search, "Ink");
            _mission.Draw(BarDrawing.Mission, "Ink");
            return;
        }
        _downloads.Image = _settings.MacIcons ? WindowsArt.Downloads(size) : LazyIcon.Convert(IconReader.ForShellItem("shell:Downloads", size)) ?? WindowsArt.Downloads(size);
        _documents.Image = _settings.MacIcons ? WindowsArt.Documents(size) : LazyIcon.Convert(IconReader.ForShellItem("shell:Personal", size)) ?? WindowsArt.Documents(size);
        (_trashFull, _trashRead) = (null, default);
    }

    private void Attach(DockIcon icon)
    {
        Fit(icon);
        icon.HasDots = _settings.HasDots;
        _canvas.Children.Insert(_canvas.Children.IndexOf(_line) + 1, icon);
    }

    private bool Fit(DockIcon icon)
    {
        icon.Resize(_settings.ShownIcon, _settings.IsBar, Side);
        return true;
    }

    /// <summary>El icono que se resalta con el ratón ahí, que es el que recibe el clic.</summary>
    private DockIcon? IconAt(Point position)
    {
        if (_isAway || _isDown || !IsOver(position)) return null;
        return Row().OfType<DockIcon>().Where(i => Math.Abs(position.X - i.Middle) <= (i.Shown + Gap) / 2 + 0.5).MinBy(i => Math.Abs(position.X - i.Middle));
    }

    /// <summary>Encima de los iconos o en su borde. La ventana es más grande, para el aumento y los nombres.</summary>
    private bool IsOver(Point position)
    {
        var (half, tall) = _settings.IsBar ? (_span / 2 + 1, _size * (1 + (_zoom - 1) * _amount) + 2 * Inset) : (_span / 2 + 20, _size * _zoom + 2 * Inset + Edge);
        return Math.Abs(position.X - Middle) <= half && position.Y >= _tall - tall;
    }

    private DockIcon? _dragged;
    private Point _dragFrom;
    private double _dragAt;
    private bool _isDragging, _isOut;
    private double _dragUp;

    /// <summary>Con el botón apretado y el ratón en movimiento, el icono va detrás y los demás le hacen sitio. Solo los fijados tienen un orden que guardar: uno que solo está abierto se queda fijado si se suelta entre ellos, y uno fijado se quita al sacarlo del dock.</summary>
    private bool Drag(Point position, bool isLeft)
    {
        const double enough = 7; // menos es un clic con la mano temblando
        if (_dragged is not { } icon || !isLeft) return false;
        if (!_isDragging)
        {
            if (Math.Abs(position.X - _dragFrom.X) < enough && _dragFrom.Y - position.Y < enough) return false;
            _isDragging = true;
            (_pressed, _last, _goal) = (null, default, 0);
            CloseWindows();
            icon.BounceStart = 0;
            icon.ZIndex = 1;
            if (_zoom == 1) _amount = 0;
        }
        (_dragAt, _dragUp) = (position.X, position.Y);
        _isOut = icon.IsPinned && position.Y < _tall - TakenHeight - _size * 0.6;
        icon.Opacity = _isOut ? 0.6 : 1;
        if (_isOut || !icon.IsPinned) { Run(); return true; }
        // Pasa por delante de otro al llegar a su centro.
        var (now, step) = (_icons.IndexOf(icon), _size + Gap);
        var pinned = _icons.Count(i => i.IsPinned);
        var first = Middle + RestCenter(0);
        var to = Math.Clamp((int)Math.Round((_dragAt - first) / step), 0, pinned - 1);
        if (to != now)
        {
            foreach (var other in _icons.Skip(Math.Min(now, to)).Take(Math.Abs(now - to) + 1)) if (other != icon) other.Slip += to > now ? step : -step;
            _icons.RemoveAt(now);
            _icons.Insert(to, icon);
        }
        Run();
        return true;
    }

    // Centro de un icono de los que se pueden mover, en reposo y desde el centro del dock.
    private double RestCenter(int index)
    {
        return RestPlaces()[_icons.Count == 0 ? 0 : Row().IndexOf(_icons[index])].Center;
    }

    private (double Center, double Size)[] RestPlaces() => DockLayout.Place(Widths(Row()), Gap, 1, 0, 0);
    private List<double> Widths(List<Control> row) => row.Select(c => c is DockIcon ? _size : Separator).ToList();

    private IEnumerable<DockIcon> Quick
    {
        get
        {
            if (_settings.IsBar) yield break;
            if (_settings.ShowsDownloads) yield return _downloads;
            if (_settings.ShowsDocuments) yield return _documents;
            foreach (var folder in _folders) yield return folder;
            foreach (var mini in _minis) yield return mini;
            if (_settings.ShowsTrash) yield return _trash;
        }
    }

    /// <summary>Los botones de Axentra que van delante de los programas.</summary>
    private List<DockIcon> Starts => [_launchpad, .. _settings.ShowsFinder ? new[] { _search } : [], .. _settings.ShowsMission ? new[] { _mission } : []];
    private bool IsStart(DockIcon icon) => icon == _launchpad || icon == _search || icon == _mission;

    // Tres grupos: lo fijado, lo que solo está abierto y los accesos rápidos.
    private List<Control> Row()
    {
        var starts = Starts;
        if (_settings.IsBar) return [.. starts, .. _icons];
        List<Control> row = [.. starts, .. _icons];
        var pinned = _icons.Count(i => i.IsPinned);
        if (pinned > 0 && pinned < _icons.Count) row.Insert(starts.Count + pinned, _split);
        if (Quick.Any()) row.AddRange([_line, .. Quick]);
        return row;
    }

    /// <summary>Sitio entre los fijados que corresponde a un punto, o -1 si ya no está entre ellos.</summary>
    private int PinSpot(double x)
    {
        var pinned = _icons.Count(i => i.IsPinned);
        var step = _size + Gap;
        var start = Middle + RestPlaces()[Starts.Count - 1].Center + step / 2;
        return x > start + (pinned + 0.5) * step ? -1 : Math.Clamp((int)Math.Round((x - start) / step), 0, pinned);
    }

    /// <summary>Lo fija en ese sitio. Lo que no se ve, como lo de un disco desconectado, no se mueve.</summary>
    private void PinAt(string path, int spot)
    {
        var next = _icons.Where(i => i.IsPinned).ElementAtOrDefault(spot)?.Path;
        Pin(s =>
        {
            if (s.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
            var at = next is null ? -1 : s.FindIndex(p => p.Equals(next, StringComparison.OrdinalIgnoreCase));
            s.Insert(at < 0 ? s.Count : at, path);
        });
        Services.Log.Write($"Fijado en el dock al arrastrarlo: {PinName(path)}");
    }

    // Lo que se arrastra desde otro programa; null si no hay nada.
    private List<string>? _incoming;
    private string? _note;
    private static bool IsApp(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk";

    private DragDropEffects Receive(Point position)
    {
        if (_incoming is not { Count: > 0 } files) return DragDropEffects.None;
        Point(position);
        _aim = position.X - Middle;
        var isTrash = IconAt(position) == _trash;
        var isFolder = !_settings.IsBar && !files.Any(IsApp) && files.Any(Directory.Exists);
        var fits = isTrash || (isFolder || files.Any(IsApp)) && IsOver(position);
        _note = isTrash ? files.Count == 1 ? "Enviar a la Papelera" : $"Enviar {files.Count} elementos a la Papelera" : !fits ? null : isFolder ? "Añadir la carpeta al dock" : _settings.IsBar ? "Añadir a la barra" : "Añadir al dock";
        Animate();
        return isTrash ? DragDropEffects.Move : fits ? DragDropEffects.Link : DragDropEffects.None;
    }

    private void EndIncoming()
    {
        (_incoming, _note) = (null, null);
        Leave();
    }

    private async void Take(Point position)
    {
        var files = _incoming ?? [];
        var (isTrash, spot) = (IconAt(position) == _trash, PinSpot(position.X));
        EndIncoming();
        if (!isTrash)
        {
            foreach (var app in files.Where(IsApp).Reverse()) PinAt(app, spot < 0 ? int.MaxValue : spot);
            if (!_settings.IsBar && !files.Any(IsApp) && files.Where(Directory.Exists).ToList() is { Count: > 0 } folders) ChangeFolders(list => list.AddRange(folders.Except(list, StringComparer.OrdinalIgnoreCase)));
            return;
        }
        files.RemoveAll(f => System.IO.Path.GetDirectoryName(f) is null); // un disco entero no se tira
        if (files.Count == 0) return;
        var done = await Task.Run(() => RecycleBin.Move(files));
        Services.Log.Write(done ? $"Enviado a la papelera desde el dock: {Core.Format.Count(files.Count, "elemento", "elementos")}" : "No todo lo arrastrado ha llegado a la papelera");
        _trashRead = default;
        RefreshTrash();
    }

    /// <summary>Lo suelta donde está. Devuelve false si no se estaba moviendo ninguno.</summary>
    private bool Drop()
    {
        var (icon, moved) = (_dragged, _isDragging);
        var isOut = _isOut;
        (_dragged, _isDragging, _isOut) = (null, false, false);
        if (icon is null || !moved) return false;
        (icon.ZIndex, icon.Opacity) = (0, 1);
        icon.Slip = icon.Middle - Middle - RestCenter(_icons.IndexOf(icon)); // y desde ahí llega a su sitio
        if (isOut || !icon.IsPinned)
        {
            if (isOut)
            {
                Unpin(icon);
                if (icon.Windows.Count == 0)
                {
                    // Se va desde donde se suelta; los demás cierran el hueco.
                    var (before, width) = (Row().OfType<DockIcon>().ToDictionary(i => i, i => i.Middle), _span);
                    _icons.Remove(icon);
                    _canvas.Children.Remove(icon);
                    if (Motion.IsEnabled) MakeRoom(before, width);
                }
            }
            else if (PinSpot(icon.Middle) is >= 0 and var spot) PinAt(Openable(icon), spot);
            Run();
            return true;
        }
        var order = _icons.Where(i => i.IsPinned).Select(i => i.Path!).ToList();
        Pin(s =>
        {
            var next = DockOrder.Apply(s, order);
            s.Clear();
            s.AddRange(next);
        });
        Run();
        return true;
    }

    private void PressDown(DockIcon? icon, bool isLeft, Point at)
    {
        _pressed = icon;
        (_dragged, _dragFrom) = (isLeft && icon is { Custom: null } && (!_settings.IsBar || icon.IsPinned && _icons.Count(i => i.IsPinned) > 1) ? icon : null, at);
        if (icon is null || !isLeft) return;
        if (_settings.IsBar && Motion.IsEnabled) { (icon.BounceStart, icon.Hops) = (Stopwatch.GetTimestamp(), false); Animate(); }
    }

    private void Release(DockIcon? icon, MouseButton button, bool isShifted, ulong at)
    {
        var isSame = icon is not null && icon == _pressed;
        _pressed = null;
        if (isSame) _hushed = icon;
        // Mientras sale la lista de ventanas, Windows puede perder que se ha vuelto a pulsar y avisar solo de que se suelta.
        var isLeft = button == MouseButton.Left && isSame || button == MouseButton.None;
        if (isLeft && icon?.Path is not null && icon == _last.Icon && at - _last.At <= (ulong)(_last.Hidden != 0 ? QuickDoubleClick : DoubleClick))
        {
            var hidden = _last.Hidden;
            _last = default;
            OpenAnother(icon, hidden);
            return;
        }
        if (!isSame) return;
        if (icon!.Path is null && button == MouseButton.Middle) { WheelPressed?.Invoke(); return; }
        // Con Mayús o con el botón central se abre otra ventana, como en la barra de Windows.
        if (icon.Path is not null && (button == MouseButton.Middle || button == MouseButton.Left && isShifted)) Launch(icon);
        else if (button == MouseButton.Left)
        {
            _last = icon.Windows.Count > 0 ? (icon, at, icon.Windows.Count == 1 && IsInFront(icon.Windows[0].Handle) ? icon.Windows[0].Handle : 0) : default;
            Press(icon);
        }
        else if (button == MouseButton.Right) OpenMenu(icon);
    }

    // Si el primer clic la ha escondido, el segundo casi siempre es para que vuelva: solo cuenta como doble si es muy seguido.
    private const int DoubleClick = 500, QuickDoubleClick = 250;

    // Una recién minimizada puede seguir siendo para Windows la que se está usando, hasta que se pulsa en otro sitio.
    private static bool IsInFront(nint window) => window == OpenWindows.Foreground && !OpenWindows.IsMinimized(window);

    private (DockIcon? Icon, ulong At, nint Hidden) _last; // la hora del clic y no la de ahora: sacar la lista puede tardar

    // Doble clic en un programa abierto: otra ventana. El primer clic ya ha escondido la que había o ha sacado la lista: se deshace.
    private void OpenAnother(DockIcon icon, nint hidden)
    {
        _windows?.Close();
        if (hidden != 0) OpenWindows.Activate(hidden);
        Launch(icon);
    }

    private void Press(DockIcon icon)
    {
        // Las ventanas ya estaban a la vista por tener el ratón encima: se quedan.
        if (_windows is { IsQuiet: true } shown)
        {
            if (icon.Windows.Count > 1 && shown.Title == WindowsPanel.TitleFor(icon)) { shown.Hold(); return; }
            shown.Close();
            _closed = default;
        }
        if (icon.Custom is not null) { icon.Custom(); return; }
        if (icon.Windows.Count == 0) { Launch(icon); return; }
        // Con varias ventanas se elige cuál; con una, pulsar otra vez la esconde.
        if (icon.Windows.Count > 1) { ChooseWindow(icon); return; }
        if (IsInFront(icon.Windows[0].Handle)) DockHost.Minimize(icon.Windows[0].Handle);
        else Bring(icon.Windows[0].Handle);
    }

    private WindowsPanel? _windows;
    private (string? Title, DateTime At) _closed;

    private void CloseWindows()
    {
        _windows?.Close();
        _closed = default;
    }

    private DispatcherTimer? _hoverTimer;
    private DockIcon? _hovered, _hushed;
    private DateTime _hoverSince, _hoverSeen;

    // Al dejar el ratón sobre un programa abierto salen sus ventanas, sin pulsar. Se van al apartarlo.
    // Abrir las miniaturas de una app cuesta varios fotogramas: con el ratón de paso, los iconos se movían a tirones.
    private static readonly TimeSpan Stillness = TimeSpan.FromMilliseconds(140);
    private DateTime _lastMove;

    private void WatchHover()
    {
        if (_hoverTimer is null)
        {
            _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
            _hoverTimer.Tick += (_, _) => Hover();
        }
        if (!_hoverTimer.IsEnabled) _hoverTimer.Start();
    }

    private void Hover()
    {
        var (x, y, isPressed) = Core.Monitor.Pointer;
        var icon = IsVisible && !_menuOpen && !_isDragging && !_isAway && _incoming is null ? IconAt(Flat(new((x - _zone.Left) / _screen.Scale, (y - _zone.Top) / _screen.Scale))) : null;
        if (icon != _hushed) _hushed = null; // ya se ha pulsado: no vuelven a salir hasta que se aparta
        if (icon != _hovered) (_hovered, _hoverSince) = (icon, DateTime.UtcNow);
        var quiet = _windows is { IsQuiet: true } ? _windows : null;
        if (quiet is not null)
        {
            if (icon is not null && quiet.Title == WindowsPanel.TitleFor(icon) || quiet.IsUnder(x, y)) _hoverSeen = DateTime.UtcNow;
            else if (DateTime.UtcNow - _hoverSeen > TimeSpan.FromMilliseconds(icon is null ? 300 : 120)) { CloseWindows(); quiet = null; }
        }
        // La primera espera un poco, para no salir al pasar de largo; con una ya fuera, las demás salen enseguida.
        var wait = DateTime.UtcNow - _hoverSeen < TimeSpan.FromMilliseconds(500) ? 60 : 450;
        if (icon is { Windows.Count: > 0, Custom: null } && icon != _hushed && _windows is null && !isPressed && DateTime.UtcNow - _hoverSince > TimeSpan.FromMilliseconds(wait) && DateTime.UtcNow - _lastMove > Stillness && !_animating)
        {
            _hoverSeen = DateTime.UtcNow;
            ChooseWindow(icon, isQuiet: true);
        }
        else if (icon is null && quiet is null) _hoverTimer!.Stop();
    }

    private void ChooseWindow(DockIcon icon, bool isQuiet = false, bool hasPictures = false)
    {
        var panel = new WindowsPanel(icon, _screen.Scale, isList: !_settings.IsBar && !isQuiet && !hasPictures, () => Launch(icon), Bring);
        // Al pulsar el icono el panel pierde el foco y se cierra solo: eso ya es el segundo clic.
        if (_windows?.Title == panel.Title || _closed.Title == panel.Title && DateTime.UtcNow - _closed.At < TimeSpan.FromMilliseconds(400)) { _windows?.Close(); return; }
        _windows?.Close();
        _windows = panel;
        (_label.IsVisible, _named) = (false, 0); // el panel sale en el mismo sitio
        panel.Closed += (_, _) =>
        {
            _closed = (panel.Title, DateTime.UtcNow);
            if (_windows == panel) _windows = null;
            Arrange();
        };
        ShowAbove(panel, icon, isQuiet);
    }

    private void ShowAbove(BarPanel panel, DockIcon icon, bool isQuiet = false)
    {
        if (IsUpright)
        {
            panel.ShowBeside(Side, _zone.Top + (int)Math.Round(icon.Middle * _screen.Scale), PanelTop, ScreenBounds, _screen.Scale, DockSettings.NormalBar, isQuiet);
            return;
        }
        var top = _settings.IsBar ? ScreenArea.Bottom - (int)Math.Round(TakenHeight * _screen.Scale) : PanelTop;
        panel.ShowUnder(ScreenArea.Left + (int)Math.Round(icon.Middle * _screen.Scale), top, new(ScreenArea.Left, ScreenArea.Top, ScreenArea.Width, ScreenArea.Height), _screen.Scale,
            _settings.IsBar ? _settings.BarTall : DockSettings.NormalBar, above: true, isCentered: true, isQuiet);
    }

    // El icono ampliado sobresale del dock: el panel sale por encima de él, y baja hasta el dock cuando se encoge.
    // La sombra del panel ya deja aire debajo.
    private int PanelTop
    {
        get
        {
            var far = (int)Math.Round((Math.Max(TakenHeight, _size * (1 + (_zoom - 1) * _amount) + Inset + Edge) - 6) * _screen.Scale);
            return Side switch { DockSide.Left => ScreenArea.Left + far, DockSide.Right => ScreenArea.Right - far, _ => ScreenArea.Bottom - far };
        }
    }

    private void Launch(DockIcon icon)
    {
        // Un doble clic no la abre dos veces.
        if (icon.Windows.Count == 0 && DateTime.UtcNow - icon.Opening < TimeSpan.FromSeconds(1.5)) return;
        if (icon.Windows.Count == 0) { icon.Opening = DateTime.UtcNow; icon.ShowDot(); }
        // Su ventana puede ser de otro programa, como la de Terminal: al abrirlo desde aquí también cuenta.
        if (icon.Count > 0) Notice(icon);
        if (Motion.IsEnabled) { (icon.BounceStart, icon.Hops, icon.Jumps) = (Stopwatch.GetTimestamp(), true, 1); Animate(); }
        var path = Openable(icon);
        _ = Task.Run(() =>
        {
            try { Services.Open(new(icon.Title, path)); }
            catch (Exception e) when (e is FileNotFoundException or System.ComponentModel.Win32Exception) { Services.Log.Write($"Error al abrir {icon.Title} desde el dock: {e.Message}"); }
        });
    }

    private GlassMenu? _menu;

    private void Unpin(DockIcon icon) => Pin(s => s.RemoveAll(p => p.Equals(icon.Path, StringComparison.OrdinalIgnoreCase)));

    // El programa que hay detrás de un acceso directo.
    private static string FileOf(DockIcon icon) => icon.Path!.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && ShellLink.Read(icon.Path).Target is { Length: > 0 } target ? target : icon.Path;

    private async void OpenMenu(DockIcon icon)
    {
        CloseWindows();
        if (icon.Path is null) { OpenPlaceMenu(icon); return; }
        var front = OpenWindows.Foreground;
        // Leer los recientes tarda poco, pero en un disco dormido no se puede hacer esperar al menú.
        var file = FileOf(icon);
        var reading = Task.Run(() => RecentFiles.For(file));
        await Task.WhenAny(reading, Task.Delay(300));
        var recent = reading.IsCompletedSuccessfully ? reading.Result : [];
        var (menu, place) = (new GlassMenu($"Menú de {icon.Title}"), _settings.IsBar ? "la barra" : "el dock");
        menu.Add(Icons.Add, icon.Windows.Count > 0 ? "Abrir otra ventana" : "Abrir", () => Launch(icon));
        if (icon.Windows.Count > 1) menu.Add(Icons.Windows, "Mostrar todas las ventanas", () => ChooseWindow(icon, hasPictures: true));
        if (recent.Count > 0) menu.Add(Icons.Clock, "Documentos recientes", () => ShowRecent(icon, recent));
        if (icon.IsPinned) menu.Add(Icons.Unpin, $"Quitar de{(_settings.IsBar ? " la barra" : "l dock")}", () => Unpin(icon));
        else menu.Add(Icons.Pin, $"Mantener en {place}", () => Pin(s => s.Add(Openable(icon))));
        if (icon is { IsPinned: false, Windows.Count: 0 }) menu.Add(Icons.Unpin, "Quitar de recientes", () => Recents.Forget(icon.Key));
        if (File.Exists(file)) menu.Add(Icons.Folder, "Abrir su carpeta", () => Shell.ShowInExplorer(file));
        if (File.Exists(file)) menu.Add(Icons.Info, "Propiedades", () => ShowProperties(file));
        if (icon.Windows.Count > 0 && Core.Monitor.All() is { Count: > 1 } screens) menu.Add(Icons.OtherScreen, "Pasar a la otra pantalla", () => MoveToOther((icon.Windows.FirstOrDefault(w => w.Handle == front) ?? icon.Windows[0]).Handle, screens));
        if (icon.Windows.Count > 0) menu.Add(Icons.Close, icon.Windows.Count == 1 ? "Cerrar" : "Cerrar todas las ventanas", () => { foreach (var w in icon.Windows) OpenWindows.Close(w.Handle); }, isLast: true);
        ShowMenu(menu, icon);
    }

    private void ShowRecent(DockIcon icon, IReadOnlyList<(string Name, string Path)> files)
    {
        var menu = new GlassMenu($"Documentos recientes de {icon.Title}");
        foreach (var (name, path) in files)
            menu.Add(Icons.List, name, () =>
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { Services.Log.Write($"Error al abrir un documento reciente: {e.Message}"); }
            });
        ShowMenu(menu, icon);
    }

    // La ventana la lleva el hilo que la pide, y tiene que ser uno de los que usan ventanas.
    private static void ShowProperties(string path)
    {
        if (!OpenWindows.ShowProperties(path)) Services.Log.Write($"Windows no ha abierto las propiedades de {System.IO.Path.GetFileName(path)}");
    }

    // El lanzador, las carpetas y la papelera.
    private async void OpenPlaceMenu(DockIcon icon)
    {
        var menu = new GlassMenu($"Menú de {icon.Title}");
        if (icon.Window != 0)
        {
            menu.Add(Icons.Windows, "Restaurar", icon.Custom!);
            menu.Add(Icons.Close, "Cerrar", () => OpenWindows.Close(icon.Window), isLast: true);
            ShowMenu(menu, icon);
            return;
        }
        if (icon.Folder is { } folder)
        {
            menu.Add(Icons.Folder, "Abrir", icon.Custom!);
            menu.Add(Icons.Unpin, "Quitar del dock", () => ChangeFolders(list => list.RemoveAll(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase))));
            menu.Add(Icons.Info, "Propiedades", () => ShowProperties(folder), isLast: true);
            ShowMenu(menu, icon);
            return;
        }
        menu.Add(icon == _launchpad ? Icons.Grid : icon == _search ? Icons.Search : icon == _mission ? Icons.Windows : icon == _trash ? Icons.Trash : Icons.Folder, IsStart(icon) ? icon.Title : "Abrir", icon.Custom!);
        if (icon == _search || icon == _mission) menu.Add(Icons.Unpin, _settings.IsBar ? "Quitar de la barra" : "Quitar del dock", () => Hide(icon));
        if (IsStart(icon)) menu.Add(Icons.Gear, _settings.IsBar ? "Ajustes de la barra" : "Ajustes del dock", () => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--page apariencia") { UseShellExecute = false })?.Dispose());
        else menu.Add(Icons.Unpin, "Quitar del dock", () => Hide(icon));
        if (icon == _trash && await Task.Run(RecycleBin.Query) is { Items: > 0 } held) menu.Add(Icons.Trash, "Vaciar la Papelera", () => AskToEmpty(held.Items, held.Bytes), isLast: true);
        ShowMenu(menu, icon);
    }

    // Las ventanas minimizadas y las carpetas propias, a la derecha.
    private readonly List<DockIcon> _minis = [], _folders = [];
    private static readonly Dictionary<nint, Bitmap> Photos = [];

    /// <summary>Cambia lo que hay en la fila, y los demás se corren hasta su sitio nuevo.</summary>
    private void Rearrange(Action change)
    {
        var before = Motion.IsEnabled && _handle != 0 && IsVisible && _amount == 0 ? Row().OfType<DockIcon>().ToDictionary(i => i, i => i.Middle) : null;
        var width = _span;
        change();
        if (before is not null) MakeRoom(before, width);
        Arrange();
    }

    private void ShowMinimized(IReadOnlyList<OpenWindow> windows)
    {
        var held = _settings.KeepsMinimized ? windows.Where(w => OpenWindows.IsMinimized(w.Handle)).ToList() : [];
        var gone = _minis.Where(m => held.All(w => w.Handle != m.Window) && !m.IsAwaited).ToList();
        var added = held.Where(w => _minis.All(m => m.Window != w.Handle)).ToList();
        foreach (var mini in _minis) if (held.FirstOrDefault(w => w.Handle == mini.Window) is { } window && window.Title != mini.Title) mini.Title = window.Title;
        if (gone.Count + added.Count == 0) return;
        Rearrange(() =>
        {
            foreach (var mini in gone) RemoveMini(mini);
            foreach (var window in added) AddMini(window);
        });
    }

    private void RemoveMini(DockIcon mini)
    {
        _minis.Remove(mini);
        _canvas.Children.Remove(mini);
        if (!OpenWindows.IsThere(mini.Window)) Photos.Remove(mini.Window);
    }

    private DockIcon AddMini(OpenWindow window)
    {
        var mini = new DockIcon($"mini:{window.Handle}", window.Title, null, Artwork.Mini(Photos.GetValueOrDefault(window.Handle), AppPicture(window))) { Window = window.Handle, Custom = () => Bring(window.Handle) };
        Attach(mini);
        _minis.Add(mini);
        return mini;
    }

    private Bitmap? AppPicture(OpenWindow window) => _icons.FirstOrDefault(i => i.Windows.Any(w => w.Handle == window.Handle))?.Image ?? Picture(window.Path, window.StoreFolder, _settings.MacIcons);

    /// <summary>Guarda sitio para una ventana que se acaba de minimizar. Devuelve dónde, en píxeles de la pantalla.</summary>
    public ScreenRect? Await(OpenWindow window)
    {
        // Apartada por una maximizada también vale: al irse esa ventana, vuelve a su sitio.
        if (_handle == 0 || !IsVisible || _isAway) return null;
        if (!_settings.KeepsMinimized) return IconOf(_entering = window.Handle) is { } own ? SpotOf(own) : null;
        if (_minis.FirstOrDefault(m => m.Window == window.Handle) is not { } mini)
        {
            mini = null!;
            Rearrange(() => (mini = AddMini(window)).IsAwaited = true);
        }
        mini.IsAwaited = true;
        Arrange();
        return SpotOf(mini);
    }

    private nint _entering;
    private DockIcon? IconOf(nint window) => _icons.FirstOrDefault(i => i.Windows.Any(w => w.Handle == window));

    /// <summary>Ya ha llegado, o no va a llegar.</summary>
    public void Land(nint window)
    {
        if (_minis.FirstOrDefault(m => m.Window == window) is not { } mini)
        {
            // Entra en el icono de su programa, que se hunde un poco al recibirla.
            if (_entering == window && Motion.IsEnabled && IconOf(window) is { } own && OpenWindows.IsMinimized(window)) { (own.BounceStart, own.Hops, own.Gulps) = (Stopwatch.GetTimestamp(), false, true); Animate(); }
            if (_entering == window) _entering = 0;
            return;
        }
        (mini.IsAwaited, mini.Arrival) = (false, 1);
        // Si ha vuelto a su sitio, el hueco se cierra sin que llegue a verse otra vez.
        if (!OpenWindows.IsMinimized(window)) Rearrange(() => RemoveMini(mini));
        else Arrange();
    }

    /// <summary>La foto que se ve en su icono.</summary>
    public void SetPhoto(OpenWindow window, Bitmap photo)
    {
        Photos[window.Handle] = photo;
        if (_minis.FirstOrDefault(m => m.Window == window.Handle) is { } mini) mini.Image = Artwork.Mini(photo, AppPicture(window));
    }

    // En reposo: mientras los demás se corren, el suyo ya no se mueve.
    private ScreenRect SpotOf(DockIcon icon)
    {
        var center = Middle + RestPlaces()[Row().IndexOf(icon)].Center;
        var tall = icon.Window != 0 ? Artwork.MiniTall : 1;
        // La foto es apaisada: ocupa la franja del centro del icono.
        var spot = OnScreen(center - _size / 2, _tall - Edge - Inset - _size, _size, _size);
        var spare = (int)Math.Round(spot.Height * (1 - tall) / 2);
        return spot with { Top = spot.Top + spare, Bottom = spot.Bottom - spare };
    }

    /// <summary>La trae con su animación, si su sitio está en este.</summary>
    public bool TryBring(nint window)
    {
        if (_handle == 0 || !IsVisible || (_minis.FirstOrDefault(m => m.Window == window) ?? IconOf(window)) is null) return false;
        Bring(window);
        return true;
    }

    /// <summary>Pone delante una ventana; si estaba minimizada, sale de su sitio en el dock.</summary>
    private void Bring(nint window)
    {
        if (Restoring is { } restoring && !_isDown && (_minis.FirstOrDefault(m => m.Window == window) ?? IconOf(window)) is { } from && OpenWindows.IsMinimized(window)) restoring(window, SpotOf(from), Side);
        else OpenWindows.Activate(window);
    }

    /// <summary>Mientras vuelve, su icono ya no se ve.</summary>
    public void Leave(nint window)
    {
        foreach (var mini in _minis.Where(m => m.Window == window)) mini.IsAwaited = true;
        Arrange();
    }

    // Un programa pide que se le mire, como cuando su botón parpadea en la barra de Windows.
    private readonly Dictionary<nint, DateTime> _attended = [];

    private void Attend(nint window)
    {
        if (!Motion.IsEnabled || _settings.Silent || DockHost.IsPlaying || !IsVisible || window == OpenWindows.Foreground) return;
        // Avisa con cada parpadeo: basta con saltar una vez.
        if (_attended.TryGetValue(window, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(12)) { _attended[window] = DateTime.UtcNow; return; }
        if (_icons.FirstOrDefault(i => i.Windows.Any(w => w.Handle == window)) is not { } icon) return;
        if (_attended.Count > 50) _attended.Clear();
        _attended[window] = DateTime.UtcNow;
        (icon.BounceStart, icon.Hops, icon.Jumps) = (Stopwatch.GetTimestamp(), true, 3);
        Animate();
    }

    private void LoadFolders()
    {
        if (_settings.IsBar) return;
        var wanted = _settings.Folders.Where(Directory.Exists).ToList();
        if (_folders.Select(f => f.Folder).SequenceEqual(wanted)) return;
        foreach (var old in _folders) _canvas.Children.Remove(old);
        _folders.Clear();
        foreach (var path in wanted)
        {
            var icon = new DockIcon($"folder:{path}", System.IO.Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : path, null, LazyIcon.Convert(IconReader.ForShellItem(path, 160)) ?? WindowsArt.Documents(160)) { Folder = path, Custom = () => OpenPlace($"\"{path}\"") };
            Attach(icon);
            _folders.Add(icon);
        }
    }

    private static void ChangeFolders(Action<List<string>> change)
    {
        DockSettings.Change(Services.DockFile, s => change(s.Folders));
        _ = DockControl.ApplyAsync(); // en todas las pantallas
    }

    private void Hide(DockIcon icon)
    {
        DockSettings.Change(Services.DockFile, s =>
        {
            if (icon == _downloads) s.ShowsDownloads = false;
            else if (icon == _documents) s.ShowsDocuments = false;
            else if (icon == _search) s.ShowsFinder = false;
            else if (icon == _mission) s.ShowsMission = false;
            else s.ShowsTrash = false;
        });
        _ = DockControl.ApplyAsync(); // en todas las pantallas
    }

    private void AskToEmpty(long items, long bytes)
    {
        var menu = new GlassMenu("Vaciar la Papelera");
        menu.Ask("¿Vaciar la Papelera?", $"{Core.Format.Count((int)Math.Min(items, int.MaxValue), "elemento", "elementos")}, {Core.Format.Bytes(bytes)}. Se borra para siempre.");
        menu.Add(Icons.Undo, "Cancelar", () => { });
        menu.Add(Icons.Trash, "Vaciar", async () =>
        {
            await Task.Run(RecycleBin.Empty);
            Services.Log.Write("Papelera vaciada desde el dock");
            _trashRead = default;
            RefreshTrash();
        }, isLast: true);
        ShowMenu(menu, _trash);
    }

    private void ShowMenu(GlassMenu menu, DockIcon icon)
    {
        _menu?.Close();
        _menu = menu;
        menu.Closed += (_, _) =>
        {
            if (_menu != menu) return;
            (_menu, _menuOpen) = (null, false);
            Leave();
        };
        _menuOpen = true;
        (_label.IsVisible, _named) = (false, 0); // saldría debajo del menú
        ShowAbove(menu, icon);
    }

    /// <summary>El programa del dock al que pertenece una ventana. Sin nombre si no está fijado.</summary>
    public (string? Name, IReadOnlyList<OpenWindow> Windows, Action OpenAnother, Bitmap? Icon)? AppOf(nint window) =>
        _icons.FirstOrDefault(i => i.Windows.Any(w => w.Handle == window)) is { } icon ? (icon.IsPinned ? icon.Title : null, icon.Windows, () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Launch(icon)), icon.Image) : null;

    // Con tres pantallas va pasando por todas.
    public static void MoveToOther(nint window, IReadOnlyList<Core.Monitor> screens) => Task.Run(() =>
    {
        if (OpenWindows.AreaOf(window) is not { } area) return;
        if (OpenWindows.IsMinimized(window)) { OpenWindows.Activate(window); Thread.Sleep(250); area = OpenWindows.AreaOf(window) ?? area; }
        var from = screens.FirstOrDefault(s => s.Holds(area)) ?? screens[0];
        OpenWindows.MoveTo(window, from, screens[(screens.ToList().IndexOf(from) + 1) % screens.Count]);
        OpenWindows.Activate(window);
    });

    /// <summary>Las ventanas del dock vuelven a leer lo que hay fijado.</summary>
    public static void AddPin(string path) => DockSettings.Change(Services.DockFile, s =>
    {
        s.Pinned ??= [];
        if (!s.Pinned.Contains(path, StringComparer.OrdinalIgnoreCase)) s.Pinned.Add(path);
    });

    /// <summary>La misma app puede estar puesta con otro acceso directo que se llama igual.</summary>
    public static bool HasPin(string path) => DockSettings.Load(Services.DockFile).Pinned?.Exists(p => AppUse.KeyOf(p) == AppUse.KeyOf(path)) == true;

    public static void RemovePin(string path) => DockSettings.Change(Services.DockFile, s => s.Pinned?.RemoveAll(p => AppUse.KeyOf(p) == AppUse.KeyOf(path)));

    private void Pin(Action<List<string>> change) =>
        _settings.Pinned = DockSettings.Change(Services.DockFile, s => change(s.Pinned ??= [])).Pinned;

    private void Point(Point position)
    {
        if (_isAway) return;
        if (_isLow && !_isCalled)
        {
            if (_settings.IsBar) return; // la saca la barra
            _isCalled = true;
            Animate();
        }
        // Al lado de los iconos el ratón ya es de la barra o de la ventana de detrás.
        else if ((!_isLow || _settings.IsBar) && !_menuOpen && !IsOver(position)) { if (_goal != 0) Leave(); return; }
        if (Math.Abs(_aim - (position.X - Middle)) > 1) _lastMove = DateTime.UtcNow;
        _aim = position.X - Middle;
        WatchHover();
        if (_amount < 0.05) _pointer = _aim;
        _goal = 1;
        if (_zoom == 1) _amount = 1;
        Animate();
    }

    private void Leave()
    {
        (_goal, _isCalled) = (0, _isCalled && _settings.IsBar);
        if (_zoom == 1) _amount = 0;
        Animate();
    }

    /// <summary>
    /// Vuelve a su tamaño si el ratón ya no está encima. Al abrirse otra ventana delante, como la del lanzador, Windows no siempre avisa de que ha salido,
    /// y el dock se quedaría agrandado.
    /// </summary>
    public void Settle()
    {
        if (_goal == 0 || _menuOpen) return;
        var (x, y, _) = Core.Monitor.Pointer;
        var half = _span / 2 + 20;
        var tall = _size * _zoom + 2 * Inset + Edge;
        var over = OnScreen(Middle - half, _tall - tall, 2 * half, tall);
        if (x < over.Left || x > over.Right || y < over.Top || y >= Math.Min(over.Bottom, ScreenArea.Bottom)) Leave();
    }

    private const double LiftBy = 3;

    private void Animate()
    {
        Slide();
        Run();
    }

    private void Run()
    {
        if (_animating) return;
        _animating = true;
        _frame = null;
        RequestAnimationFrame(Step);
    }

    private void Step(TimeSpan now)
    {
        _pace.Begin();
        // El reloj es el de los fotogramas: medir aquí daría pasos desiguales.
        var seconds = Math.Clamp((now - (_frame ?? now - TimeSpan.FromMilliseconds(16))).TotalSeconds, 0, 0.05) * Speed;
        _frame = now;
        var goal = IconGoal;
        // El ratón avisa a saltos; el dock lo sigue con suavidad.
        _pointer += (_aim - _pointer) * (1 - Math.Exp(-seconds * 26));
        if (Math.Abs(_aim - _pointer) < 0.1) _pointer = _aim;
        _amount += (_goal - _amount) * (1 - Math.Exp(-seconds * 15));
        if (Math.Abs(_goal - _amount) < 0.004) _amount = _goal;
        _size += (goal - _size) * (1 - Math.Exp(-seconds * 12));
        if (Math.Abs(goal - _size) < 0.1) _size = goal;
        var settle = Math.Exp(-seconds * 22);
        _markSlip.Step(seconds, 0.2);
        foreach (var icon in Row().OfType<DockIcon>())
        {
            icon.Slip *= settle;
            if (Math.Abs(icon.Slip) < 0.2) icon.Slip = 0;
            icon.Arrival = 1 - (1 - icon.Arrival) * settle;
            if (icon.Arrival > 0.995) icon.Arrival = 1;
            icon.Lift.Step(seconds, 0.01);
        }
        _stretch *= settle;
        if (Math.Abs(_stretch) < 0.2) _stretch = 0;
        const double fade = 0.12;
        _named = Math.Clamp(_named + (_isNamed ? seconds : -seconds) / fade, 0, 1);
        var near = 1 - Math.Exp(-seconds * 24);
        (_nameAt, _wide) = (_nameAt + (_nameGoal - _nameAt) * near, _wide + (_wideGoal - _wide) * near);
        if (Math.Abs(_nameGoal - _nameAt) < 0.2 && Math.Abs(_wideGoal - _wide) < 0.4) (_nameAt, _wide) = (_nameGoal, _wideGoal);
        Arrange();
        _animating = _named != (_isNamed ? 1 : 0) || _isNamed && (_nameAt != _nameGoal || _wide != _wideGoal) || _amount != _goal || _goal == 1 && _pointer != _aim || _size != goal || IsSettling;
        _pace.End();
        if (_animating) { RequestAnimationFrame(Step); return; }
        _pace.Pause();
        if (_amount == 0 && _pace.Finish() is { } paced) Services.Log.Write(paced);
    }

    private readonly Pace _pace = new("dock");

    /// <summary>Se está pintando un movimiento.</summary>
    public bool IsMoving => _animating;

    // Algún icono salta, se corre o está apareciendo.
    private bool IsSettling => _stretch != 0 || !_markSlip.IsStill || Row().OfType<DockIcon>().Any(i => i.BounceStart != 0 || i.Slip != 0 || i.Arrival < 1 || !i.Lift.IsStill);

    private string? _measured;
    private double _textWide;

    private void Arrange()
    {
        if (_handle == 0) return;
        var row = Row();
        var goal = IconGoal;
        if (_size != goal) { if (Motion.IsEnabled) Run(); else _size = goal; }
        foreach (var part in new Control[] { _split, _line, _downloads, _documents, _trash }) part.IsVisible = row.Contains(part);
        var widths = Widths(row);
        var placed = DockLayout.Place(widths, Gap, _zoom, _pointer, _amount, Reach);
        var rest = DockLayout.Place(widths, Gap, 1, 0, 0);
        var (middle, bottom) = (Middle, _tall - Edge - Inset);
        DockIcon? near = null;
        (double Center, double Size) nearAt = default;
        for (var i = 0; i < row.Count; i++)
        {
            var (center, size) = placed[i];
            if (row[i] is DockIcon icon)
            {
                // En reposo caen en píxeles enteros para verse nítidos, y se llega ahí poco a poco.
                var still = middle + rest[i].Center - _size / 2;
                var snap = (Math.Round(still * _screen.Scale) / _screen.Scale - still) * (1 - _amount);
                var pressed = size * Shrink(icon) * (0.4 + 0.6 * icon.Arrival) * (1 + (_zoom == 1 ? 0.12 : 0.04) * icon.Lift.At);
                if (icon != _dragged) icon.Opacity = icon.IsAwaited ? 0 : icon.Arrival;
                var at = icon == _dragged && _isDragging ? Math.Clamp(_dragAt, middle + placed[0].Center, middle + placed[^1].Center) : middle + center + snap + icon.Slip;
                icon.Place(at - pressed / 2, icon == _dragged && _isOut ? Math.Max(34, _dragUp - pressed / 2) : bottom - (size + pressed) / 2 - Bounce(icon) - LiftBy * icon.Lift.At, pressed, Frame);
                if (_goal == 1 && Math.Abs(_aim - center) <= (size + Gap) / 2) (near, nearAt) = (icon, placed[i]);
            }
            else
            {
                // Va con el icono de su derecha, que es el que se corre.
                Put(row[i], middle + center - size / 2 + (i + 1 < row.Count && row[i + 1] is DockIcon next && next != _dragged ? next.Slip : 0), bottom - _size * 0.9, Separator, _size * 0.8);
            }
        }
        var total = placed.Sum(p => p.Size) + Gap * (placed.Length - 1) + 2 * Inset;
        const double roundest = 79; // de ahí en adelante un dock más alto no se redondea más
        var radius = Math.Min(BarHeight, roundest) * _settings.RoundScale;
        var wide = Math.Max(1, total + _stretch);
        _span = wide;
        (_back.Radius, _shade.Radius) = (radius, radius);
        foreach (var part in new Control[] { _back, _shade }) Put(part, middle - wide / 2, _tall - Edge - BarHeight, wide, BarHeight);

        foreach (var icon in row.OfType<DockIcon>())
        {
            var lift = icon == near && !_isDragging && !_settings.IsBar ? 1 : 0;
            if (!Motion.IsEnabled) icon.Lift.Put(lift);
            else if (icon.Lift.Goal != lift) { icon.Lift.Goal = lift; Run(); }
        }
        var used = _front != 0 ? _icons.FirstOrDefault(i => i.Windows.Any(w => w.Handle == _front)) : null;
        foreach (var icon in _icons) (icon.IsMarked, icon.Under) = (icon == used, Inset);
        if (used is not null)
        {
            // Va pegada a su icono, y al cambiar de uno a otro sale de donde estaba.
            var at = used.Middle - used.Slip;
            if (used != _marked && _marked is not null && _mark.IsVisible && Motion.IsEnabled) { _markSlip.Pull(_markSeen - at - _markSlip.At); Run(); }
            else if (!_mark.IsVisible || !Motion.IsEnabled) _markSlip.Put(0);
            _markSeen = at + _markSlip.At;
            Put(_mark, _markSeen - MarkWidth / 2, bottom + 3, MarkWidth, MarkHeight);
        }
        (_marked, _mark.IsVisible) = (used, used is not null && _settings.HasDots);
        if (!_settings.IsBar) _windows?.Follow(PanelTop);
        // Al arrastrar, dice qué pasará si se suelta ahí.
        var drags = _isDragging && _dragged is { } held && (_isOut || !held.IsPinned && PinSpot(_dragAt) >= 0);
        if (drags) (near, nearAt) = (_dragged, (_dragged!.Middle - middle, _size));
        _isNamed = near is not null && _windows is null && !_menuOpen && (_incoming is null || _note is not null); // las ventanas salen en el mismo sitio
        if (_isNamed)
        {
            _labelText.Text = drags ? _settings.IsBar ? _isOut ? "Quitar de la barra" : "Mantener en la barra" : _isOut ? "Quitar del dock" : "Mantener en el dock" : _note is not null ? _note : near!.Windows.Count > 1 ? $"{near.Title}, {near.Windows.Count} ventanas" : near.Title;
            if (_measured != _labelText.Text)
            {
                _measured = _labelText.Text;
                _labelText.InvalidateMeasure(); // si no, mide todavía el nombre anterior
                _labelText.Measure(Size.Infinity);
                _textWide = Math.Ceiling(_labelText.DesiredSize.Width) + 30;
            }
            (_nameGoal, _wideGoal) = (middle + nearAt.Center, _textWide);
            if (_named == 0 || !Motion.IsEnabled) (_nameAt, _wide) = (_nameGoal, _wideGoal);
        }
        if (!Motion.IsEnabled) _named = _isNamed ? 1 : 0;
        if (_named != (_isNamed ? 1 : 0)) Run();
        _label.IsVisible = _named > 0;
        (_label.Opacity, _label.Width) = (_named, _wide);
        if (IsUpright)
        {
            // Al lado del icono más grande, y siempre derecho para que se lea.
            var far = Edge + Inset + _size * _zoom + 12 - (1 - _named) * 5;
            if (_isDragging && _isOut) far = _tall - _dragUp + _size / 2 + 8;
            far = Math.Min(far, _tall - _wide - 2);
            Canvas.SetLeft(_label, Side == DockSide.Left ? far : _tall - far - _wide);
            Canvas.SetTop(_label, Math.Clamp(_nameAt - LabelTall / 2, 2, Math.Max(2, Length - LabelTall - 2)));
        }
        var nameLeft = Math.Clamp(_nameAt - _wide / 2, 4, Math.Max(4, Length - _wide - 4));
        if (!IsUpright) Canvas.SetLeft(_label, _nameAt == _nameGoal ? Math.Round(nameLeft * _screen.Scale) / _screen.Scale : nameLeft);
        // Siempre a la misma altura, la del icono más grande: así no sube y baja al pasar de uno a otro.
        var nameTop = Math.Round((bottom - _size * _zoom - 40) * _screen.Scale) / _screen.Scale;
        if (_isDragging && _isOut) nameTop = Math.Max(0, _dragUp - _size / 2 - 34);
        if (!IsUpright) Canvas.SetTop(_label, nameTop + (1 - _named) * 5);
        // Abajo del todo solo queda una tira para notar que llega el ratón.
        if (_isDown && !_isSliding)
        {
            var strip = _settings.IsBar ? 0 : 2; // ahí quien mira es la barra
            var (width, height) = ((int)Math.Round(Length * _screen.Scale), (int)Math.Round(_tall * _screen.Scale));
            Clip(new() { Right = width, Top = height - strip, Bottom = height });
            return;
        }
        // En reposo solo ocupa el dock, para no quitar clics a lo que hay detrás.
        var resizing = _size != goal;
        var idle = _amount == 0 && _goal == 0 && !resizing && !_isDragging && !IsSettling;
        var scale = _screen.Scale;
        int Pixels(double value) => (int)Math.Round(value * scale);
        // Cambiar la zona en cada fotograma parpadea: en movimiento es siempre la del dock más ancho posible.
        var widest = Math.Abs(_stretch) + rest.Sum(p => p.Size) + Gap * rest.Length + 2 * Inset + (_zoom - 1) * _size * (2 + Math.Sqrt(Math.PI) * Reach / (_size + Gap)) + LongestName;
        // En la barra, lo de al lado son otros botones: el nombre va aparte y solo se ocupa lo que crece la fila.
        if (_settings.IsBar) widest -= LongestName;
        var isStill = idle || _settings.IsBar && _zoom == 1 && !resizing;
        var side = isStill ? total / 2 + 1 + ShadowReach : resizing ? Length : widest / 2;
        const double overhang = 14; // el número de avisos del último icono sobresale
        var zone = new ScreenRect { Left = Pixels(Math.Max(0, middle - side)), Right = Pixels(Math.Min(Length, middle + side + (isStill && _icons.Count > 0 && _icons[^1].Count > 0 ? overhang : 0))), Top = isStill ? Pixels(_tall - Edge - BarHeight - 1 - ShadowReach) : 0, Bottom = Pixels(_tall) };
        // Con un nombre a la vista el sitio es siempre el mismo, de lado a lado de los iconos: recortarlo a la medida de cada nombre lo cortaba a medio dibujar.
        if (IsUpright)
        {
            var reach = Edge + Inset + _size * _zoom + 8;
            Clip(zone, isStill && (_isNamed || _named > 0) ? new ScreenRect { Left = Pixels(Math.Max(0, middle - side - LabelTall)), Right = Pixels(Math.Min(Length, middle + side + LabelTall)), Top = Pixels(Math.Max(0, _tall - reach - LongestName)), Bottom = zone.Top } : null);
            return;
        }
        // En la barra también mientras el icono está ampliado: el nombre del primero y el del último sobresalen de la fila.
        var isNamed = (isStill || _settings.IsBar) && (_isNamed || _named > 0);
        Clip(zone, isNamed ? new ScreenRect { Left = Pixels(Math.Max(0, middle - side - LongestName / 2)), Right = Pixels(Math.Min(Length, middle + side + LongestName / 2)), Top = isStill ? Pixels(nameTop) - 2 : 0, Bottom = Pixels(_tall - Edge - BarHeight - 1 - (isStill ? ShadowReach : 0)) } : null);
    }

    private void Clip(ScreenRect row, ScreenRect? label = null)
    {
        var wanted = (row.Left, row.Right, row.Top, label?.Left ?? 0, label?.Right ?? 0);
        if (wanted == _clipped) return;
        _clipped = wanted;
        var depth = (int)Math.Round(_tall * _screen.Scale);
        OpenWindows.Clip(_handle, Frame.Place(row, depth), label is { } name ? Frame.Place(name, depth) : null);
    }

    /// <summary>En la barra de cristal el icono se hunde al apretar y vuelve enseguida.</summary>
    private double Shrink(DockIcon icon)
    {
        if (!_settings.IsBar && !icon.Gulps || icon.BounceStart == 0 || icon.Hops) return 1;
        var time = Stopwatch.GetElapsedTime(icon.BounceStart).TotalSeconds;
        if (time > 0.32) { (icon.BounceStart, icon.Gulps) = (0, false); return 1; }
        return 1 - 0.24 * Math.Exp(-time * 13) * Math.Cos(time * 20);
    }

    // En el dock, saltos hasta que sale su ventana.
    private double Bounce(DockIcon icon)
    {
        if (!icon.Hops || icon.BounceStart == 0) return 0;
        var time = Stopwatch.GetElapsedTime(icon.BounceStart).TotalSeconds * Speed;
        const double hop = 0.42;
        if (time > 5 * hop || time > icon.Jumps * hop && icon.Windows.Count > 0) { (icon.BounceStart, icon.Hops) = (0, false); return 0; }
        return Arc(time % hop / hop) * Math.Min(22, _size * 0.75);
    }

    // Como algo que se lanza al aire: sale deprisa, frena arriba y cae.
    private static double Arc(double part) => 4 * part * (1 - part);
}
