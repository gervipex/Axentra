using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>
/// Mission Control en una pantalla. Las ventanas las enseña Windows, en vivo, en otra ventana transparente (<see cref="LiveWindows"/>). Mientras se mueven, esa va por delante;
/// quietas, pasa a estar detrás de esta, que deja un hueco redondeado para cada una: así las esquinas salen lisas y el borde de la elegida se dibuja encima.
/// </summary>
public sealed class MissionWindow : Window
{
    private const double Gap = 30, Label = 36, Side = 24, Corner = 10, CardWide = 158, StripTall = 150;
    private static readonly IBrush Blue = Brush.Parse("#4AA3FF"), Pale = Brush.Parse("#D9FFFFFF"), Hollow = Brushes.Transparent;

    private sealed class Tile
    {
        public required MissionItem Item { get; set; }
        public LiveWindows.View? View { get; set; }
        public Control? Still { get; set; }
        public required Border Frame { get; init; }
        public required Control Name { get; init; }
        /// <summary>En las medidas de esta ventana.</summary>
        public Rect Now, From, To;
        public MissionSpot Spot;
        public double Fade = 1;
    }

    private readonly Mission _mission;
    private readonly Mission.Place _place;
    private readonly LiquidGlass _shade = new() { Radius = 0, Rim = 0, Strength = 0.2, Tint = Color.Parse("#0B0F16"), Opacity = 0 };
    private readonly Canvas _canvas = new();
    private readonly StackPanel _cards = new() { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border _strip;
    private readonly Border _note = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new(14), Padding = new(16, 9), Background = Brush.Parse("#E61B2230") };
    private readonly TextBlock _empty = BarPanel.Text("No hay ventanas abiertas en este escritorio.");
    private readonly List<Tile> _tiles = [];
    private LiveWindows? _live;
    private int _marked = -1;
    private bool _isEnding, _isReady, _isStill;

    public Core.Monitor Screen { get; }
    private double Scale => Screen.Scale;
    private nint Own => TryGetPlatformHandle()?.Handle ?? 0;

    public MissionWindow(Mission mission, Mission.Place place)
    {
        (_mission, _place, Screen) = (mission, place, place.Screen);
        Title = "Ventanas y escritorios";
        WindowDecorations = WindowDecorations.None;
        (CanResize, ShowInTaskbar, Topmost) = (false, false, true);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        RequestedThemeVariant = ThemeVariant.Dark;
        (Background, Foreground) = (Brushes.Transparent, Brushes.White);
        WindowState = WindowState.FullScreen;
        var area = Screen.Area;
        Position = new(area.Left, area.Top); // a pantalla completa ocupa la pantalla en la que nace
        _shade.Plain = Brush.Parse("#161B26");
        var bounds = new PixelRect(area.Left, area.Top, area.Width, area.Height);
        // El fondo de esta pantalla, no lo que hay encima: las ventanas de verdad no se tienen que ver dos veces.
        _shade.Behind = Backdrop.FrostOn(bounds)?.Softer(8, 5f) ?? Backdrop.Wallpaper?.On(bounds).Softer(8, 3f) ?? Backdrop.Mist?.On(bounds);

        var scroll = new ScrollViewer { Content = _cards, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _strip = new Border { Child = scroll, Height = StripTall + place.Above, Padding = new(16, place.Above + 14, 16, 8), VerticalAlignment = VerticalAlignment.Top, Background = Brush.Parse("#59101620"), RenderTransform = TransformOperations.Parse($"translateY(-{StripTall + place.Above:0}px)") };
        (_empty.HorizontalAlignment, _empty.VerticalAlignment, _empty.FontSize, _empty.IsVisible) = (HorizontalAlignment.Center, VerticalAlignment.Center, 15, false);
        _note.Margin = new(0, 0, 0, place.Below + 24);
        var ground = new Panel { Background = Brushes.Transparent, Children = { _shade, _empty, _strip, _canvas, _note } };
        Content = ground;
        ground.PointerReleased += (_, e) => { if (!e.Handled && _held is null && e.InitialPressMouseButton == MouseButton.Left) _mission.Cancel(); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        if (!Motion.IsEnabled) return;
        _shade.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }];
        _strip.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(Lasts), Easing = new CubicEaseOut() }];
    }

    private const int Lasts = 300;

    /// <summary>Ya está puesta, aún sin nada: salen las ventanas de donde están.</summary>
    public void Begin()
    {
        OpenWindows.MakeTool(Own);
        _live = new(Screen.Area);
        DrawWindows();
        DrawDesktops();
        (_shade.Opacity, _strip.RenderTransform) = (1, TransformOperations.Parse("translateY(0px)"));
        Raised?.Invoke();
    }

    /// <summary>Lo de abajo y lo de arriba vuelven a ponerse por delante.</summary>
    public static event Action? Raised;

    private Rect Local(ScreenRect r) => new((r.Left - Screen.Area.Left) / Scale, (r.Top - Screen.Area.Top) / Scale, r.Width / Scale, r.Height / Scale);
    private ScreenRect Global(Rect r) => new()
    {
        Left = Screen.Area.Left + (int)Math.Round(r.X * Scale), Top = Screen.Area.Top + (int)Math.Round(r.Y * Scale),
        Right = Screen.Area.Left + (int)Math.Round(r.Right * Scale), Bottom = Screen.Area.Top + (int)Math.Round(r.Bottom * Scale),
    };

    private bool IsMine(MissionItem item) => (Core.Monitor.All() is var all ? all.FirstOrDefault(m => m.Holds(item.Area)) ?? all.FirstOrDefault() : null) is { } on && on.Area.Equals(Screen.Area);

    // ---- Las ventanas

    public void DrawWindows()
    {
        if (_isEnding || _live is null) return;
        var items = _mission.State.Here.Where(IsMine).ToList();
        var marked = _marked >= 0 && _marked < _tiles.Count ? _tiles[_marked].Item.Window.Handle : _isReady ? 0 : _mission.Active;
        foreach (var gone in _tiles.Where(t => items.All(i => i.Window.Handle != t.Item.Window.Handle || i.IsMinimized != t.Item.IsMinimized)).ToList()) Drop(gone);
        // De la de más atrás a la de delante: las que se añaden después tapan a las anteriores.
        foreach (var item in Enumerable.Reverse(items))
        {
            if (_tiles.Find(t => t.Item.Window.Handle == item.Window.Handle) is { } known) { known.Item = item; continue; }
            _tiles.Add(Make(item));
        }
        var top = StripTall + _place.Above + 8;
        var spots = MissionLayout.Place([.. _tiles.Select(t => ToLayout(t))], Side, top, Bounds.Width > 0 ? Bounds.Width - 2 * Side : Screen.Area.Width / Scale - 2 * Side, Screen.Area.Height / Scale - top - _place.Below - 12, Gap, Label);
        for (var i = 0; i < _tiles.Count; i++)
        {
            var (tile, spot) = (_tiles[i], spots[i]);
            (tile.Spot, tile.From, tile.To) = (spot, tile.Now, new(spot.X, spot.Y, spot.Width, spot.Height));
            tile.Name.Width = Math.Max(40, spot.CellWidth - 12);
            Canvas.SetLeft(tile.Name, spot.CellX + 6);
            Canvas.SetTop(tile.Name, spot.Y + spot.Height + 7);
        }
        _empty.IsVisible = _tiles.Count == 0;
        Mark(_tiles.FindIndex(t => t.Item.Window.Handle == marked));
        _isReady = true;
        Run();
    }

    private ScreenRect ToLayout(Tile tile)
    {
        // Del tamaño que tiene en la pantalla; las minimizadas sin imagen, como una ficha.
        var size = tile.View?.Area ?? tile.Item.Area;
        var local = Local(size);
        var small = tile.Item.IsMinimized ? 0.5 : 1;
        return new() { Left = (int)local.X, Top = (int)local.Y, Right = (int)(local.X + Math.Max(120, local.Width * small)), Bottom = (int)(local.Y + Math.Max(80, local.Height * small)) };
    }

    private Tile Make(MissionItem item)
    {
        var icon = Icon(item.Window.Path, 20);
        var text = BarPanel.Text(item.Window.Title);
        (text.FontSize, text.FontWeight, text.TextWrapping, text.TextTrimming, text.MaxLines, text.VerticalAlignment) = (13, FontWeight.SemiBold, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 1, VerticalAlignment.Center);
        var name = new Grid { ColumnDefinitions = new("Auto,Auto"), ColumnSpacing = 7, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(text, 1);
        name.Children.AddRange([icon, text]);
        var line = new Border { Child = name, Opacity = 0, IsHitTestVisible = false };
        line.SizeChanged += (_, e) => text.MaxWidth = Math.Max(20, e.NewSize.Width - 28);
        if (Motion.IsEnabled) line.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(180), Delay = TimeSpan.FromMilliseconds(120) }];
        var frame = new Border { CornerRadius = new(Corner + 3), BorderThickness = new(3), BorderBrush = Hollow, Background = Brushes.Transparent, Cursor = new(StandardCursorType.Hand) };
        AutomationProperties.SetName(frame, $"{item.App}: {item.Window.Title}");
        var tile = new Tile { Item = item, Frame = frame, Name = line };
        // Windows solo guarda la imagen de una minimizada en pequeño: se enseña su icono.
        tile.View = item.IsMinimized ? null : _live!.Add(item.Window.Handle, item.Area);
        if (tile.View is { } view && Environment.GetEnvironmentVariable("AXENTRA_RITMO") is not null) Services.Log.Write($"Miniatura de {item.App}: {view.Note}");
        var real = Local(tile.View?.Area ?? item.Area);
        tile.Now = item.IsMinimized || _isReady ? new(real.Center.X - 40, real.Center.Y - 25, 80, 50) : real;
        if (tile.View is null)
        {
            tile.Still = Card(item);
            _canvas.Children.Add(tile.Still);
            TakePhoto(tile);
        }
        _canvas.Children.AddRange([line, frame]);
        frame.PointerEntered += (_, _) => { if (_held is null) Mark(_tiles.IndexOf(tile)); };
        frame.PointerPressed += (_, e) => Press(tile, e);
        frame.PointerMoved += (_, e) => Drag(e);
        frame.PointerReleased += (_, e) => Release(tile, e);
        frame.PointerCaptureLost += (_, _) => { if (_held is not null) { _held = null; Run(); } };
        Dispatcher.UIThread.Post(() => line.Opacity = 1, DispatcherPriority.Loaded);
        return tile;
    }

    private Image Icon(string path, double side)
    {
        var image = new Image { Width = side, Height = side };
        RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        image.Bind(Image.SourceProperty, new Avalonia.Data.Binding(nameof(LazyIcon.Image)) { Source = _mission.IconOf(path) });
        return image;
    }

    private Border Card(MissionItem item) => new()
    {
        CornerRadius = new(Corner), Background = Brush.Parse(item.IsMinimized ? "#33FFFFFF" : "#F2EEF2F7"), ClipToBounds = true, IsHitTestVisible = false,
        Child = new Viewbox { MaxHeight = 64, MaxWidth = 64, Margin = new(12), Child = Icon(item.Window.Path, 64) },
    };

    // Si Windows no presta la ventana en vivo, sirve una foto.
    private async void TakePhoto(Tile tile)
    {
        if (tile.Item.IsMinimized) return;
        const int widest = 1100, tallest = 700;
        var window = tile.Item.Window.Handle;
        if (await Task.Run(() => WindowPicture.Take(window, widest, tallest)) is { } photo && tile.Still is Border card && !_isEnding)
            card.Child = new Image { Source = WindowsPanel.Draw(photo), Stretch = Stretch.Fill };
    }

    private void Drop(Tile tile)
    {
        if (tile.View is { } view) _live!.Remove(view);
        if (tile.Still is { } still) _canvas.Children.Remove(still);
        _canvas.Children.Remove(tile.Name);
        _canvas.Children.Remove(tile.Frame);
        _tiles.Remove(tile);
    }

    private void Mark(int index)
    {
        _marked = index;
        for (var i = 0; i < _tiles.Count; i++) _tiles[i].Frame.BorderBrush = i == index && !_isEnding ? Blue : _tiles[i].Item.Window.Handle == _mission.Active && !_isEnding ? Pale : Hollow;
    }

    // ---- El movimiento

    private long _started;
    private bool _isRunning;

    private void Run()
    {
        // Mientras se mueven van por delante y el fondo se queda entero: así no asoma lo de detrás.
        _isStill = false;
        _live?.PutAbove();
        if (!_isEnding) Raised?.Invoke();
        _shade.Clip = null;
        _started = Stopwatch.GetTimestamp();
        if (!Motion.IsEnabled) { Step(1); Settle(); return; }
        Step(0);
        if (_isRunning) return;
        _isRunning = true;
        RequestAnimationFrame(Frame);
    }

    private void Frame(TimeSpan _)
    {
        if (_live is null) { _isRunning = false; return; }
        var part = Math.Min(1, Stopwatch.GetElapsedTime(_started).TotalMilliseconds / Lasts);
        Step(1 - Math.Pow(1 - part, 3.4));
        if (part < 1) { RequestAnimationFrame(Frame); return; }
        _isRunning = false;
        Settle();
    }

    private void Step(double part)
    {
        foreach (var tile in _tiles)
        {
            if (_held is { IsMoving: true } held && held.Tile == tile) continue;
            double Mix(double a, double b) => a + (b - a) * part;
            Put(tile, new(Mix(tile.From.X, tile.To.X), Mix(tile.From.Y, tile.To.Y), Math.Max(1, Mix(tile.From.Width, tile.To.Width)), Math.Max(1, Mix(tile.From.Height, tile.To.Height))));
        }
    }

    private void Put(Tile tile, Rect at)
    {
        tile.Now = at;
        if (tile.View is { } view) _live!.Place(view, Global(at), (byte)Math.Round(255 * tile.Fade));
        if (tile.Still is { } still)
        {
            (still.Width, still.Height, still.Opacity) = (at.Width, at.Height, tile.Fade);
            Canvas.SetLeft(still, at.X);
            Canvas.SetTop(still, at.Y);
        }
        const double edge = 4;
        (tile.Frame.Width, tile.Frame.Height) = (at.Width + 2 * edge, at.Height + 2 * edge);
        Canvas.SetLeft(tile.Frame, at.X - edge);
        Canvas.SetTop(tile.Frame, at.Y - edge);
    }

    // Ya quietas: primero los huecos, tapados por ellas, y cuando están pintados las ventanas pasan detrás.
    private async void Settle()
    {
        if (_isEnding || _live is null || _held is not null) return;
        _isStill = true;
        Geometry clip = new RectangleGeometry(new Rect(0, 0, Math.Max(Bounds.Width, Screen.Area.Width / Scale), Math.Max(Bounds.Height, Screen.Area.Height / Scale)));
        foreach (var tile in _tiles.Where(t => t.View is not null))
            clip = new CombinedGeometry(GeometryCombineMode.Exclude, clip, new RectangleGeometry(tile.Now.Deflate(0.5), Corner, Corner));
        _shade.Clip = clip;
        await Task.Delay(50);
        if (!_isStill || _isEnding || _live is null || !ReferenceEquals(_shade.Clip, clip)) return;
        _live.PutBelow(Own);
    }

    /// <summary>Vuelven a su sitio y se quita. La elegida va por delante.</summary>
    public async Task EndAsync(nint chosen)
    {
        if (_isEnding || _live is null) return;
        _isEnding = true;
        _held = null;
        Mark(-1);
        foreach (var tile in _tiles)
        {
            tile.Name.Transitions = null;
            tile.Name.Opacity = 0;
            if (tile.Item.Window.Handle == chosen && tile.View is { } old)
            {
                tile.View = _live.Add(chosen, tile.Item.Area) ?? old;
                if (tile.View != old) { _live.Place(tile.View, Global(tile.Now)); _live.Remove(old); }
            }
            var real = Local(tile.View?.Area ?? tile.Item.Area);
            (tile.From, tile.To) = (tile.Now, tile.Item.IsMinimized ? tile.Now.CenterRect(new(0, 0, tile.Now.Width * 0.8, tile.Now.Height * 0.8)) : real);
            if (tile.Item.IsMinimized) tile.Fade = 0;
        }
        _empty.IsVisible = _note.IsVisible = false;
        Run();
        _strip.RenderTransform = TransformOperations.Parse($"translateY(-{_strip.Height:0}px)");
        if (!Motion.IsEnabled) return;
        const int rest = 130;
        await Task.Delay(Lasts - rest);
        _shade.Opacity = 0;
        await Task.Delay(rest + 40);
    }

    protected override void OnClosed(EventArgs e)
    {
        _live?.Dispose();
        _live = null;
        base.OnClosed(e);
    }

    // ---- Ratón y teclado

    private sealed class Hold(Tile tile, Point start)
    {
        public Tile Tile => tile;
        public Point Start => start;
        public bool IsMoving { get; set; }
        public Guid? Over { get; set; }
    }
    private Hold? _held;

    private void Press(Tile tile, PointerPressedEventArgs e)
    {
        if (_isEnding || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _held = new(tile, e.GetPosition(this));
        e.Pointer.Capture(tile.Frame);
        e.Handled = true;
    }

    private void Drag(PointerEventArgs e)
    {
        const double starts = 8, small = 0.55;
        if (_held is not { } held || _isEnding) return;
        var at = e.GetPosition(this);
        if (!held.IsMoving)
        {
            if (Point.Distance(at, held.Start) < starts) return;
            held.IsMoving = true;
            held.Tile.Name.Opacity = 0;
            if (_isStill) { _isStill = false; _live!.PutAbove(); _shade.Clip = null; }
        }
        var size = new Size(held.Tile.To.Width * small, held.Tile.To.Height * small);
        // Se agarra por donde se ha pulsado.
        var grip = new Point((held.Start.X - held.Tile.To.X) / held.Tile.To.Width, (held.Start.Y - held.Tile.To.Y) / held.Tile.To.Height);
        Put(held.Tile, new(at.X - size.Width * grip.X, at.Y - size.Height * grip.Y, size.Width, size.Height));
        held.Over = CardAt(at);
        foreach (var card in _cards.Children.OfType<Control>().Where(c => c.Tag is Guid)) ((Border)((StackPanel)card).Children[0]).BorderBrush = EdgeFor((Guid)card.Tag!, held.Over);
    }

    private Guid? CardAt(Point at)
    {
        foreach (var card in _cards.Children.OfType<Control>())
            if (card.Tag is Guid id && this.TranslatePoint(at, card) is { } inside && new Rect(card.Bounds.Size).Contains(inside)) return id;
        return null;
    }

    private void Release(Tile tile, PointerReleasedEventArgs e)
    {
        if (_held is not { } held) return;
        _held = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (!held.IsMoving)
        {
            if (tile.Frame.Bounds.Contains(e.GetPosition(_canvas))) _mission.Choose(tile.Item);
            return;
        }
        tile.Name.Opacity = 1;
        foreach (var other in _tiles) other.From = other.Now;
        if (held.Over is { } desktop && desktop != _mission.State.Current)
        {
            DrawDesktops();
            // Se queda pequeña sobre su escritorio mientras Windows la lleva.
            _ = MoveAsync(tile, desktop);
            return;
        }
        Run();
    }

    private async Task MoveAsync(Tile tile, Guid desktop)
    {
        await _mission.MoveAsync(tile.Item, desktop);
        if (_isEnding || !_tiles.Contains(tile)) return;
        foreach (var other in _tiles) other.From = other.Now;
        Run();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox) { if (e.Key == Key.Escape) { Focus(); DrawDesktops(); e.Handled = true; } return; }
        var (right, down) = e.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
        if (e.Key == Key.Escape) _mission.Cancel();
        else if (e.KeyModifiers == KeyModifiers.None && (right, down) != (0, 0)) Mark(MissionLayout.Next([.. _tiles.Select(t => t.Spot)], _marked, right, down));
        else if (e.Key == Key.Tab && _tiles.Count > 0) Mark((_marked + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? _tiles.Count - 1 : 1)) % _tiles.Count);
        else if (e.Key is Key.Enter or Key.Space && _marked >= 0 && _marked < _tiles.Count) _mission.Choose(_tiles[_marked].Item);
        else return;
        e.Handled = true;
    }

    // ---- Los escritorios

    private IBrush EdgeFor(Guid id, Guid? over) => id == over && id != _mission.State.Current ? Blue : id == _mission.State.Current ? Brushes.White : Brush.Parse("#40FFFFFF");

    public void DrawDesktops()
    {
        if (_isEnding || _live is null) return;
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox { IsEffectivelyVisible: true }) return; // se está escribiendo un nombre
        _cards.Children.Clear();
        var state = _mission.State;
        var tall = CardWide * Screen.Area.Height / Screen.Area.Width;
        // En una pantalla de pie saldrían altísimas.
        var (wide, high) = tall > 90 ? (90 * CardWide / tall, 90) : (CardWide, tall);
        for (var i = 0; i < state.Desktops.Count; i++) _cards.Children.Add(CardFor(state, i, wide, high));
        var plus = new Button { Content = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,8 H16 M8,0 V16"), Stroke = Brushes.White, StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round, Width = 16, Height = 16 }, Width = 44, Height = high, VerticalAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new(10), Background = Brush.Parse("#26FFFFFF"), Focusable = false };
        AutomationProperties.SetName(plus, "Crear escritorio");
        ToolTip.SetTip(plus, "Crear escritorio");
        plus.Click += (_, _) => _ = _mission.CreateAsync();
        _cards.Children.Add(plus);
    }

    private StackPanel CardFor(MissionState state, int index, double wide, double high)
    {
        var desktop = state.Desktops[index];
        var name = _mission.Settings.NameOf(state.Desktops, index);
        var view = new Canvas { Width = wide, Height = high, ClipToBounds = true };
        if (_mission.Wallpaper is { } wallpaper) view.Children.Add(new Image { Source = wallpaper, Width = wide, Height = high, Stretch = Stretch.UniformToFill });
        var ratio = wide / Screen.Area.Width;
        foreach (var item in Enumerable.Reverse(state.On(desktop.Id).Where(i => !i.IsMinimized && IsMine(i)).ToList()))
        {
            var (w, h) = (Math.Max(10, item.Area.Width * ratio), Math.Max(8, item.Area.Height * ratio));
            var mini = new Border { Width = w, Height = h, CornerRadius = new(3), Background = Brush.Parse("#EBF1F4F9"), BorderBrush = Brush.Parse("#33000000"), BorderThickness = new(0.5), Child = Icon(item.Window.Path, Math.Min(22, h * 0.6)) };
            Canvas.SetLeft(mini, (item.Area.Left - Screen.Area.Left) * ratio);
            Canvas.SetTop(mini, (item.Area.Top - Screen.Area.Top) * ratio);
            view.Children.Add(mini);
        }
        var face = new Panel { Children = { new Border { CornerRadius = new(8), ClipToBounds = true, Child = view } } };
        var picture = new Border { CornerRadius = new(11), BorderThickness = new(2), Padding = new(1), BorderBrush = EdgeFor(desktop.Id, null), Child = face, Background = Brushes.Transparent, Cursor = new(StandardCursorType.Hand) };
        AutomationProperties.SetName(picture, $"Ir a {name}");
        picture.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || e.Handled) return;
            e.Handled = true;
            if (desktop.Id == state.Current) _mission.Cancel(); else _ = _mission.GoToAsync(desktop.Id);
        };
        if (state.Desktops.Count > 1)
        {
            var remove = new Button { Content = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L7,7 M7,0 L0,7"), Stroke = Brushes.White, StrokeThickness = 1.6, StrokeLineCap = PenLineCap.Round }, Width = 20, Height = 20, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(10), Background = Brush.Parse("#D9333B49"), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(4), Opacity = 0, Focusable = false };
            AutomationProperties.SetName(remove, $"Quitar {name}");
            ToolTip.SetTip(remove, "Quitar. Sus ventanas pasan al de al lado");
            remove.Click += (_, e) => { e.Handled = true; _ = _mission.RemoveAsync(desktop.Id); };
            remove.PointerReleased += (_, e) => e.Handled = true;
            picture.PointerEntered += (_, _) => remove.Opacity = 1;
            picture.PointerExited += (_, _) => remove.Opacity = 0;
            face.Children.Add(remove);
        }
        var box = new TextBox { Text = name, FontSize = 12.5, MinHeight = 0, Padding = new(6, 3), Width = wide + 6, HorizontalContentAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Foreground = Brushes.White, MaxLength = 40 };
        box.Classes.Add("glass");
        AutomationProperties.SetName(box, "Nombre del escritorio");
        ToolTip.SetTip(box, "Cambiar el nombre");
        box.GotFocus += (_, _) => box.SelectAll();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Focus(); } };
        box.LostFocus += (_, _) => { if (!_isEnding && (box.Text ?? "").Trim() != name) _mission.Rename(desktop.Id, box.Text ?? ""); };
        return new() { Spacing = 4, Tag = desktop.Id, Children = { picture, box } };
    }

    /// <summary>Un aviso corto abajo.</summary>
    public async void Tell(string text, bool offersTasks)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var words = BarPanel.Text(text);
        (words.VerticalAlignment, words.FontSize) = (VerticalAlignment.Center, 13);
        line.Children.Add(words);
        if (offersTasks)
        {
            var open = new Button { Content = "Abrir la Vista de tareas", Focusable = false };
            open.Click += (_, _) => _mission.OpenTasks();
            line.Children.Add(open);
        }
        (_note.Child, _note.IsVisible) = (line, true);
        await Task.Delay(offersTasks ? 9000 : 4000);
        if (_note.Child == line) _note.IsVisible = false;
    }
}
