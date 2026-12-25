using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Un icono del dock con su nombre y el punto de «abierto».</summary>
public sealed class DockIcon : Canvas
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Ellipse _dot = new() { Width = 5, Height = 5, IsVisible = false };

    public DockIcon(string key, string title, string? path, Bitmap? image)
    {
        (Key, Title, Path) = (key, title, path);
        _image.Source = image;
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.HighQuality);
        _dot.Bind(Shape.FillProperty, _dot.GetResourceObservable("Ink"));
        Children.Add(_image);
        Children.Add(_dot);
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        Avalonia.Automation.AutomationProperties.SetName(this, title);
    }

    public string Key { get; }
    public string Title { get; }
    /// <summary>Lo que se abre al pulsarlo; null en los iconos propios del dock.</summary>
    public string? Path { get; }
    public bool IsPinned { get; init; }
    public Action? Custom { get; init; }
    public long BounceStart { get; set; }
    public Bitmap? Image { set => _image.Source = value; }
    public IReadOnlyList<OpenWindow> Windows { get; private set; } = [];

    public void SetWindows(IReadOnlyList<OpenWindow> windows)
    {
        Windows = windows;
        _dot.IsVisible = windows.Count > 0;
    }

    public void Resize(double size)
    {
        (Width, Height) = (size, size + 9);
        (_image.Width, _image.Height) = (size, size);
        SetLeft(_dot, size / 2 - 2.5);
        SetTop(_dot, size + 3);
    }
}

public sealed class DockWindow : Window
{
    private const double LargestZoom = 1.65, Gap = 9, Inset = 12, Edge = 6, LabelSpace = 44, Separator = 1;
    private DockSettings _settings;
    private readonly Canvas _canvas = new();
    private readonly LiquidGlass _back = new() { FollowsWallpaper = true, Strength = 0.2 };
    private readonly Border _line = new() { Width = Separator };
    private readonly Border _label = new() { CornerRadius = new(14), Padding = new(14, 5), BorderThickness = new(1), IsVisible = false, IsHitTestVisible = false };
    private readonly TextBlock _labelText = new();
    private readonly List<DockIcon> _icons = [];
    private readonly DockIcon _launchpad, _trash;
    private double _zoom, _size;
    private double _pointer, _amount, _goal;
    private bool _animating, _menuOpen;
    private long _frame;
    private bool? _trashFull;
    private DateTime _trashRead, _pinsRead;
    private nint _handle;

    public ScreenRect ScreenArea { get; private set; }

    public DockWindow(DockSettings settings, Action toggleLaunchpad)
    {
        _settings = settings;
        _size = settings.IconSize;
        Title = "Dock de Axentra";
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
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

        _launchpad = new DockIcon("launchpad", "Todas las apps", null, Artwork.Launchpad()) { Custom = toggleLaunchpad };
        _trash = new DockIcon("trash", "Papelera", null, null) { Custom = OpenTrash };
        foreach (var icon in new[] { _launchpad, _trash }) Attach(icon);

        PointerMoved += (_, e) => Point(e.GetPosition(this));
        PointerEntered += (_, e) => Point(e.GetPosition(this));
        PointerExited += (_, _) => { if (!_menuOpen) Leave(); };
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        var screen = Screens.Primary ?? Screens.All[0];
        var (area, scale) = (screen.Bounds, screen.Scaling);
        ScreenArea = new() { Left = area.X, Top = area.Y, Right = area.Right, Bottom = area.Bottom };
        Width = area.Width / scale;
        Height = DockSettings.LargestIcon * LargestZoom + LabelSpace + 2 * Inset + Edge;
        var height = (int)Math.Round(Height * scale);
        Position = new PixelPoint(area.X, area.Bottom - height);
        _handle = TryGetPlatformHandle()!.Handle;
        OpenWindows.MakePanel(_handle);
        ReserveSpace();
        Backdrop.Changed += FitColors;
        FitColors();
        Arrange();
    }

    private void FitColors()
    {
        var tall = (int)Math.Round(BarHeight * RenderScaling);
        var width = (ScreenArea.Right - ScreenArea.Left) / 2;
        RequestedThemeVariant = Backdrop.VariantFor(new(ScreenArea.Left + width / 2, ScreenArea.Bottom - tall, width, tall));
    }

    private void ReserveSpace() => Taskbar.Reserve(_handle, Taskbar.Bottom,
        ScreenArea with { Top = ScreenArea.Bottom - (int)Math.Round((_settings.IconSize + 2 * Inset + 2 * Edge) * RenderScaling) });

    private void ReadLook()
    {
        _zoom = _settings.Zoom && Motion.IsEnabled ? LargestZoom : 1;
        _back.InvalidateVisual();
    }

    /// <summary>Cambia las opciones con el dock a la vista; el tamaño llega poco a poco.</summary>
    public void Apply(DockSettings settings)
    {
        var resized = settings.IconSize != _settings.IconSize;
        _settings = settings;
        ReadLook();
        if (!Motion.IsEnabled) _size = settings.IconSize;
        if (resized) ReserveSpace();
        Arrange();
        Animate();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        Backdrop.Changed -= FitColors;
        Taskbar.Release(_handle);
        base.OnClosing(e);
    }

    private double BarHeight => _size + 2 * Inset;

    public void SetVisible(bool visible)
    {
        IsVisible = visible;
        if (visible) Arrange();
    }

    public void Refresh(IReadOnlyList<OpenWindow> windows)
    {
        var written = File.GetLastWriteTimeUtc(Services.DockFile);
        if (written != _pinsRead) (_pinsRead, _settings.Pinned) = (written, DockSettings.Load(Services.DockFile).Pinned);
        // Los accesos directos se comparan por el programa que abren.
        var groups = windows.GroupBy(w => w.StoreFolder ?? w.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var wanted = new List<(string Key, string Title, string Path, string? Store, bool Pinned)>();
        foreach (var pin in _settings.Pinned ?? [])
        {
            var target = Targets.TryGetValue(pin, out var known) ? known : Targets[pin] = ShellLink.Resolve(pin);
            if (wanted.All(w => !w.Key.Equals(target, StringComparison.OrdinalIgnoreCase))) wanted.Add((target, Core.Launcher.FromPath(pin).Name is "explorer" ? "Explorador de archivos" : Core.Launcher.FromPath(pin).Name, pin, null, true));
        }
        foreach (var (key, list) in groups)
            if (wanted.All(w => !w.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) wanted.Add((key, TitleOf(list[0]), list[0].Path, list[0].StoreFolder, false));

        var changed = _icons.Count != wanted.Count || _icons.Where((icon, i) => icon.Key != wanted[i].Key || icon.IsPinned != wanted[i].Pinned).Any();
        if (changed)
        {
            var old = _icons.ToDictionary(i => (i.Key, i.IsPinned));
            _icons.Clear();
            foreach (var w in wanted)
            {
                if (!old.Remove((w.Key, w.Pinned), out var icon))
                {
                    icon = new DockIcon(w.Key, w.Title, w.Path, Picture(w.Path, w.Store)) { IsPinned = w.Pinned };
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

    private static readonly Dictionary<string, string> Targets = new(StringComparer.OrdinalIgnoreCase);

    private static string TitleOf(OpenWindow window) => window.StoreFolder is not null || !File.Exists(window.Path) ? window.Title
        : FileVersionInfo.GetVersionInfo(window.Path).FileDescription is { Length: > 0 } name ? name : window.Title;

    private static Bitmap? Picture(string path, string? store)
    {
        if (store is not null && PackageInfo.Read(store, "", "").LogoFile is { } logo)
            try { return new Bitmap(logo); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return LazyIcon.Convert(IconReader.LargeForPath(path)) ?? Artwork.Letter(Core.Launcher.FromPath(path).Name);
    }

    // Contar la papelera recorre todos los discos: basta con mirarla de vez en cuando.
    private async void RefreshTrash()
    {
        if (DateTime.UtcNow - _trashRead < TimeSpan.FromSeconds(8)) return;
        _trashRead = DateTime.UtcNow;
        var full = await Task.Run(() => RecycleBin.Query().Items > 0);
        if (full == _trashFull) return;
        _trashFull = full;
        _trash.Image = LazyIcon.Convert(IconReader.RecycleBin(full)) ?? Artwork.Letter(_trash.Title);
    }

    private static void OpenTrash() => Process.Start(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "shell:RecycleBinFolder")?.Dispose();

    private void Attach(DockIcon icon)
    {
        icon.Resize(_size);
        icon.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left) Press(icon);
            else if (e.InitialPressMouseButton == MouseButton.Right) OpenMenu(icon);
        };
        _canvas.Children.Insert(2, icon);
    }

    private void Press(DockIcon icon)
    {
        if (icon.Custom is not null) { icon.Custom(); return; }
        if (icon.Windows.Count == 0) { Launch(icon); return; }
        var foreground = OpenWindows.Foreground;
        var at = icon.Windows.ToList().FindIndex(w => w.Handle == foreground);
        // Con una ventana, pulsar otra vez la esconde; con varias, pasa a la siguiente.
        if (at >= 0 && icon.Windows.Count == 1) OpenWindows.Minimize(foreground);
        else OpenWindows.Activate(icon.Windows[(at + 1) % icon.Windows.Count].Handle);
    }

    private void Launch(DockIcon icon)
    {
        if (Motion.IsEnabled) { icon.BounceStart = Stopwatch.GetTimestamp(); Animate(); }
        _ = Task.Run(() =>
        {
            try { Core.Launcher.Open(new(icon.Title, icon.Path!)); }
            catch (Exception e) when (e is FileNotFoundException or System.ComponentModel.Win32Exception) { Services.Log.Write($"Error al abrir {icon.Title} desde el dock: {e.Message}"); }
        });
    }

    private void OpenMenu(DockIcon icon)
    {
        if (icon.Path is null) return;
        var menu = new ContextMenu();
        void Add(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add(icon.Windows.Count > 0 ? "Abrir otra ventana" : "Abrir", () => Launch(icon));
        if (icon.IsPinned) Add("Quitar del dock", () => Pin(s => s.RemoveAll(p => p.Equals(icon.Path, StringComparison.OrdinalIgnoreCase))));
        else Add("Mantener en el dock", () => Pin(s => s.Add(icon.Path)));
        if (icon.Windows.Count > 0) Add(icon.Windows.Count == 1 ? "Cerrar" : "Cerrar todas las ventanas", () => { foreach (var w in icon.Windows) OpenWindows.Close(w.Handle); });
        menu.Closed += (_, _) => { _menuOpen = false; Leave(); };
        _menuOpen = true;
        menu.Open(icon);
    }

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
        _pointer = position.X - Width / 2;
        _goal = 1;
        if (_zoom == 1) _amount = 1;
        Animate();
    }

    private void Leave()
    {
        _goal = 0;
        if (_zoom == 1) _amount = 0;
        Animate();
    }

    private void Animate()
    {
        if (_animating) return;
        _animating = true;
        _frame = Stopwatch.GetTimestamp();
        RequestAnimationFrame(Step);
    }

    private void Step(TimeSpan _)
    {
        var seconds = Math.Min(0.05, Stopwatch.GetElapsedTime(_frame).TotalSeconds);
        _frame = Stopwatch.GetTimestamp();
        _amount += (_goal - _amount) * (1 - Math.Exp(-seconds * 16));
        if (Math.Abs(_goal - _amount) < 0.004) _amount = _goal;
        _size += (_settings.IconSize - _size) * (1 - Math.Exp(-seconds * 12));
        if (Math.Abs(_settings.IconSize - _size) < 0.1) _size = _settings.IconSize;
        Arrange();
        _animating = _amount != _goal || _size != _settings.IconSize || _icons.Any(i => i.BounceStart != 0);
        if (_animating) RequestAnimationFrame(Step);
    }

    private void Arrange()
    {
        if (_handle == 0) return;
        List<Control> row = [_launchpad, .. _icons, _line, _trash];
        var widths = row.Select(c => c == _line ? Separator : _size).ToList();
        var placed = DockLayout.Place(widths, Gap, _zoom, _pointer, _amount);
        var (middle, bottom) = (Width / 2, Height - Edge - Inset);
        DockIcon? near = null;
        for (var i = 0; i < row.Count; i++)
        {
            var (center, size) = placed[i];
            Canvas.SetLeft(row[i], middle + center - size / 2);
            if (row[i] is DockIcon icon)
            {
                icon.Resize(size);
                Canvas.SetTop(icon, bottom - size - Bounce(icon));
                if (_goal == 1 && Math.Abs(_pointer - center) <= (size + Gap) / 2) near = icon;
            }
            else
            {
                _line.Height = _size * 0.8;
                Canvas.SetTop(_line, bottom - _size * 0.9);
            }
        }
        var total = placed.Sum(p => p.Size) + Gap * (placed.Length - 1) + 2 * Inset;
        (_back.Width, _back.Height, _back.Radius) = (total, BarHeight, Math.Min(BarHeight * 0.38, 30));
        Canvas.SetLeft(_back, middle - total / 2);
        Canvas.SetTop(_back, Height - Edge - BarHeight);

        _label.IsVisible = near is not null;
        if (near is not null)
        {
            _labelText.Text = near.Title;
            _label.Measure(Size.Infinity);
            Canvas.SetLeft(_label, Canvas.GetLeft(near) + near.Width / 2 - _label.DesiredSize.Width / 2);
            Canvas.SetTop(_label, bottom - near.Width - 40);
        }
        // En reposo solo ocupa el dock, para no quitar clics a lo que hay detrás.
        var resizing = _size != _settings.IconSize;
        var idle = _amount == 0 && _goal == 0 && !resizing && _icons.All(i => i.BounceStart == 0);
        var scale = RenderScaling;
        int Pixels(double value) => (int)Math.Round(value * scale);
        // Cambiar la zona en cada fotograma parpadea: en movimiento va a saltos grandes.
        var side = Math.Min(middle, idle ? total / 2 + 1 : resizing ? middle : Math.Ceiling((total / 2 + 80) / 80) * 80);
        OpenWindows.Clip(_handle, new()
        {
            Left = Pixels(middle - side), Right = Pixels(middle + side), Top = idle ? Pixels(Height - Edge - BarHeight - 1) : 0, Bottom = Pixels(Height),
        });
    }

    private static double Bounce(DockIcon icon)
    {
        if (icon.BounceStart == 0) return 0;
        var time = Stopwatch.GetElapsedTime(icon.BounceStart).TotalSeconds;
        if (time > 2.4 || time > 0.6 && icon.Windows.Count > 0) { icon.BounceStart = 0; return 0; }
        return Math.Abs(Math.Sin(time * Math.PI / 0.6)) * 26;
    }
}
