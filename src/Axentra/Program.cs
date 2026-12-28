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

        Recovery.WaitForLast(args);
        var app = AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
        // Lo que guarda la tarjeta gráfica entre un dibujo y otro: a la barra, que es pequeña, le sobra con mucho menos.
        if (args.Contains(Dock.DockControl.Argument)) app = app.With(new SkiaOptions { MaxGpuResourceSizeBytes = 12 << 20 });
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
