using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Axentra.Dock;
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
            // Un fallo suelto se cuenta y se apunta, pero no cierra la ventana.
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                Services.Log.Write($"Error inesperado: {e.Exception}");
                if (desktop.MainWindow is not null) _ = Dialogs.Current.ShowAsync("Algo ha fallado", $"Axentra sigue abierta, pero esta acción no se ha completado: {e.Exception.Message}");
            };
            SettingsViewModel.ApplyTheme(Services.Settings.Theme);
            if ((desktop.Args ?? []).Contains(Installation.UninstallArgument))
            {
                Installation.PrepareUninstall(() => desktop.Shutdown());
                base.OnFrameworkInitializationCompleted();
                return;
            }
            if ((desktop.Args ?? []).Contains(DockControl.Argument))
            {
                desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
                new DockHost(() => desktop.Shutdown()).Start(atLogin: desktop.Args!.Contains(DockControl.LoginArgument));
                base.OnFrameworkInitializationCompleted();
                return;
            }
            var main = new MainViewModel();
            desktop.MainWindow = new MainWindow { DataContext = main };
            Glass.Attach(desktop.MainWindow);
            // "--page limpieza" abre directamente una sección.
            var index = Array.IndexOf(desktop.Args ?? [], "--page");
            main.Start(index >= 0 && index + 1 < desktop.Args!.Length ? desktop.Args[index + 1] : null);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
