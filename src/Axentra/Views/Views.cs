using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Avalonia;
using Avalonia.Controls;

namespace Axentra.Views;

public partial class AboutView : UserControl { public AboutView() => InitializeComponent(); }
public partial class ApplicationsView : UserControl { public ApplicationsView() => InitializeComponent(); }
public partial class CleaningView : UserControl { public CleaningView() => InitializeComponent(); }
public partial class HomeView : UserControl { public HomeView() => InitializeComponent(); }
public partial class PerformanceView : UserControl { public PerformanceView() => InitializeComponent(); }
public partial class PrivacyView : UserControl { public PrivacyView() => InitializeComponent(); }
public partial class ProcessesView : UserControl { public ProcessesView() => InitializeComponent(); }
public partial class StartupView : UserControl { public StartupView() => InitializeComponent(); }
public partial class AppearanceView : UserControl
{
    public AppearanceView() => InitializeComponent();

    private async void OnMeasure(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        (SpeedButton.IsEnabled, SpeedText.Text) = (false, "Midiendo…");
        SpeedText.Text = await FrameRate.MeasureAsync();
        SpeedButton.IsEnabled = true;
    }
}
public partial class LauncherView : UserControl { public LauncherView() => InitializeComponent(); }
public partial class KeyboardView : UserControl
{
    public KeyboardView()
    {
        InitializeComponent();
        // Mientras un atajo espera sus teclas nuevas, no hacen otra cosa.
        AddHandler(KeyDownEvent, (_, e) => (DataContext as ViewModels.KeyboardViewModel)?.Shortcuts.FirstOrDefault(i => i.IsWaiting)?.Press(e), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // En ventanas estrechas los nombres no caben en seis columnas.
        Choices.SizeChanged += (_, e) => { if (Choices.ItemsPanelRoot is Avalonia.Controls.Primitives.UniformGrid grid) grid.Columns = e.NewSize.Width < 780 ? 4 : 6; };
        // Al elegir una tecla, lo que puede hacer sale debajo del dibujo y tiene que verse.
        Choices.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && Choices.IsVisible) Avalonia.Threading.Dispatcher.UIThread.Post(() => KeyboardCard.BringIntoView(), Avalonia.Threading.DispatcherPriority.Background);
        };
    }
}
public partial class SpaceView : UserControl { public SpaceView() => InitializeComponent(); }
public partial class DateView : UserControl { public DateView() => InitializeComponent(); }
public partial class SettingsView : UserControl { public SettingsView() => InitializeComponent(); }

public partial class MainWindow : Window
{
    private static readonly Geometry Single = Geometry.Parse("M4,0 H10 V6 M6,10 H0 V4"), Double = Geometry.Parse("M6,0 V4 H10 M4,10 V6 H0");

    public MainWindow()
    {
        InitializeComponent();
        MaximizeIcon.Data = Single;
        Classes.Set("motion", Motion.IsEnabled);
        Opened += (_, _) => FitToScreen();
        Menu.LayoutUpdated += (_, _) => PlaceSlab();
        Opened += (_, _) => { if (TryGetPlatformHandle() is { } handle) { Core.OpenWindows.ObeyDock(handle.Handle); Backdrop.Own = handle.Handle; } };
        Win32Properties.AddWndProcHookCallback(this, (nint window, uint message, nint w, nint l, ref bool handled) =>
        {
            const uint settingChanged = 0x1A;
            const nint freeArea = 0x2F;
            if (message == settingChanged && w == freeArea) Avalonia.Threading.Dispatcher.UIThread.Post(() => Core.OpenWindows.FillFree(window));
            return 0;
        });
        // El cristal enseña el trozo de fondo que tiene detrás: al mover la ventana cambia.
        FitBack();
        SeeBehind();
        PositionChanged += (_, _) => { Backing.InvalidateVisual(); Side.InvalidateVisual(); };
        var wallpaper = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        wallpaper.Tick += (_, _) => { if (Backdrop.Own == 0 || Core.OpenWindows.IsSeen(Backdrop.Own)) { ReadWallpaper(); CheckBlur(); if (WallpaperAccent.IsOn) _ = FollowColorAsync(); } };
        Opened += (_, _) => { ReadWallpaper(); wallpaper.Start(); Avalonia.Threading.DispatcherTimer.RunOnce(CheckBlur, TimeSpan.FromMilliseconds(700)); };
        PointerPressed += OnFreePress;
        // Escondida no hace falta mirar el fondo.
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && !IsVisible) wallpaper.Stop(); };
    }

    private double _slab = double.NaN;

    // El color de la sección elegida resbala de una a otra. Se mira en cada recolocación, que es también cuando cambia la elegida.
    private void PlaceSlab()
    {
        if (Menu.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("active")) is not { Bounds.Height: > 0 } chosen || chosen.TranslatePoint(default, Menu) is not { } at) return;
        if (at.Y == _slab && Slab.Height == chosen.Bounds.Height) return;
        var isFirst = double.IsNaN(_slab) || !Motion.IsEnabled;
        Slab.Transitions = isFirst ? null : [new Avalonia.Animation.TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(260), Easing = new SpringEasing() }];
        (_slab, Slab.Height, Slab.IsVisible) = (at.Y, chosen.Bounds.Height, true);
        Slab.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(FormattableString.Invariant($"translateY({at.Y}px)"));
    }

    // Con la barra o el dock puestos lo miran ellos: aquí solo se lee el que hayan guardado.
    private static async Task FollowColorAsync()
    {
        if (!Dock.DockControl.IsRunning) await WallpaperAccent.CheckAsync();
        if (WallpaperAccent.IsOn && WallpaperAccent.Load()) Accents.Apply(WallpaperAccent.Id);
    }

    private void ReadWallpaper()
    {
        SeeBehind();
        if (!LiquidGlass.IsReal(this) && Screens.ScreenFromWindow(this) is { } screen) _ = Backdrop.CheckAsync(screen.Bounds);
    }

    /// <summary>Detrás del cristal se ve lo que hay de verdad, desenfocado por Windows. Si Windows no puede, una copia del fondo de escritorio.</summary>
    public void SeeBehind()
    {
        // Con un material elegido, Mica, que es la de Windows para las ventanas grandes y gasta menos; el liso no enseña nada.
        Materials.Load(Core.DockSettings.Load(Services.DockFile));
        var canSee = !_isBlank && Glass.IsLiquid && Core.Desktop.BlursBehind(Services.Registry) && Materials.Panels is not { IsSolid: true };
        WindowTransparencyLevel[] wanted = !canSee ? [WindowTransparencyLevel.None] : Materials.Panels is null ? [WindowTransparencyLevel.AcrylicBlur] : [WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur];
        if (!TransparencyLevelHint.SequenceEqual(wanted)) TransparencyLevelHint = wanted;
    }

    private bool _isBlank, _isReal;

    // Hay gráficas con las que Windows dice que desenfoca y pinta negro: entonces solo se ve el tinte, igual en todas partes. Se mira en la franja que queda a la izquierda del menú.
    private void CheckBlur()
    {
        if (_isReal || !LiquidGlass.IsReal(this) || !IsActive || WindowState == WindowState.Minimized) return;
        const int points = 12, near = 3;
        var (from, to) = (Backing.PointToScreen(new(3, Bounds.Height * 0.3)), Backing.PointToScreen(new(7, Bounds.Height * 0.9)));
        if (Core.ScreenPicture.Read(new() { Left = from.X, Top = from.Y, Right = to.X, Bottom = to.Y }, 1, points) is not { } seen) return;
        var tint = Backing.RealTint;
        _isBlank = Enumerable.Range(0, points).All(i => Math.Abs(seen[4 * i] - tint.B) <= near && Math.Abs(seen[4 * i + 1] - tint.G) <= near && Math.Abs(seen[4 * i + 2] - tint.R) <= near);
        _isReal = !_isBlank;
        if (!_isBlank) return;
        Services.Log.Write("Windows no desenfoca lo que hay detrás de la ventana en este equipo");
        ReadWallpaper();
    }

    private IDisposable? _back;

    private void FitBack()
    {
        _back?.Dispose();
        _back = null;
        if (LiquidGlass.IsReal(this)) Background = Brushes.Transparent;
        else _back = this.Bind(BackgroundProperty, this.GetResourceObservable("Bg"));
        Backing.InvalidateVisual();
        Side.InvalidateVisual();
    }

    // En portátiles con poca pantalla la ventana nace más pequeña para que la barra de título siempre se vea.
    private void FitToScreen()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen) return;
        var (area, scale) = (screen.WorkingArea, screen.Scaling);
        var (maxWidth, maxHeight) = (area.Width / scale - 32, area.Height / scale - 32);
        if (Width <= maxWidth && Height <= maxHeight) return;
        (MinWidth, MinHeight) = (Math.Min(MinWidth, maxWidth), Math.Min(MinHeight, maxHeight));
        (Width, Height) = (Math.Min(Width, maxWidth), Math.Min(Height, maxHeight));
        Position = new PixelPoint(area.X + (int)((area.Width - Width * scale) / 2), area.Y + (int)((area.Height - Height * scale) / 2));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActualTransparencyLevelProperty && Backing is not null)
        {
            FitBack();
            Services.Log.Write(ActualTransparencyLevel == WindowTransparencyLevel.Mica ? "La ventana usa Mica" : LiquidGlass.IsReal(this) ? "La ventana enseña lo que tiene detrás" : "La ventana enseña una copia del fondo de escritorio");
        }
        // En pantallas bajas el menú necesita ese sitio.
        if (change.Property == ClientSizeProperty) Classes.Set("short", ClientSize.Height < 810);
        if (change.Property == WindowStateProperty && MaximizeIcon is not null) MaximizeIcon.Data = WindowState == WindowState.Maximized ? Double : Single;
    }

    // Se mueve desde cualquier sitio donde no haya nada que pulsar. Con el dedo eso ya desplaza la página.
    private void OnFreePress(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || e.ClickCount > 1 || e.Pointer.Type != PointerType.Mouse || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().Any(v => v is Button or TextBox or SelectableTextBlock or RangeBase or Thumb or ListBoxItem or ComboBox or CheckBox) == true) return;
        BeginMoveDrag(e);
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object? sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
