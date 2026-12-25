using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Axentra.ViewModels;
using Axentra.Views;

namespace Axentra;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            SettingsViewModel.ApplyTheme(Services.Settings.Theme);
            var main = new MainViewModel();
            desktop.MainWindow = new MainWindow { DataContext = main };
            // "--page limpieza" abre directamente una sección.
            var index = Array.IndexOf(desktop.Args ?? [], "--page");
            main.Start(index >= 0 && index + 1 < desktop.Args!.Length ? desktop.Args[index + 1] : null);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
