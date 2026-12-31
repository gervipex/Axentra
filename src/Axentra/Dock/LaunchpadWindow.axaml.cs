using Axentra.ViewModels;
using System.Diagnostics;
using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Axentra.Core;

namespace Axentra.Dock;

public partial class LaunchpadWindow : Window
{
    private const double DragDistance = 16, EdgeWidth = 70;
    private const int HoldTime = 400; // milésimas
    private readonly LaunchpadModel _model = new();
    private readonly DispatcherTimer _turn = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly bool _canPin;
    private readonly Core.Monitor? _screen;
    private LaunchpadApp? _pressed;
    private Point _start, _last;
    private long _pressedAt;
    private bool _dragging, _leaving;

    public LaunchpadWindow() : this(false, null) { }

    /// <param name="hasDock">Está puesto el dock: se le pueden añadir apps.</param>
    public LaunchpadWindow(bool hasDock, Core.Monitor? screen)
    {
        (_canPin, _screen) = (hasDock, screen);
        InitializeComponent();
        FitSheet();
        DataContext = _model;
        if (Motion.IsEnabled) Classes.Add("lively");
        SetSpeed();
        Grid.SizeChanged += (_, e) => _model.GridHeight = e.NewSize.Height;
        Found.SizeChanged += (_, _) => FitGrid();
        _model.PropertyChanged += OnModelChanged;
        PowerButton.Flyout = PowerMenu();
        SumButton.Click += (_, _) => CopySum();
        BackButton.Click += (_, _) => Leave();
        // Antes que el buscador, que tiene el foco y se quedaría con las flechas.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        PointerPressed += OnPress;
        PointerMoved += (_, e) => OnMove(e.GetPosition(this));
        PointerReleased += OnRelease;
        PointerWheelChanged += OnWheel;
        FolderTitle.LostFocus += (_, _) => _model.SaveFolderName();
        _place.Tick += (_, _) => PlaceNow();
        Deactivated += (_, _) => OnLost();
        _turn.Tick += (_, _) => TurnWhileDragging();
        ShowShade();
        if (screen is not { Area: var area }) return;
        Position = new PixelPoint(area.Left, area.Top); // a pantalla completa ocupa la pantalla en la que nace
        ShowBehind();
    }

    // Con un fondo animado, lo que se ve ahora mismo. La foto solo se puede hacer antes de salir: después se vería el propio lanzador.
    private void ShowBehind()
    {
        if (_screen is not { Area: var area }) return;
        var bounds = new PixelRect(area.Left, area.Top, area.Width, area.Height);
        _live ??= Backdrop.IsLiveOn(bounds) ? Backdrop.Capture(bounds, 3, 3f) : null;
        var (sharp, soft) = _live is null ? (Backdrop.Wallpaper?.On(bounds), Backdrop.Mist?.On(bounds)) : (_live, null);
        Shade.Behind = _model.Blur switch
        {
            LauncherSettings.SoftBlur => sharp ?? soft,
            LauncherSettings.StrongBlur => (sharp ?? soft)?.Softer(8, 22f),
            _ => soft ?? sharp?.Softer(8, 9f),
        };
    }

    private Backdrop? _live;

    private double Speed => _model.Speed / 100d;
    private TimeSpan Lasts(int time) => TimeSpan.FromMilliseconds(time / Speed);

    private void SetSpeed()
    {
        if (!Motion.IsEnabled) return;
        Sheet.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = Lasts(130), Easing = new CubicEaseOut() },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = Lasts(220), Easing = new CubicEaseOut() },
        ];
        Grid.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = Lasts(240), Easing = new SpringEasing() }];
        Shade.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = Lasts(140) }];
        FolderPanel.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = Lasts(140), Easing = new CubicEaseOut() },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = Lasts(240), Easing = new CubicEaseOut() },
        ];
    }

    /// <summary>Lo que ocupa el dock por abajo, si se queda a la vista.</summary>
    public double DockSpace { get; set { field = value; FitSheet(); } }

    /// <summary>Se ha pedido dejar el dock a la vista, o que vuelva a apartarse.</summary>
    public event Action<bool>? KeepsDockChanged;
    public bool KeepsDock => _model.KeepsDock;

    private void FitSheet() => Sheet.Margin = new(60, 40, 60, Math.Max(40, DockSpace + 12));

    // Con menos separación los iconos se juntan en el centro; con toda, llenan la pantalla.
    private void FitGrid()
    {
        const double widest = 1480, across = 40;
        var down = _model.ShowNames ? 58 : 28;
        var share = _model.Spacing / 100d;
        double Between(double tight, double whole) => tight >= whole ? whole : tight + (whole - tight) * share;
        Grid.MaxWidth = Between(_model.Columns * (_model.IconSize + across), widest);
        Grid.MaxHeight = share == 1 || _model.IsSearching ? double.PositiveInfinity : Between(_model.Rows * (_model.IconSize + down), Math.Max(100, Found.Bounds.Height));
        InsideList.ItemsPanelRoot?.InvalidateMeasure();
        (InsideList.Width, InsideScroll.MaxHeight) = (_model.InsideColumns * (_model.IconSize + 48), Math.Max(200, Bounds.Height * 0.62));
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchpadModel.Darkness)) ShowShade();
        if (e.PropertyName == nameof(LaunchpadModel.Blur)) ShowBehind();
        if (e.PropertyName == nameof(LaunchpadModel.Speed)) SetSpeed();
        if (e.PropertyName == nameof(LaunchpadModel.KeepsDock)) KeepsDockChanged?.Invoke(_model.KeepsDock);
        if (e.PropertyName is nameof(LaunchpadModel.Spacing) or nameof(LaunchpadModel.IconSize) or nameof(LaunchpadModel.Columns) or nameof(LaunchpadModel.Rows) or nameof(LaunchpadModel.ShowNames) or nameof(LaunchpadModel.IsSearching) or nameof(LaunchpadModel.InsideColumns)) FitGrid();
        if (e.PropertyName == nameof(LaunchpadModel.Opened)) ShowFolder(_model.Opened);
        // Al buscar, las apps ocupan lo suyo y la lista se queda con el resto.
        if (e.PropertyName == nameof(LaunchpadModel.IsSearching))
            (Found.RowDefinitions[1].Height, Found.RowDefinitions[2].Height) = _model.IsSearching ? (GridLength.Auto, GridLength.Star) : (GridLength.Star, GridLength.Auto);
        if (e.PropertyName != nameof(LaunchpadModel.Page) || !Motion.IsEnabled) return;
        // La página nueva entra un poco desde el lado.
        var transitions = Grid.Transitions;
        Grid.Transitions = null;
        Grid.RenderTransform = TransformOperations.Parse($"translateX({(_model.Page > _page ? 60 : -60)}px)");
        _page = _model.Page;
        Grid.Transitions = transitions;
        Dispatcher.UIThread.Post(() => Grid.RenderTransform = TransformOperations.Parse("translateX(0px)"), DispatcherPriority.Loaded);
    }

    private int _page;
    private LaunchpadApp? _shownFolder;

    // La carpeta crece desde su icono, y la cuadrícula se apaga detrás.
    private async void ShowFolder(LaunchpadApp? folder)
    {
        var (wasOpen, before) = (_shownFolder is not null, _shownFolder);
        _shownFolder = folder;
        _model.Marked = null;
        if (folder is null)
        {
            if (!wasOpen) return;
            (Sheet.Opacity, FolderPanel.Opacity, FolderPanel.RenderTransform) = (_leaving ? 0 : 1, 0, TransformOperations.Parse("scale(0.6)"));
            FolderPlace.IsHitTestVisible = false;
            SearchBox.Focus();
            if (Motion.IsEnabled) await Task.Delay(Lasts(150));
            if (_shownFolder is null) FolderPlace.IsVisible = false;
            return;
        }
        FitGrid();
        if (wasOpen) return;
        var from = Grid.ContainerFromItem(folder) is { } tile && tile.TranslatePoint(tile.Bounds.WithX(0).WithY(0).Center, this) is { } at ? at : new Point(Bounds.Width / 2, Bounds.Height / 2);
        var transitions = FolderPanel.Transitions;
        FolderPanel.Transitions = null;
        (FolderPanel.Opacity, FolderPanel.RenderTransform) = (0, TransformOperations.Parse("scale(0.4)"));
        FolderPanel.Transitions = transitions;
        (FolderPlace.IsVisible, FolderPlace.IsHitTestVisible) = (true, true);
        Dispatcher.UIThread.Post(() =>
        {
            if (_shownFolder is null) return;
            var box = FolderPanel.Bounds;
            if (box is { Width: > 0, Height: > 0 }) FolderPanel.RenderTransformOrigin = new((from.X - box.X) / box.Width, (from.Y - box.Y) / box.Height, RelativeUnit.Relative);
            (Sheet.Opacity, FolderPanel.Opacity, FolderPanel.RenderTransform) = (0.07, 1, TransformOperations.Parse("scale(1)"));
        }, DispatcherPriority.Loaded);
    }

    private void ShowShade() => Shade.Strength = 0.15 + 0.85 * _model.Darkness / 100;

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        SearchBox.Focus();
        Shade.Opacity = 1;
        (Sheet.Opacity, Sheet.RenderTransform) = (1, TransformOperations.Parse("scale(1)"));
        // Entran con la hoja, no después de repasar las apps: ya se estarían viendo y parpadearían.
        var hadApps = _model.Apps.Count > 0;
        if (Motion.IsEnabled && hadApps) Dispatcher.UIThread.Post(Arrive, DispatcherPriority.Loaded);
        await _model.LoadAsync();
        if (Motion.IsEnabled && !hadApps) Dispatcher.UIThread.Post(Arrive, DispatcherPriority.Loaded);
    }

    // Los iconos entran del centro hacia fuera. Lo mueve el hilo que dibuja, así que da igual cuántos sean.
    private void Arrive()
    {
        const int longest = 130;
        var middle = new Point(Grid.Bounds.Width / 2, Grid.Bounds.Height / 2);
        var far = Math.Max(1, Math.Sqrt(middle.X * middle.X + middle.Y * middle.Y));
        foreach (var icon in Grid.GetRealizedContainers())
        {
            var away = icon.Bounds.Center - middle;
            Glide.Grow(icon, (int)(longest * Math.Sqrt(away.X * away.X + away.Y * away.Y) / far), Speed);
        }
    }

    private readonly long _born = Environment.TickCount64;
    private bool _returned;

    // Si al abrirse sale también el menú Inicio, le quitaría el sitio: se cierra ese y sigue el lanzador.
    private async void OnLost()
    {
        if (_leaving || _isAsking) return;
        if (!_returned && Environment.TickCount64 - _born < 1500)
        {
            await Task.Delay(80);
            if (IsActive) return;
            if (KeySender.IsStartOpen)
            {
                _returned = true;
                Services.Log.Write("El menú Inicio ha salido junto al lanzador y se ha cerrado");
                // Mientras se está abriendo no hace caso de Escape: se insiste hasta que se va.
                const int tries = 15;
                for (var i = 0; i < tries && !_leaving && KeySender.IsStartOpen; i++)
                {
                    KeySender.CloseStart();
                    await Task.Delay(150);
                }
                if (!_leaving) Activate();
                return;
            }
        }
        if (!IsUsedElsewhere()) Leave();
    }

    // Con varias pantallas, usar otra no lo cierra. Si lo que sale delante está en esta, sí: quedaría tapado.
    private bool IsUsedElsewhere()
    {
        var (x, y, _) = Core.Monitor.Pointer;
        if (_screen is not { Area: var area } || x >= area.Left && x < area.Right && y >= area.Top && y < area.Bottom) return false;
        var front = OpenWindows.Foreground;
        return OpenWindows.IsDesktop(front) || OpenWindows.AreaOf(front) is { } box && !_screen.Holds(box);
    }

    public async void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        _model.SaveFolderName();
        _model.Stop();
        _turn.Stop();
        _place.Stop();
        FolderPlace.IsVisible = false;
        Shade.Opacity = 0;
        (Sheet.Opacity, Sheet.RenderTransform) = (0, TransformOperations.Parse("scale(1.12)"));
        if (Motion.IsEnabled) await Task.Delay(Lasts(180));
        Close();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_model.Opened is not null || _model.Marked is not null)
        {
            if (OnKeyInGrid(e)) e.Handled = true;
            if (e.Handled || _model.Opened is not null) return;
        }
        else if (e.Key == Key.Down && !_model.IsSearching)
        {
            _model.Mark(0, 1);
            e.Handled = true;
            return;
        }
        var turn = e.Key switch { Key.PageDown => 1, Key.PageUp => -1, Key.Right when !_model.IsSearching => 1, Key.Left when !_model.IsSearching => -1, _ => 0 };
        if (turn != 0) _model.Turn(turn);
        else if (e.Key == Key.Escape) Leave();
        else if (e.Key == Key.Enter && _model.HasSum && e.Source is TextBox) CopySum();
        else if (e.Key is Key.Down or Key.Up && _model.IsSearching && Step(e.Key == Key.Down ? 1 : -1)) { }
        else if (e.Key == Key.Enter && _model.Apps.Count == 0 && _model.Finds.Count > 0 && e.Source is TextBox) Use(_model.Finds[0]);
        else if (e.Key == Key.Enter && _model.Apps.Count > 0 && e.Source is TextBox) Start(_model.Apps[0], e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift));
        else
        {
            // Con algo de la lista marcado, seguir escribiendo es seguir buscando.
            if (e.Source is Button { DataContext: LaunchpadFind } && e.Key is not (Key.Enter or Key.Tab)) SearchBox.Focus();
            return;
        }
        e.Handled = true;
    }

    // Con un icono marcado o una carpeta abierta, las flechas se mueven entre iconos.
    private bool OnKeyInGrid(KeyEventArgs e)
    {
        if (e.Source == FolderTitle)
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return false;
            _model.SaveFolderName();
            FolderPanel.Focus();
            SearchBox.Focus();
            return true;
        }
        if (e.Key == Key.Escape)
        {
            if (_model.Opened is null) return false;
            _model.Open(null);
            return true;
        }
        if (e.Key == Key.Enter && _model.Marked is { } marked) { Start(marked, e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)); return true; }
        var (across, down) = e.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
        if (across == 0 && down == 0) return false;
        _model.Mark(across, down);
        return true;
    }

    // De la caja de buscar a la lista de debajo, y vuelta.
    private bool Step(int by)
    {
        var rows = FindsList.GetVisualDescendants().OfType<Button>().ToList();
        var next = rows.FindIndex(b => b.IsFocused) + by;
        if (next >= rows.Count || next < -1) return false;
        if (next < 0) SearchBox.Focus();
        else rows[next].Focus(NavigationMethod.Directional);
        return true;
    }

    private void OnFind(object? sender, RoutedEventArgs e) => Use((LaunchpadFind)((Control)sender!).DataContext!);

    private void Use(LaunchpadFind find)
    {
        find.Run();
        Leave();
    }

    private async void CopySum()
    {
        if (Clipboard is { } clipboard) await clipboard.SetTextAsync(_model.PlainSum);
        Leave();
    }

    private static LaunchpadFind? FindAt(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
            if (visual is Button { DataContext: LaunchpadFind find }) return find;
        return null;
    }

    private static LaunchpadApp? AppAt(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
            if (visual is Border { DataContext: LaunchpadApp app } border && border.Classes.Contains("launch")) return app;
        return null;
    }

    // Los botones y el buscador se quedan con sus propias pulsaciones; aquí llegan los iconos y el fondo.
    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        (_pressed, _start, _pressedAt) = (AppAt(e.Source), e.GetPosition(this), Environment.TickCount64);
        if (_pressed is null && FindAt(e.Source) is { File: { } file } && e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            var show = new MenuItem { Header = "Mostrar en su carpeta", Icon = BarPanel.Line(Icons.Folder) };
            show.Click += (_, _) => { Task.Run(() => Shell.ShowInExplorer(file)); Leave(); };
            new ContextMenu { Items = { show } }.Open((Control)e.Source!);
            return;
        }
        _isOutside = _pressed is null && _model.Opened is not null && !IsOver(FolderPanel, _start);
        // En el vacío no se cierra: solo con Escape, la tecla Windows o su botón. Arrastrarlo pasa de página.
        _isSwiping = _pressed is null && _model.Opened is null && e.Source is not Avalonia.Controls.Primitives.Thumb;
        if (_pressed is null) return;
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) { OpenMenu(_pressed, (Control)e.Source!); _pressed = null; return; }
        e.Pointer.Capture(this); // al reordenar, el icono pulsado deja de estar debajo del ratón
    }

    private bool _isOutside, _isSwiping, _isAsking;
    private double _wheel;
    private long _turnedAt;

    private bool IsOver(Control control, Point at, double around = 0) => control.TranslatePoint(default, this) is { } corner && new Rect(corner, control.Bounds.Size).Inflate(around).Contains(at);

    // La rueda va a saltos y el panel táctil, a poquitos: un gesto pasa una sola página.
    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        const int pause = 260;
        if (_model.Opened is not null) return;
        var now = Environment.TickCount64;
        if (now - _turnedAt < pause) { _wheel = 0; return; }
        _wheel += e.Delta.Y + e.Delta.X;
        if (Math.Abs(_wheel) < 0.9) return;
        _model.Turn(_wheel < 0 ? 1 : -1);
        (_wheel, _turnedAt) = (0, now);
    }

    private readonly DispatcherTimer _place = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private LaunchpadApp? _onto;
    private int _cell = -1;

    private void OnMove(Point at)
    {
        _last = at;
        if (_pressed is null) return;
        if (!_dragging)
        {
            // Mientras se busca no se ven todas y ordenar no tendría sentido.
            // Un clic rápido en el panel táctil mueve algo el puntero: para ordenar hay que mantener pulsado, o llevarlo lejos.
            var far = Point.Distance(at, _start);
            if (_model.Opened is null && !_model.IsWhole || far < DragDistance || far < 3 * DragDistance && Environment.TickCount64 - _pressedAt < HoldTime) return;
            _dragging = _pressed.IsMoving = Ghost.IsVisible = true;
            _model.Marked = null;
            (GhostIcon.Source, GhostFolder.Icons, GhostFolder.IsVisible) = (_pressed.Icon.Image, _pressed.Minis, _pressed.IsFolder);
            Ghost.Width = Ghost.Height = _model.IconSide * 1.1;
        }
        Canvas.SetLeft(Ghost, at.X - Ghost.Width / 2);
        Canvas.SetTop(Ghost, at.Y - Ghost.Height / 2);
        if (_model.Opened is not null)
        {
            const double away = 14;
            if (!IsOver(FolderPanel, at, away)) { _model.TakeOut(_pressed); return; } // sale de la carpeta y sigue en la mano
            if (CellAt(InsideList, _model.InsideColumns, (_model.Inside.Count + _model.InsideColumns - 1) / _model.InsideColumns, at) is { } spot) _model.PlaceInside(_pressed, spot.Cell);
            return;
        }
        var edge = at.X < EdgeWidth || at.X > Bounds.Width - EdgeWidth;
        if (edge != _turn.IsEnabled) _turn.IsEnabled = edge;
        if (edge || CellAt(Grid, _model.Columns, _model.Rows, at) is not { } found) { Aim(null, -1); return; }
        // Encima de un icono se juntan; a su lado, le hace sitio.
        var under = _model.Apps.ElementAtOrDefault(found.Cell);
        if (under == _pressed) Aim(null, -1);
        else if (under is not null && !_pressed.IsFolder && found.IsOnIcon) Aim(under, -1);
        else Aim(null, found.Cell);
    }

    private (int Cell, bool IsOnIcon)? CellAt(Control grid, int columns, int rows, Point at)
    {
        if (this.TranslatePoint(at, grid) is not { } inside || inside.X < 0 || inside.Y < 0 || inside.X >= grid.Bounds.Width || inside.Y >= grid.Bounds.Height) return null;
        var (width, height) = (grid.Bounds.Width / columns, grid.Bounds.Height / rows);
        var (column, row) = ((int)(inside.X / width), (int)(inside.Y / height));
        const double name = 26, part = 0.42;
        var middle = new Point((column + 0.5) * width, (row + 0.5) * height - (_model.ShowNames ? name / 2 : 0));
        return (row * columns + column, Math.Abs(inside.X - middle.X) < _model.IconSide * part && Math.Abs(inside.Y - middle.Y) < _model.IconSide * part);
    }

    private void Aim(LaunchpadApp? onto, int cell)
    {
        if (onto != _onto)
        {
            if (_onto is not null) _onto.IsTarget = false;
            _onto = onto;
            if (onto is not null) onto.IsTarget = true;
        }
        if (cell == _cell) return;
        _cell = cell;
        // Espera un momento: al ir hacia un icono se pasa por el borde de su sitio, y no tiene que apartarse.
        _place.Stop();
        if (cell >= 0) _place.Start();
    }

    private void PlaceNow()
    {
        _place.Stop();
        if (_cell >= 0 && _pressed is not null) _model.Place(_pressed, _cell);
        _cell = -1;
    }

    private void TurnWhileDragging()
    {
        var before = _model.Page;
        _model.Turn(_last.X < EdgeWidth ? -1 : 1);
        if (_model.Page != before) _model.Place(_pressed!, _last.X < EdgeWidth ? _model.Columns * _model.Rows - 1 : 0);
    }

    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        e.Pointer.Capture(null);
        var (app, at) = (_pressed, e.GetPosition(this));
        _pressed = null;
        if (app is null)
        {
            const double swipe = 90;
            if (_isOutside) { _model.SaveFolderName(); _model.Open(null); }
            else if (_isSwiping && Math.Abs(at.X - _start.X) is var across && across > swipe && across > 2 * Math.Abs(at.Y - _start.Y)) _model.Turn(at.X < _start.X ? 1 : -1);
            _isOutside = _isSwiping = false;
            return;
        }
        if (!_dragging) { Start(app); return; }
        _turn.Stop();
        _dragging = app.IsMoving = Ghost.IsVisible = false;
        if (_model.Opened is not null) { _model.SaveInside(); return; }
        var onto = _onto;
        if (onto is null && _cell >= 0) _model.Place(app, _cell);
        Aim(null, -1);
        if (onto is not null) _model.Join(app, onto);
        else _model.SaveOrder();
    }

    private void Start(LaunchpadApp app, bool asAdmin = false)
    {
        if (app.IsFolder) _model.Open(app);
        else Open(app, asAdmin);
    }

    private static bool CanUninstall(LaunchItem item) => PackageFamily.Of(item.Path) is not null || ApplicationsViewModel.OwnerOf(item.Path, Services.Programs.List()) is not null;

    private async void OpenMenu(LaunchpadApp app, Control over)
    {
        var menu = new ContextMenu();
        MenuItem Add(string icon, string text, Action action)
        {
            var item = new MenuItem { Header = text, Icon = BarPanel.Line(icon) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        if (app.IsFolder)
        {
            Add(Icons.Folder, "Abrir", () => _model.Open(app));
            Add(Icons.Code, "Cambiar el nombre", () => { _model.Open(app); Dispatcher.UIThread.Post(() => { FolderTitle.Focus(); FolderTitle.SelectAll(); }, DispatcherPriority.Background); });
            Add(Icons.Undo, "Mover al principio", () => _model.MoveFirst(app));
            Add(Icons.Close, "Deshacer la carpeta", () => _model.Dissolve(app));
            menu.Open(over);
            return;
        }
        var (path, fromStore) = (app.Item.Path, app.Item.Path.StartsWith(StoreApps.Prefix, StringComparison.OrdinalIgnoreCase));
        var (canUninstall, starts, isPinned, target) = await Task.Run(() => (!Core.Apps.IsSystem(app.Item) && CanUninstall(app.Item), StartsAlone(app.Item), DockWindow.HasPin(path), fromStore ? "" : Core.Apps.TargetOf(path)));
        if (_leaving) return;
        Add(Icons.Add, "Abrir", () => Open(app));
        if (!fromStore) Add(Icons.Shield, "Abrir como administrador", () => Open(app, asAdmin: true));
        menu.Items.Add(new Separator());
        var place = DockSettings.Load(Services.DockFile).IsBar ? "la barra" : "el dock";
        if (_canPin && isPinned) Add(Icons.Unpin, place == "el dock" ? "Quitar del dock" : "Quitar de la barra", () => DockWindow.RemovePin(path));
        else if (_canPin) Add(Icons.Pin, $"Mantener en {place}", () => DockWindow.AddPin(path));
        Add(Icons.Power, starts ? "No abrir al iniciar Windows" : "Abrir al iniciar Windows", () => SetStart(app.Item, !starts));
        var kinds = Add(Icons.Widgets, "Categoría", () => { });
        foreach (var kind in AppCategories.All.Append(""))
        {
            var item = new MenuItem { Header = kind.Length == 0 ? "Ninguna" : kind, Icon = _model.KindOf(app.Item) == kind ? BarPanel.Line(Icons.Check) : null };
            item.Click += (_, _) => _model.SetKind(app, kind);
            kinds.Items.Add(item);
        }
        if (_model.FolderOf(app) is not null) Add(Icons.Folder, "Sacar de la carpeta", () => _model.TakeOut(app));
        Add(Icons.Undo, "Mover al principio", () => _model.MoveFirst(app));
        menu.Items.Add(new Separator());
        if (!fromStore) Add(Icons.Eye, "Mostrar ubicación", () => { Task.Run(() => Shell.ShowInExplorer(File.Exists(target) ? target : path)); Leave(); });
        Add(Icons.Info, "Información", () => { Leave(); if (fromStore) Desktop.OpenSettings("ms-settings:appsfeatures"); else OpenWindows.ShowProperties(File.Exists(target) ? target : path); });
        menu.Items.Add(new Separator());
        Add(Icons.Close, "Eliminar de Launchpad", () => _model.Hide(app));
        if (canUninstall) Add(Icons.Trash, "Desinstalar…", () => Uninstall(app));
        menu.Open(over);
    }

    private static bool StartsAlone(LaunchItem item)
    {
        try { return StartsWith.ForThisPc(Services.Registry).Has(item); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static void SetStart(LaunchItem item, bool starts) => Task.Run(() =>
    {
        try
        {
            StartsWith.ForThisPc(Services.Registry).Set(item, starts);
            Services.Log.Write($"{item.Name} {(starts ? "se abre" : "ya no se abre")} al iniciar Windows");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or System.Runtime.InteropServices.COMException) { Services.Log.Write($"No se ha podido cambiar el inicio de {item.Name}: {e.Message}"); }
    });

    // Programas que no están en el menú Inicio, como los que no se instalan.
    private async void OnAdd(object? sender, RoutedEventArgs e)
    {
        _isAsking = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Elige un programa", AllowMultiple = true, FileTypeFilter = [new("Programas") { Patterns = ["*.exe", "*.lnk", "*.url", "*.bat", "*.cmd"] }] });
            var paths = files.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().ToList();
            if (paths.Count > 0) await _model.AddAsync(paths);
        }
        finally { _isAsking = false; }
        Activate();
    }

    // Lo hace la página de Aplicaciones, que antes pregunta y después recoge lo que deje.
    private void Uninstall(LaunchpadApp app)
    {
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--page", MainViewModel.Uninstall + app.Item.Path]) { UseShellExecute = false })?.Dispose();
        Leave();
    }

    private static MenuFlyout PowerMenu()
    {
        static MenuItem Item(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            return item;
        }
        return new MenuFlyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Items =
            {
                Item("Bloquear", Desktop.Lock), Item("Suspender", Desktop.Sleep),
                Item("Reiniciar", () => Desktop.PowerOff(restart: true)),
                Item("Apagar", () => Desktop.PowerOff(restart: false)),
            },
        };
    }

    private void Open(LaunchpadApp app, bool asAdmin = false)
    {
        _ = Task.Run(() =>
        {
            try { Services.Open(app.Item, asAdmin); }
            catch (Exception e) when (e is FileNotFoundException or Win32Exception) { Services.Log.Write($"Error al abrir {app.Name}: {e.Message}"); }
        });
        Leave();
    }
}
