using System.Globalization;
using Avalonia;

namespace Axentra;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // La interfaz está en español: fechas y decimales también, aunque Windows use otro idioma.
        if (CultureInfo.CurrentCulture.TwoLetterISOLanguageName != "es")
            CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("es-ES");

        if (!Recovery.MayOpen(args)) return;
        var app = AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
        // Para equipos cuyo controlador gráfico deja la ventana en negro.
        if (args.Contains("--software"))
            app = app.With(new Win32PlatformOptions
            {
                RenderingMode = [Win32RenderingMode.Software],
                CompositionMode = [Win32CompositionMode.RedirectionSurface],
            });
        app.StartWithClassicDesktopLifetime(args);
    }
}
