using Axentra.Controls;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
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
    private readonly Panel _dotRow = new();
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
    public long BounceStart { get; set; }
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
        _dots.IsVisible = Windows.Count > 0 || DateTime.UtcNow - Opening < TimeSpan.FromSeconds(longest);
        _dots.Opacity = Windows.Count > 0 ? 1 : 0.4;
        for (var i = 1; i < MostDots; i++) _dots.Children[i].IsVisible = i < Windows.Count;
    }

    private Viewbox? _drawing;

    /// <summary>Un dibujo del color del tema en lugar de una imagen.</summary>
    public void Draw(BarDrawing drawing, string color)
    {
        var glyph = new BarGlyph(drawing);
        glyph.Bind(BarGlyph.InkProperty, glyph.GetResourceObservable(color));
        Children.Add(_drawing = new Viewbox { Child = glyph });
    }

    /// <summary>Lo que le falta para llegar a su sitio, al ordenarlos.</summary>
    public double Slip { get; set; }

    private double _size;
    private readonly MatrixTransform _place = new();

    /// <summary>Tamaño en reposo. Solo cambia al elegir otro tamaño de dock.</summary>
    public void Resize(double size, bool isBar)
    {
        if (size == _size) return;
        _size = size;
        RenderTransformOrigin = RelativePoint.TopLeft;
        RenderTransform = _place;
        (Width, Height) = (size, size + 9);
        (_image.Width, _image.Height) = (size, size);
        if (_drawing is not null) (_drawing.Width, _drawing.Height) = (size, size);
        // En la barra de cristal solo quedan ocho puntos debajo del icono.
        foreach (var dot in _dots.Children) (dot.Width, dot.Height) = isBar || size <= 20 ? (5, 3) : (5, 5);
        _dots.Spacing = isBar || size <= 20 ? 2 : 3;
        // Mide lo mismo que el icono, y los puntos quedan en el centro.
        _dotRow.Width = size;
        SetTop(_dotRow, size + 3);
    }

    // Al moverse solo cambia la transformación: colocarlo de nuevo en cada fotograma lo ajustaría a píxeles enteros y temblaría.
    public void Place(double x, double y, double size) => (Middle, Shown, _place.Matrix) = (x + size / 2, size, Matrix.CreateScale(size / _size, size / _size) * Matrix.CreateTranslation(x, y));
}

public sealed class DockWindow : Window
{
    private const double LargestZoom = 1.65, LargestInset = 12, LabelSpace = 44, Separator = 1;
    private DockSettings _settings;
    /// <summary>Hueco bajo el dock; la barra de cristal llega al borde.</summary>
    private double Edge => _settings.IsBar ? 0 : 6;
    private readonly Canvas _canvas = new();
    private readonly LiquidGlass _back = new() { FollowsWallpaper = true, SeesThrough = true, Strength = 0.2 };
    private readonly Border _line = new() { Width = Separator };
    private readonly Border _label = new() { CornerRadius = new(14), Padding = new(0, 5), BorderThickness = new(1), ClipToBounds = true, IsVisible = false, IsHitTestVisible = false };
    private readonly FineText _labelText = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = LongestName - 30 };
    private const double LongestName = 340;
    private readonly List<DockIcon> _icons = [];
    private readonly DockIcon _launchpad, _trash, _search;
    private readonly Border _hover = new() { CornerRadius = new(6), Height = 30, IsVisible = false, IsHitTestVisible = false };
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

    public DockWindow(DockSettings settings, Core.Monitor screen, Action openApps, Action search)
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
        _back.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("DockBg"));
        _back.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        _label.Bind(Border.BorderBrushProperty, this.GetResourceObservable("GlassEdge"));
        _line.Bind(Border.BackgroundProperty, this.GetResourceObservable("Off"));
        _label.Bind(Border.BackgroundProperty, this.GetResourceObservable("DockBg"));
        _labelText.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Ink"));
        _label.Child = _labelText;
        _canvas.Children.AddRange([_back, _line, _label]);
        Content = _canvas;

        var isBar = settings.IsBar;
        _launchpad = new DockIcon("launchpad", "Todas las apps", null, isBar ? null : Artwork.Launchpad()) { Custom = openApps };
        _search = new DockIcon("search", "Buscar una app", null, null) { Custom = search };
        if (isBar)
        {
            _launchpad.Draw(BarDrawing.Start, "Accent");
            _search.Draw(BarDrawing.Search, "Ink");
        }
        _trash = new DockIcon("trash", "Papelera", null, null) { Custom = OpenTrash };
        foreach (var icon in isBar ? new[] { _launchpad, _search } : [_launchpad, _trash]) Attach(icon);
        _back.IsVisible = _line.IsVisible = !isBar; // la barra pone el cristal
        _hover.Background = new SolidColorBrush(Colors.White, 0.22); // un brillo sobre el cristal, claro con cualquier tema
        _canvas.Children.Insert(0, _hover);

        PointerMoved += (_, e) => { if (!Drag(e.GetPosition(this), e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)) Point(e.GetPosition(this)); };
        PointerCaptureLost += (_, _) => Drop();
        PointerEntered += (_, e) => Point(e.GetPosition(this));
        PointerExited += (_, _) => { if (!_menuOpen) Leave(); };
        // Los clics se atienden aquí y no en cada icono: así también valen en el hueco que lo rodea y en el borde de la pantalla.
        PointerPressed += (_, e) => PressDown(IconAt(e.GetPosition(this)), e.GetCurrentPoint(this).Properties.IsLeftButtonPressed, e.GetPosition(this).X);
        PointerReleased += (_, e) => { if (!Drop()) Release(IconAt(e.GetPosition(this)), e.InitialPressMouseButton, e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.Timestamp); };
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        var scale = _screen.Scale;
        Width = ScreenArea.Width / scale;
        Height = DockSettings.LargestIcon * LargestZoom + LabelSpace + 2 * LargestInset + Edge;
        var height = (int)Math.Round(Height * scale);
        Position = new PixelPoint(ScreenArea.Left, ScreenArea.Bottom - height);
        _handle = TryGetPlatformHandle()!.Handle;
        OpenWindows.MakePanel(_handle);
        ReserveSpace();
        Backdrop.Changed += FitColors;
        FitColors();
        Arrange();
    }

    private void FitColors()
    {
        var tall = (int)Math.Round(BarHeight * _screen.Scale);
        var width = (ScreenArea.Right - ScreenArea.Left) / 2;
        RequestedThemeVariant = Backdrop.VariantFor(new(ScreenArea.Left + width / 2, ScreenArea.Bottom - tall, width, tall), new(ScreenArea.Left, ScreenArea.Top, ScreenArea.Width, ScreenArea.Height));
    }

    public void ReserveSpace()
    {
        Taskbar.Release(_handle);
        if (!_settings.StepsAside && !_settings.IsBar) Taskbar.Reserve(_handle, Taskbar.Bottom, ScreenArea with { Top = ScreenArea.Bottom - (int)Math.Round(TakenHeight * _screen.Scale) });
    }

    /// <summary>Hay una ventana maximizada: el dock se baja y sale al llevar el ratón al borde.</summary>
    public bool IsLow
    {
        get => _isLow;
        set
        {
            value &= _settings.StepsAside;
            if (value == _isLow) return;
            (_isLow, _isCalled) = (value, false);
            Animate();
        }
    }

    /// <summary>Sin el lanzador, sus botones abren el menú Inicio y el buscador de Windows.</summary>
    public bool HasLauncher
    {
        set => (_launchpad.Title, _search.Title) = value ? ("Todas las apps", "Buscar una app") : ("Menú Inicio", "Buscar en Windows");
    }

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
        Glide.Move(_canvas, isDown ? TakenHeight : 0, isDown);
        await Task.Delay(Glide.TimeFor(isDown) + TimeSpan.FromMilliseconds(isDown ? 40 : 0));
        if (turn != _slides) return;
        _isSliding = false;
        Arrange();
    }


    private void ReadLook()
    {
        _zoom = _settings is { Zoom: true, IsBar: false } && Motion.IsEnabled ? LargestZoom : 1;
        _back.InvalidateVisual();
    }

    /// <summary>Cambia las opciones con el dock a la vista; el tamaño llega poco a poco.</summary>
    public void Apply(DockSettings settings)
    {
        var resized = settings.ShownIcon != _settings.ShownIcon || settings.StepsAside != _settings.StepsAside;
        if (settings.TilesIcons != _settings.TilesIcons)
        {
            // Se vuelven a crear con la otra forma.
            foreach (var icon in _icons) _canvas.Children.Remove(icon);
            _icons.Clear();
        }
        _settings = settings;
        foreach (var icon in _icons.Append(_launchpad).Append(_trash).Append(_search)) icon.Resize(settings.ShownIcon, settings.IsBar);
        ReadLook();
        if (!Motion.IsEnabled) _size = settings.ShownIcon;
        if (resized) ReserveSpace();
        if (settings.IsBar && _handle != 0) FitColors();
        if (_isDown) Glide.Move(_canvas, TakenHeight, true);
        Arrange();
        Animate();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        Backdrop.Changed -= FitColors;
        _windows?.Close();
        Taskbar.Release(_handle);
        base.OnClosing(e);
    }

    // Un dock pequeño también lleva menos aire.
    private static double InsetFor(double size) => Math.Clamp(size * 0.25, 5, LargestInset);
    private double Inset => _settings.IsBar ? (_settings.BarTall - _settings.ShownIcon) / 2.0 : InsetFor(_size);
    private double Gap => _settings.IsBar ? BarGap : Math.Clamp(_size * 0.19, 4, 9);
    // Se juntan si no caben entre el tiempo y los botones de la derecha.
    private double BarGap => Math.Clamp((_room.Right - _room.Left - 2 * Inset) / (_icons.Count + 2) - _size, 3, Math.Round(_settings.BarTall * 0.31));

    private (double Left, double Right) _room = (0, double.PositiveInfinity);
    /// <summary>Sitio que deja la barra de cristal para los iconos, desde el borde de la pantalla.</summary>
    public (double Left, double Right) Room
    {
        set
        {
            if (Math.Abs(value.Left - _room.Left) < 1 && Math.Abs(value.Right - _room.Right) < 1) return;
            _room = value;
            Arrange();
        }
    }

    /// <summary>Centro de la fila de iconos dentro de la ventana, que va de lado a lado.</summary>
    private double Middle
    {
        get
        {
            if (!_settings.IsBar) return Width / 2;
            var half = ((_icons.Count + 2) * _size + (_icons.Count + 1) * Gap + 2 * Inset) / 2;
            return _settings.BarAtLeft ? 6 + half : Math.Max(_room.Left + half, Math.Min(Width / 2, _room.Right - half));
        }
    }
    private double Reach => Math.Max(50, _size * 1.9);
    private double BarHeight => _size + 2 * Inset;

    /// <summary>Alto de pantalla que ocupa en reposo.</summary>
    public double TakenHeight => _settings.IsBar ? _settings.BarTall : _settings.ShownIcon + 2 * InsetFor(_settings.ShownIcon) + 2 * Edge;

    /// <summary>Los iconos no se esconden detrás de la barra de cristal, que es otra ventana y pasa delante al abrir un panel.</summary>
    public void StayAbove(TopBarWindow bar) => OpenWindows.KeepAbove(_handle, bar.TryGetPlatformHandle()!.Handle);

    public void Raise() => OpenWindows.Raise(_handle);

    /// <summary>La barra de Windows, que no se ve, se queda con sus clics.</summary>
    public bool IsCovered
    {
        get
        {
            if (_handle == 0 || !IsVisible || _isDown || _isSliding || _back.Width is not > 0) return false;
            var (middle, half, tall) = (ScreenArea.Left + (int)(Middle * _screen.Scale), (int)(_back.Width / 2 * _screen.Scale), (int)(TakenHeight * _screen.Scale));
            return OpenWindows.IsUnderTaskbar(new() { Left = middle - half, Right = middle + half, Top = ScreenArea.Bottom - tall, Bottom = ScreenArea.Bottom });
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

    public void Refresh(IReadOnlyList<OpenWindow> windows)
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

        var changed = _icons.Count != wanted.Count || _icons.Where((icon, i) => icon.Key != wanted[i].Key || icon.IsPinned != wanted[i].Pinned).Any();
        if (changed)
        {
            var old = _icons.ToDictionary(i => (i.Key, i.IsPinned));
            _icons.Clear();
            foreach (var w in wanted)
            {
                if (!old.Remove((w.Key, w.Pinned), out var icon))
                {
                    icon = new DockIcon(w.Key, w.Title, w.Path, Picture(w.Path, w.Store, _settings.TilesIcons)) { IsPinned = w.Pinned };
                    Attach(icon);
                }
                _icons.Add(icon);
            }
            foreach (var gone in old.Values) _canvas.Children.Remove(gone);
        }
        foreach (var icon in _icons) icon.SetWindows(groups.GetValueOrDefault(icon.Key) ?? []);
        RefreshTrash();
        if (changed) Arrange();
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
        if (_settings.IsBar) return;
        if (DateTime.UtcNow - _trashRead < TimeSpan.FromSeconds(8)) return;
        _trashRead = DateTime.UtcNow;
        var full = await Task.Run(() => RecycleBin.Query().Items > 0);
        if (full == _trashFull) return;
        _trashFull = full;
        _trash.Image = _settings.MacIcons ? WindowsArt.Trash(full, 160) : LazyIcon.Convert(IconReader.RecycleBin(full)) ?? Artwork.Letter(_trash.Title);
    }

    private static void OpenTrash() => Process.Start(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "shell:RecycleBinFolder")?.Dispose();

    private void Attach(DockIcon icon)
    {
        icon.Resize(_settings.ShownIcon, _settings.IsBar);
        _canvas.Children.Insert(_canvas.Children.IndexOf(_line) + 1, icon);
    }

    /// <summary>El icono que se resalta con el ratón ahí, que es el que recibe el clic.</summary>
    private DockIcon? IconAt(Point position)
    {
        if (_isAway || _isDown || !IsOver(position)) return null;
        DockIcon[] shown = _settings.IsBar ? [_launchpad, _search, .. _icons] : [_launchpad, .. _icons, _trash];
        return shown.Where(i => Math.Abs(position.X - i.Middle) <= (i.Shown + Gap) / 2 + 0.5).MinBy(i => Math.Abs(position.X - i.Middle));
    }

    /// <summary>Encima de los iconos o en su borde. La ventana es más grande, para el aumento y los nombres.</summary>
    private bool IsOver(Point position)
    {
        var (half, tall) = _settings.IsBar ? (_back.Width / 2 + 1, _settings.BarTall) : (_back.Width / 2 + 20, _size * _zoom + 2 * Inset + Edge);
        return Math.Abs(position.X - Middle) <= half && position.Y >= Height - tall;
    }

    private DockIcon? _dragged;
    private double _dragFrom, _dragAt;
    private bool _isDragging;

    /// <summary>Con el botón apretado y el ratón en movimiento, el icono va detrás y los demás le hacen sitio. Solo los fijados tienen un orden que guardar.</summary>
    private bool Drag(Point position, bool isLeft)
    {
        const double enough = 7; // menos es un clic con la mano temblando
        if (_dragged is not { } icon || !isLeft) return false;
        if (!_isDragging)
        {
            if (Math.Abs(position.X - _dragFrom) < enough) return false;
            _isDragging = true;
            (_pressed, _last, _goal) = (null, default, 0);
            CloseWindows();
            icon.BounceStart = 0;
            icon.ZIndex = 1;
            if (_zoom == 1) _amount = 0;
        }
        _dragAt = position.X;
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
        var widths = Row().Select(c => c == _line ? Separator : _size).ToList();
        return DockLayout.Place(widths, Gap, 1, 0, 0)[index + (_settings.IsBar ? 2 : 1)].Center;
    }

    private List<Control> Row() => _settings.IsBar ? [_launchpad, _search, .. _icons] : [_launchpad, .. _icons, _line, _trash];

    /// <summary>Lo suelta donde está. Devuelve false si no se estaba moviendo ninguno.</summary>
    private bool Drop()
    {
        var (icon, moved) = (_dragged, _isDragging);
        (_dragged, _isDragging) = (null, false);
        if (icon is null || !moved) return false;
        icon.ZIndex = 0;
        icon.Slip = icon.Middle - Middle - RestCenter(_icons.IndexOf(icon)); // y desde ahí llega a su sitio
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

    private void PressDown(DockIcon? icon, bool isLeft, double x)
    {
        _pressed = icon;
        (_dragged, _dragFrom) = (isLeft && icon is { IsPinned: true } && _icons.Count(i => i.IsPinned) > 1 ? icon : null, x);
        if (icon is null || !isLeft) return;
        if (_settings.IsBar && Motion.IsEnabled) { icon.BounceStart = Stopwatch.GetTimestamp(); Animate(); }
    }

    private void Release(DockIcon? icon, MouseButton button, bool isShifted, ulong at)
    {
        var isSame = icon is not null && icon == _pressed;
        _pressed = null;
        if (isSame) _hushed = icon;
        // Mientras sale la lista de ventanas, Windows puede perder que se ha vuelto a pulsar y avisar solo de que se suelta.
        var isLeft = button == MouseButton.Left && isSame || button == MouseButton.None;
        if (isLeft && icon?.Path is not null && icon == _last.Icon && at - _last.At <= DoubleClick)
        {
            var hidden = _last.Hidden;
            _last = default;
            OpenAnother(icon, hidden);
            return;
        }
        if (!isSame) return;
        // Con Mayús o con el botón central se abre otra ventana, como en la barra de Windows.
        if (icon!.Path is not null && (button == MouseButton.Middle || button == MouseButton.Left && isShifted)) Launch(icon);
        else if (button == MouseButton.Left)
        {
            _last = icon.Windows.Count > 0 ? (icon, at, icon.Windows.Count == 1 && icon.Windows[0].Handle == OpenWindows.Foreground ? icon.Windows[0].Handle : 0) : default;
            Press(icon);
        }
        else if (button == MouseButton.Right) OpenMenu(icon!);
    }

    private const int DoubleClick = 500;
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
        if (icon.Windows[0].Handle == OpenWindows.Foreground) OpenWindows.Minimize(icon.Windows[0].Handle);
        else OpenWindows.Activate(icon.Windows[0].Handle);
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
        var icon = IsVisible && !_menuOpen && !_isDragging && !_isAway ? IconAt(new((x - ScreenArea.Left) / _screen.Scale, Height - (ScreenArea.Bottom - y) / _screen.Scale)) : null;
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
        if (icon is { Windows.Count: > 0, Custom: null } && icon != _hushed && _windows is null && !isPressed && DateTime.UtcNow - _hoverSince > TimeSpan.FromMilliseconds(wait))
        {
            _hoverSeen = DateTime.UtcNow;
            ChooseWindow(icon, isQuiet: true);
        }
        else if (icon is null && quiet is null) _hoverTimer!.Stop();
    }

    private void ChooseWindow(DockIcon icon, bool isQuiet = false)
    {
        var panel = new WindowsPanel(icon, _screen.Scale, isList: !_settings.IsBar && !isQuiet, () => Launch(icon));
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
        const int roomy = 42; // con el dock sale a tamaño completo
        var top = _settings.IsBar ? ScreenArea.Bottom - (int)Math.Round(TakenHeight * _screen.Scale) : PanelTop;
        panel.ShowUnder(ScreenArea.Left + (int)Math.Round(icon.Middle * _screen.Scale), top, new(ScreenArea.Left, ScreenArea.Top, ScreenArea.Width, ScreenArea.Height), _screen.Scale,
            _settings.IsBar ? _settings.BarTall : roomy, isCentered: true, isQuiet);
    }

    // El icono ampliado sobresale del dock: el panel sale por encima de él, y baja hasta el dock cuando se encoge.
    // La sombra del panel ya deja aire debajo.
    private int PanelTop => ScreenArea.Bottom - (int)Math.Round((Math.Max(TakenHeight, _size * (1 + (_zoom - 1) * _amount) + Inset + Edge) - 6) * _screen.Scale);

    private void Launch(DockIcon icon)
    {
        // Un doble clic no la abre dos veces.
        if (icon.Windows.Count == 0 && DateTime.UtcNow - icon.Opening < TimeSpan.FromSeconds(1.5)) return;
        if (icon.Windows.Count == 0) { icon.Opening = DateTime.UtcNow; icon.ShowDot(); }
        if (Motion.IsEnabled) { icon.BounceStart = Stopwatch.GetTimestamp(); Animate(); }
        var path = Openable(icon);
        _ = Task.Run(() =>
        {
            try { Services.Open(new(icon.Title, path)); }
            catch (Exception e) when (e is FileNotFoundException or System.ComponentModel.Win32Exception) { Services.Log.Write($"Error al abrir {icon.Title} desde el dock: {e.Message}"); }
        });
    }

    private GlassMenu? _menu;

    private void OpenMenu(DockIcon icon)
    {
        if (icon.Path is null) return;
        CloseWindows();
        var front = OpenWindows.Foreground;
        var (menu, place) = (new GlassMenu($"Menú de {icon.Title}"), _settings.IsBar ? "la barra" : "el dock");
        menu.Add(Icons.Add, icon.Windows.Count > 0 ? "Abrir otra ventana" : "Abrir", () => Launch(icon));
        if (icon.IsPinned) menu.Add(Icons.Unpin, $"Quitar de{(_settings.IsBar ? " la barra" : "l dock")}", () => Pin(s => s.RemoveAll(p => p.Equals(icon.Path, StringComparison.OrdinalIgnoreCase))));
        else menu.Add(Icons.Pin, $"Mantener en {place}", () => Pin(s => s.Add(Openable(icon))));
        var file = icon.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && ShellLink.Read(icon.Path).Target is { Length: > 0 } target ? target : icon.Path;
        if (File.Exists(file)) menu.Add(Icons.Folder, "Abrir su carpeta", () => Shell.ShowInExplorer(file));
        if (icon.Windows.Count > 0 && Core.Monitor.All() is { Count: > 1 } screens) menu.Add(Icons.OtherScreen, "Pasar a la otra pantalla", () => MoveToOther((icon.Windows.FirstOrDefault(w => w.Handle == front) ?? icon.Windows[0]).Handle, screens));
        if (icon.Windows.Count > 0) menu.Add(Icons.Close, icon.Windows.Count == 1 ? "Cerrar" : "Cerrar todas las ventanas", () => { foreach (var w in icon.Windows) OpenWindows.Close(w.Handle); }, isLast: true);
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
    public (string? Name, IReadOnlyList<OpenWindow> Windows, Action OpenAnother)? AppOf(nint window) =>
        _icons.FirstOrDefault(i => i.Windows.Any(w => w.Handle == window)) is { } icon ? (icon.IsPinned ? icon.Title : null, icon.Windows, () => Avalonia.Threading.Dispatcher.UIThread.Post(() => Launch(icon))) : null;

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

    private void Pin(Action<List<string>> change) =>
        _settings.Pinned = DockSettings.Change(Services.DockFile, s => change(s.Pinned ??= [])).Pinned;

    private void Point(Point position)
    {
        if (_isAway) return;
        if (_isLow && !_isCalled) { _isCalled = true; Animate(); }
        // Al lado de los iconos el ratón ya es de la barra o de la ventana de detrás.
        else if (!_isLow && !_menuOpen && !IsOver(position)) { if (_goal != 0) Leave(); return; }
        _aim = position.X - Middle;
        WatchHover();
        if (_amount < 0.05) _pointer = _aim;
        _goal = 1;
        if (_zoom == 1) _amount = 1;
        Animate();
    }

    private void Leave()
    {
        (_goal, _isCalled) = (0, false);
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
        var half = (int)Math.Round((_back.Width / 2 + 20) * _screen.Scale);
        var middle = ScreenArea.Left + (int)Math.Round(Middle * _screen.Scale);
        var top = ScreenArea.Bottom - (int)Math.Round((_size * _zoom + 2 * Inset + Edge) * _screen.Scale);
        if (x < middle - half || x > middle + half || y < top || y >= ScreenArea.Bottom) Leave();
    }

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
        // El reloj es el de los fotogramas: medir aquí daría pasos desiguales.
        var seconds = Math.Clamp((now - (_frame ?? now - TimeSpan.FromMilliseconds(16))).TotalSeconds, 0, 0.05);
        _frame = now;
        // El ratón avisa a saltos; el dock lo sigue con suavidad.
        _pointer += (_aim - _pointer) * (1 - Math.Exp(-seconds * 30));
        if (Math.Abs(_aim - _pointer) < 0.1) _pointer = _aim;
        _amount += (_goal - _amount) * (1 - Math.Exp(-seconds * 16));
        if (Math.Abs(_goal - _amount) < 0.004) _amount = _goal;
        _size += (_settings.ShownIcon - _size) * (1 - Math.Exp(-seconds * 12));
        if (Math.Abs(_settings.ShownIcon - _size) < 0.1) _size = _settings.ShownIcon;
        foreach (var icon in _icons)
        {
            icon.Slip *= Math.Exp(-seconds * 18);
            if (Math.Abs(icon.Slip) < 0.2) icon.Slip = 0;
        }
        const double fade = 0.12;
        _named = Math.Clamp(_named + (_isNamed ? seconds : -seconds) / fade, 0, 1);
        var near = 1 - Math.Exp(-seconds * 24);
        (_nameAt, _wide) = (_nameAt + (_nameGoal - _nameAt) * near, _wide + (_wideGoal - _wide) * near);
        if (Math.Abs(_nameGoal - _nameAt) < 0.2 && Math.Abs(_wideGoal - _wide) < 0.4) (_nameAt, _wide) = (_nameGoal, _wideGoal);
        Arrange();
        _animating = _named != (_isNamed ? 1 : 0) || _isNamed && (_nameAt != _nameGoal || _wide != _wideGoal) || _amount != _goal || _goal == 1 && _pointer != _aim || _size != _settings.ShownIcon || _icons.Any(i => i.BounceStart != 0 || i.Slip != 0);
        if (_animating) RequestAnimationFrame(Step);
    }

    private void Arrange()
    {
        if (_handle == 0) return;
        var row = Row();
        var widths = row.Select(c => c == _line ? Separator : _size).ToList();
        var placed = DockLayout.Place(widths, Gap, _zoom, _pointer, _amount, Reach);
        var rest = DockLayout.Place(widths, Gap, 1, 0, 0);
        var (middle, bottom) = (Middle, Height - Edge - Inset);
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
                var pressed = size * Shrink(icon);
                var at = icon == _dragged && _isDragging ? Math.Clamp(_dragAt, middle + placed[0].Center, middle + placed[^1].Center) : middle + center + snap + icon.Slip;
                icon.Place(at - pressed / 2, bottom - (size + pressed) / 2 - Bounce(icon), pressed);
                if (_goal == 1 && Math.Abs(_aim - center) <= (size + Gap) / 2) (near, nearAt) = (icon, placed[i]);
            }
            else
            {
                Canvas.SetLeft(_line, middle + center - size / 2);
                _line.Height = _size * 0.8;
                Canvas.SetTop(_line, bottom - _size * 0.9);
            }
        }
        var total = placed.Sum(p => p.Size) + Gap * (placed.Length - 1) + 2 * Inset;
        (_back.Width, _back.Height, _back.Radius) = (total, BarHeight, Math.Min(BarHeight * 0.38, 30));
        Canvas.SetLeft(_back, middle - total / 2);
        Canvas.SetTop(_back, Height - Edge - BarHeight);

        _hover.IsVisible = _settings.IsBar && near is not null;
        if (_hover.IsVisible)
        {
            (_hover.Width, _hover.Height) = (_size + Gap, _settings.BarTall - 6);
            Canvas.SetLeft(_hover, middle + nearAt.Center - _hover.Width / 2);
            Canvas.SetTop(_hover, Height - (BarHeight + _hover.Height) / 2);
        }
        if (!_settings.IsBar) _windows?.Follow(PanelTop);
        _isNamed = near is not null && _windows is null && !_menuOpen; // las ventanas salen en el mismo sitio
        if (_isNamed)
        {
            _labelText.Text = near!.Windows.Count > 1 ? $"{near.Title}, {near.Windows.Count} ventanas" : near.Title;
            _labelText.InvalidateMeasure(); // si no, mide todavía el nombre anterior
            _labelText.Measure(Size.Infinity);
            (_nameGoal, _wideGoal) = (middle + nearAt.Center, Math.Ceiling(_labelText.DesiredSize.Width) + 30);
            if (_named == 0 || !Motion.IsEnabled) (_nameAt, _wide) = (_nameGoal, _wideGoal);
        }
        if (!Motion.IsEnabled) _named = _isNamed ? 1 : 0;
        if (_named != (_isNamed ? 1 : 0)) Run();
        _label.IsVisible = _named > 0;
        (_label.Opacity, _label.Width) = (_named, _wide);
        var nameLeft = Math.Clamp(_nameAt - _wide / 2, 4, Math.Max(4, Width - _wide - 4));
        Canvas.SetLeft(_label, _nameAt == _nameGoal ? Math.Round(nameLeft * _screen.Scale) / _screen.Scale : nameLeft);
        // Siempre a la misma altura, la del icono más grande: así no sube y baja al pasar de uno a otro.
        var nameTop = Math.Round((bottom - _size * _zoom - 40) * _screen.Scale) / _screen.Scale;
        Canvas.SetTop(_label, nameTop + (1 - _named) * 5);
        // Abajo del todo solo queda una tira para notar que llega el ratón.
        if (_isDown && !_isSliding)
        {
            const int strip = 2;
            var (width, height) = ((int)Math.Round(Width * _screen.Scale), (int)Math.Round(Height * _screen.Scale));
            Clip(new() { Right = width, Top = height - strip, Bottom = height });
            return;
        }
        // En reposo solo ocupa el dock, para no quitar clics a lo que hay detrás.
        var resizing = _size != _settings.ShownIcon;
        var idle = _amount == 0 && _goal == 0 && !resizing && _icons.All(i => i.BounceStart == 0);
        var scale = _screen.Scale;
        int Pixels(double value) => (int)Math.Round(value * scale);
        // Cambiar la zona en cada fotograma parpadea: en movimiento es siempre la del dock más ancho posible.
        var widest = rest.Sum(p => p.Size) + Gap * rest.Length + 2 * Inset + (_zoom - 1) * _size * (2 + Math.Sqrt(Math.PI) * Reach / (_size + Gap)) + LongestName;
        // En la barra nada se agranda: lo de al lado son otros botones, y solo hace falta más sitio para el nombre.
        var isStill = idle || _settings.IsBar && !resizing;
        var side = isStill ? total / 2 + 1 : resizing ? Width : widest / 2;
        var zone = new ScreenRect { Left = Pixels(Math.Max(0, middle - side)), Right = Pixels(Math.Min(Width, middle + side)), Top = isStill ? Pixels(Height - Edge - BarHeight - 1) : 0, Bottom = Pixels(Height) };
        // Con un nombre a la vista el sitio es siempre el mismo, de lado a lado de los iconos: recortarlo a la medida de cada nombre lo cortaba a medio dibujar.
        Clip(zone, isStill && (_isNamed || _named > 0) ? new ScreenRect { Left = Pixels(Math.Max(0, middle - side - LongestName / 2)), Right = Pixels(Math.Min(Width, middle + side + LongestName / 2)), Top = Pixels(nameTop) - 2, Bottom = zone.Top } : null);
    }

    private void Clip(ScreenRect row, ScreenRect? label = null)
    {
        var wanted = (row.Left, row.Right, row.Top, label?.Left ?? 0, label?.Right ?? 0);
        if (wanted == _clipped) return;
        _clipped = wanted;
        OpenWindows.Clip(_handle, row, label);
    }

    /// <summary>En la barra de cristal el icono se hunde al apretar y vuelve enseguida.</summary>
    private double Shrink(DockIcon icon)
    {
        if (!_settings.IsBar || icon.BounceStart == 0) return 1;
        var time = Stopwatch.GetElapsedTime(icon.BounceStart).TotalSeconds;
        if (time > 0.32) { icon.BounceStart = 0; return 1; }
        return 1 - 0.24 * Math.Exp(-time * 13) * Math.Cos(time * 20);
    }

    // En el dock, saltos hasta que sale su ventana.
    private double Bounce(DockIcon icon)
    {
        if (_settings.IsBar || icon.BounceStart == 0) return 0;
        var time = Stopwatch.GetElapsedTime(icon.BounceStart).TotalSeconds;
        if (time > 2.4 || time > 0.6 && icon.Windows.Count > 0) { icon.BounceStart = 0; return 0; }
        return Math.Abs(Math.Sin(time * Math.PI / 0.6)) * 26;
    }
}
