using System.Diagnostics;
using System.Runtime.InteropServices;
using Axentra.Core;
using Axentra.Dock;

namespace Axentra;

/// <summary>Si lo que lleva la barra se cierra por un error, no deja el PC sin la de Windows y se vuelve a abrir solo.</summary>
public static class Recovery
{
    /// <summary>Con el número del proceso que se está cerrando: el nuevo espera a que se haya ido.</summary>
    public const string Argument = "--tras";
    private static readonly TimeSpan Enough = TimeSpan.FromMinutes(1);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterApplicationRestart(string arguments, uint flags);

    public static void Start()
    {
        const uint notAfterUpdate = 4, notAfterReboot = 8;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => OnCrash(e.ExceptionObject);
        // De los fallos que .NET no ve, como los del controlador gráfico, se encarga Windows.
        if (OperatingSystem.IsWindows()) RegisterApplicationRestart(DockControl.Again, notAfterUpdate | notAfterReboot);
    }

    private static void OnCrash(object error)
    {
        Services.Log.Write($"La barra se ha cerrado por un error: {error}");
        try
        {
            DockControl.RestoreTaskbar();
            // Si falla nada más abrirse volvería a fallar: se queda la de Windows.
            using var own = Process.GetCurrentProcess();
            if (DateTime.Now - own.StartTime < Enough) return;
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{DockControl.Again} {Argument} {own.Id}") { UseShellExecute = false })?.Dispose();
            // Windows puede tenerlo abierto un buen rato mientras prepara su informe, y el nuevo lo espera. Al salir se devuelve lo demás.
            new Thread(() => { Thread.Sleep(5000); Process.GetCurrentProcess().Kill(); }) { IsBackground = true }.Start();
            Environment.Exit(1);
        }
        catch (Exception e) { Services.Log.Write($"No se ha podido volver a abrir la barra: {e.Message}"); }
    }

    public static void WaitForLast(string[] arguments)
    {
        var index = Array.IndexOf(arguments, Argument);
        if (index < 0 || index + 1 >= arguments.Length || !int.TryParse(arguments[index + 1], out var id)) return;
        try
        {
            using var last = Process.GetProcessById(id);
            last.WaitForExit(TimeSpan.FromSeconds(20));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // ya no está
    }
}
