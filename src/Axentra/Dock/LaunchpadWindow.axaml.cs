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
        Sheet.Margin = new(60, 40);
        DataContext = _model;
        if (Motion.IsEnabled)
        {
            Sheet.Transitions =
            [
                new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(130), Easing = new CubicEaseOut() },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() },
            ];
            Grid.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(240), Easing = new SpringEasing() }];
            Classes.Add("lively");
        }
        if (Motion.IsEnabled) Shade.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(140) }];
        Grid.SizeChanged += (_, e) => _model.GridHeight = e.NewSize.Height;
        _model.PropertyChanged += OnModelChanged;
        PowerButton.Flyout = PowerMenu();
        SumButton.Click += (_, _) => CopySum();
        BackButton.Click += (_, _) => Leave();
        // Antes que el buscador, que tiene el foco y se quedaría con las flechas.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        PointerPressed += OnPress;
        PointerMoved += (_, e) => OnMove(e.GetPosition(this));
        PointerReleased += OnRelease;
        PointerWheelChanged += (_, e) => _model.Turn(e.Delta.Y + e.Delta.X < 0 ? 1 : -1);
        Deactivated += (_, _) => OnLost();
        _turn.Tick += (_, _) => TurnWhileDragging();
        ShowShade();
        if (screen is not { Area: var area }) return;
        Position = new PixelPoint(area.Left, area.Top); // a pantalla completa ocupa la pantalla en la que nace
        var bounds = new PixelRect(area.Left, area.Top, area.Width, area.Height);
        // Con un fondo animado, lo que se ve ahora mismo.
        Shade.Behind = (Backdrop.IsLiveOn(bounds) ? Backdrop.Capture(bounds, 8, 9f) : null) ?? Backdrop.Mist?.On(bounds);
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchpadModel.Darkness)) ShowShade();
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
            Glide.Grow(icon, (int)(longest * Math.Sqrt(away.X * away.X + away.Y * away.Y) / far));
        }
    }

    private readonly long _born = Environment.TickCount64;
    private bool _returned;

    // Si al abrirse sale también el menú Inicio, le quitaría el sitio: se cierra ese y sigue el lanzador.
    private async void OnLost()
    {
        if (_leaving) return;
        if (!_returned && Environment.TickCount64 - _born < 1500)
        {
            await Task.Delay(80);
            if (IsActive) return;
            if (KeySender.IsStartOpen)
            {
                _returned = true;
                Services.Log.Write("El menú Inicio ha salido junto al lanzador y se ha cerrado");
                KeySender.CloseStart();
                await Task.Delay(150);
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
        _model.Stop();
        _turn.Stop();
        Shade.Opacity = 0;
        (Sheet.Opacity, Sheet.RenderTransform) = (0, TransformOperations.Parse("scale(1.12)"));
        if (Motion.IsEnabled) await Task.Delay(180);
        Close();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var turn = e.Key switch { Key.PageDown => 1, Key.PageUp => -1, Key.Right when !_model.IsSearching => 1, Key.Left when !_model.IsSearching => -1, _ => 0 };
        if (turn != 0) _model.Turn(turn);
        else if (e.Key == Key.Escape) Leave();
        else if (e.Key == Key.Enter && _model.HasSum && e.Source is TextBox) CopySum();
        else if (e.Key is Key.Down or Key.Up && _model.IsSearching && Step(e.Key == Key.Down ? 1 : -1)) { }
        else if (e.Key == Key.Enter && _model.Apps.Count == 0 && _model.Finds.Count > 0 && e.Source is TextBox) Use(_model.Finds[0]);
        else if (e.Key == Key.Enter && _model.Apps.Count > 0 && e.Source is TextBox) Open(_model.Apps[0], e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift));
        else
        {
            // Con algo de la lista marcado, seguir escribiendo es seguir buscando.
            if (e.Source is Button { DataContext: LaunchpadFind } && e.Key is not (Key.Enter or Key.Tab)) SearchBox.Focus();
            return;
        }
        e.Handled = true;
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
        if (_pressed is null) return; // en el vacío no se cierra: solo con Escape, la tecla Windows o su botón
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) { OpenMenu(_pressed, (Control)e.Source!); _pressed = null; return; }
        e.Pointer.Capture(this); // al reordenar, el icono pulsado deja de estar debajo del ratón
    }

    private void OnMove(Point at)
    {
        _last = at;
        if (_pressed is null) return;
        if (!_dragging)
        {
            // Mientras se busca no se ven todas y ordenar no tendría sentido.
            // Un clic rápido en el panel táctil mueve algo el puntero: para ordenar hay que mantener pulsado.
            if (_model.IsSearching || Point.Distance(at, _start) < DragDistance || Environment.TickCount64 - _pressedAt < HoldTime) return;
            _dragging = _pressed.IsMoving = Ghost.IsVisible = true;
            Ghost.Source = _pressed.Icon.Image;
            Ghost.Width = Ghost.Height = _model.IconSide * 1.1;
        }
        Canvas.SetLeft(Ghost, at.X - Ghost.Width / 2);
        Canvas.SetTop(Ghost, at.Y - Ghost.Height / 2);
        var edge = at.X < EdgeWidth || at.X > Bounds.Width - EdgeWidth;
        if (edge != _turn.IsEnabled) _turn.IsEnabled = edge;
        if (edge || this.TranslatePoint(at, Grid) is not { } inside || inside.X < 0 || inside.Y < 0 || inside.X >= Grid.Bounds.Width || inside.Y >= Grid.Bounds.Height) return;
        var column = (int)(inside.X / (Grid.Bounds.Width / _model.Columns));
        var row = (int)(inside.Y / (Grid.Bounds.Height / _model.Rows));
        _model.Place(_pressed, row * _model.Columns + column);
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
        var app = _pressed;
        _pressed = null;
        if (app is null) return;
        if (!_dragging) { Open(app); return; }
        _turn.Stop();
        _dragging = app.IsMoving = Ghost.IsVisible = false;
        _model.SaveOrder();
    }

    private static bool CanUninstall(LaunchItem item) => PackageFamily.Of(item.Path) is not null || ApplicationsViewModel.OwnerOf(item.Path, Services.Programs.List()) is not null;

    private async void OpenMenu(LaunchpadApp app, Control over)
    {
        var canUninstall = !Core.Apps.IsSystem(app.Item) && await Task.Run(() => CanUninstall(app.Item));
        var menu = new ContextMenu();
        void Add(string icon, string text, Action action)
        {
            var item = new MenuItem { Header = text, Icon = BarPanel.Line(icon) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        var fromStore = app.Item.Path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal);
        Add(Icons.Add, "Abrir", () => Open(app));
        if (!fromStore) Add(Icons.Shield, "Abrir como administrador", () => Open(app, asAdmin: true));
        if (!fromStore && _canPin) Add(Icons.Pin, "Añadir al dock", () => DockWindow.AddPin(app.Item.Path));
        Add(Icons.Undo, "Mover al principio", () => _model.MoveFirst(app));
        Add(Icons.Close, "Quitar del lanzador", () => _model.Hide(app));
        if (canUninstall)
        {
            menu.Items.Add(new Separator());
            Add(Icons.Trash, "Desinstalar…", () => Uninstall(app));
        }
        menu.Open(over);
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
