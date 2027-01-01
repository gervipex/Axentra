using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Axentra.Core;
using Axentra.Dock;
using Axentra.ViewModels;
using Axentra.Views;

namespace Axentra;

public class App : Application
{
    private Resident? _resident; // vive lo que el programa

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    private static void CleanOldFrames()
    {
        if (!File.Exists(Services.OldFramesFile)) return;
        try { if (OldFrames.Clean(Services.OldFramesFile)) Services.Log.Write("Los FPS en los juegos se han quitado de Axentra, con su permiso de Windows"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { } // se vuelve a intentar la próxima vez
        DockControl.SetLogin(); // si solo se abría por ellos, ya no hace falta
    }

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
            SettingsViewModel.ApplyFont();
            Accents.Apply(Services.Settings.Accent);
            Controls.CrispText.Start();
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
            if ((desktop.Args ?? []).Contains(AutoClean.Argument))
            {
                desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
                AutoClean.Run(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => desktop.Shutdown()));
                base.OnFrameworkInitializationCompleted();
                return;
            }
            // "--page limpieza" abre directamente una sección.
            var index = Array.IndexOf(desktop.Args ?? [], "--page");
            var page = index >= 0 && index + 1 < desktop.Args!.Length ? desktop.Args[index + 1] : null;
            if (Resident.Show(page ?? "inicio") && Resident.Remains())
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => desktop.Shutdown());
                base.OnFrameworkInitializationCompleted();
                return;
            }
            var main = new MainViewModel();
            desktop.MainWindow = new MainWindow { DataContext = main };
            Glass.Attach(desktop.MainWindow);
            main.Start(page);
            _ = Task.Run(CleanOldFrames);
            if (Shell.WasGranted || (desktop.Args ?? []).Contains(Resident.Argument)) _resident = new((MainWindow)desktop.MainWindow, main.Show, main.Hide);
            Presence.StartWithWindow(() => Resident.Reveal(desktop.MainWindow, main), () => desktop.Shutdown());
            desktop.Exit += (_, _) => Presence.End();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
