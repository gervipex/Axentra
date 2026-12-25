using Avalonia.Media;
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
public partial class AppearanceView : UserControl { public AppearanceView() => InitializeComponent(); }
public partial class LauncherView : UserControl { public LauncherView() => InitializeComponent(); }
public partial class KeyboardView : UserControl { public KeyboardView() => InitializeComponent(); }
public partial class SettingsView : UserControl { public SettingsView() => InitializeComponent(); }

public partial class MainWindow : Window
{
    private static readonly Geometry Single = Geometry.Parse("M0,0 H10 V10 H0 Z"), Double = Geometry.Parse("M0,2.5 H7.5 V10 H0 Z M2.5,2.5 V0 H10 V7.5 H7.5");

    public MainWindow()
    {
        InitializeComponent();
        MaximizeIcon.Data = Single;
        Classes.Set("motion", Motion.IsEnabled);
        Opened += (_, _) => FitToScreen();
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
        if (change.Property == WindowStateProperty && MaximizeIcon is not null) MaximizeIcon.Data = WindowState == WindowState.Maximized ? Double : Single;
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object? sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
