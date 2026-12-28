using System.Diagnostics;
using Axentra.Core;
using Axentra.Dock;

namespace Axentra;

/// <summary>Si lo que lleva la barra se cierra por un error, no deja el PC sin la de Windows y se vuelve a abrir solo.</summary>
public static class Recovery
{
    /// <summary>Con el número del proceso que se está cerrando: el nuevo espera a que se haya ido.</summary>
    public const string Argument = "--tras";
    /// <summary>La abre Windows porque ha visto que se cerraba de golpe.</summary>
    public const string AfterCrash = "--vuelve";
    private const string TaskName = "Axentra vuelve";
    private static readonly TimeSpan Enough = TimeSpan.FromMinutes(1);
    private static string LastFile => Path.Combine(Services.DataFolder, "vuelta.txt");

    public static void Start()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => OnCrash(e.ExceptionObject);
        // De los fallos que .NET no ve, como los del controlador gráfico, avisa Windows.
        _ = Quiet.RunAsync(() => LogonTask.SetAfterCrash(TaskName, Environment.ProcessPath!, $"{DockControl.Again} {AfterCrash}"));
    }

    /// <summary>Se cierra a propósito: no tiene que volver.</summary>
    public static void Forget() => LogonTask.Remove(TaskName);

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

    /// <summary>Al volver después de un fallo espera a que se vaya la de antes. False si no hay que abrirla.</summary>
    public static bool MayOpen(string[] arguments)
    {
        WaitForLast(arguments);
        if (!arguments.Contains(AfterCrash)) return true;
        const int seconds = 60;
        for (var i = 0; i < seconds * 4 && DockControl.IsRunning; i++) Thread.Sleep(250);
        if (DockControl.IsRunning || !DockControl.IsNeeded) return false; // lo que ha fallado era la ventana, o ya no se quiere
        try
        {
            var isAgain = File.Exists(LastFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(LastFile) < 2 * Enough;
            File.WriteAllText(LastFile, "");
            Services.Log.Write(isAgain ? "La barra se ha vuelto a cerrar de golpe: se deja la de Windows" : "La barra se había cerrado de golpe: se vuelve a abrir");
            if (!isAgain) return true;
            DockControl.RestoreTaskbar();
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    private static void WaitForLast(string[] arguments)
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
