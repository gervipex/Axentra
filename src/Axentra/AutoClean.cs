using Axentra.Core;
using Axentra.Dock;

namespace Axentra;

/// <summary>La limpieza que se hace sola. La abre una tarea de Windows, borra, avisa y se cierra.</summary>
public static class AutoClean
{
    public const string Argument = "--limpiar";
    private const string TaskName = "Axentra Limpieza";

    public static CleanPlan Plan => SharedFile.Load<CleanPlan>(Services.CleanFile);

    /// <summary>Devuelve false si este Windows no deja programarla.</summary>
    public static bool Set(string every)
    {
        if (every == CleanPlan.Never) LogonTask.Remove(TaskName);
        else if (!CleanTask.Set(TaskName, Environment.ProcessPath!, Argument, every, DateTime.Now.AddDays(1))) return false;
        SharedFile.Change<CleanPlan>(Services.CleanFile, p => p.Every = every);
        return true;
    }

    /// <summary>Hace ahora la que se quedó esperando a que acabara un juego.</summary>
    public static void Settle()
    {
        if (Plan is not { IsOwed: true } plan) return;
        SharedFile.Change<CleanPlan>(Services.CleanFile, p => p.IsOwed = false);
        if (plan.Every != CleanPlan.Never) System.Diagnostics.Process.Start(Environment.ProcessPath!, Argument)?.Dispose();
    }

    /// <summary>Quita la tarea al desinstalar. Lo elegido se queda guardado.</summary>
    public static void Remove() => LogonTask.Remove(TaskName);

    public static async void Run(Action quit)
    {
        try
        {
            // En mitad de un juego no se usa el disco: la barra o el dock la abren otra vez al acabar.
            if (DockControl.IsRunning && Games.IsGame(OpenWindows.Foreground))
            {
                SharedFile.Change<CleanPlan>(Services.CleanFile, p => p.IsOwed = true);
                quit();
                return;
            }
            var result = await Task.Run(() => CleanPlan.Run((target, one) =>
                Services.Log.Write($"Limpieza automática de {target.Title}: {Format.Bytes(one.Bytes)}, {Format.Count(one.Files, "archivo", "archivos")}, {one.Skipped} en uso")));
            SharedFile.Change<CleanPlan>(Services.CleanFile, p => (p.Last, p.Freed, p.IsOwed) = (DateTime.Now, result.Bytes, false));
            const long little = 10 << 20; // por tan poco no se molesta
            if (result.Bytes >= little && await TellAsync(result.Bytes)) return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Write($"Error en la limpieza automática: {e.Message}"); }
        quit();

        // En mitad de un juego o un vídeo no se enseña: queda apuntado en Limpieza.
        async Task<bool> TellAsync(long bytes)
        {
            if (Core.Monitor.All().FirstOrDefault(m => m.IsPrimary) is not { } screen || OpenWindows.CoversScreen(OpenWindows.Foreground, screen.Area)) return false;
            await Backdrop.CheckAsync(new(screen.Area.Left, screen.Area.Top, screen.Area.Width, screen.Area.Height));
            var dock = DockSettings.Load(Services.DockFile);
            var isBelow = !dock.Enabled || dock.IsBar;
            var notice = new Notice(Notice.Own, "", "Axentra", $"He liberado {Format.Bytes(bytes)}", "La limpieza automática ha borrado archivos temporales que ya no hacían falta.", DateTime.Now, "", "", "", false);
            var toast = NoticeToast.Show(notice, screen, isBelow ? dock.IsBar ? dock.BarTall : DockSettings.NormalBar : null, isBelow ? screen.Work.Bottom : screen.Work.Top,
                () => System.Diagnostics.Process.Start(Environment.ProcessPath!, "--page limpieza")?.Dispose());
            toast.Closed += (_, _) => quit();
            return true;
        }
    }
}
