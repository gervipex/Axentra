using System.Diagnostics;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Enciende y apaga la parte de Axentra que sigue al cerrar la ventana: el dock, el lanzador, las teclas y la fecha. Es otro proceso.</summary>
public static class DockControl
{
    public const string Argument = "--dock", LoginArgument = "--inicio";
    public const string RunningName = "Axentra.Dock.Abierto", ReloadName = "Axentra.Dock.Releer", QuitName = "Axentra.Dock.Salir", LauncherName = "Axentra.Dock.Lanzador";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Axentra Dock";

    /// <summary>Alguna de esas cosas está activada.</summary>
    public static bool IsNeeded => DockSettings.Load(Services.DockFile).Enabled ||
        SharedFile.Load<LauncherSettings>(Services.LauncherFile).Enabled || SharedFile.Load<KeySettings>(Services.KeysFile).Enabled || WidgetSettings.Load(Services.WidgetFile).IsAny;

    /// <summary>Lo deja funcionando con las opciones actuales, o cerrado si no hace falta. Si ya está abierto, cambia sin cerrarse.</summary>
    public static async Task ApplyAsync()
    {
        SetLogin();
        if (!IsNeeded) { await StopAsync(); return; }
        if (IsRunning && EventWaitHandle.TryOpenExisting(ReloadName, out var reload))
        {
            using (reload) reload.Set();
            return;
        }
        Start();
        for (var i = 0; i < 80 && !IsRunning; i++) await Task.Delay(100);
        if (!IsRunning) throw new InvalidOperationException("Axentra no ha podido quedarse en segundo plano. Vuelve a intentarlo.");
    }

    /// <summary>La tecla Windows abre el lanzador, con el estilo Mac o sin él.</summary>
    public static bool HasLauncher => SharedFile.Load<LauncherSettings>(Services.LauncherFile).Enabled || DockSettings.Load(Services.DockFile) is { Enabled: true, WindowsKey: true };

    /// <summary>El dock está abierto y quiere la tecla Windows.</summary>
    public static bool WantsWindowsKey
    {
        get
        {
            if (!EventWaitHandle.TryOpenExisting(LauncherName, out var wanted)) return false;
            wanted.Dispose();
            return true;
        }
    }

    public static void OpenLauncher()
    {
        if (!EventWaitHandle.TryOpenExisting(LauncherName, out var open)) return;
        using (open) open.Set();
    }

    /// <summary>Guarda si está el estilo Mac y si está el lanzador, sin tocar nada más de lo elegido.</summary>
    public static void Save(bool macStyle, bool launcher)
    {
        DockSettings.Change(Services.DockFile, s => (s.Enabled, s.WindowsKey) = (macStyle, launcher));
        SharedFile.Change<LauncherSettings>(Services.LauncherFile, s => s.Enabled = launcher);
    }

    /// <summary>Se abre al entrar en Windows solo si hace falta.</summary>
    public static void SetLogin()
    {
        var dock = DockSettings.Load(Services.DockFile);
        var needed = dock is { Enabled: true, AtLogin: true } ||
            SharedFile.Load<LauncherSettings>(Services.LauncherFile).Enabled || SharedFile.Load<KeySettings>(Services.KeysFile).Enabled || WidgetSettings.Load(Services.WidgetFile).IsAny;
        if (!needed) RemoveLogin();
        // Windows hace esperar a los programas de su lista de inicio; una tarea sale enseguida. Si no se puede crear, se usa la lista.
        else if (LogonTask.Set(RunName, Environment.ProcessPath!, $"{Argument} {LoginArgument}")) Services.Registry.Delete(Hive.User, RunKey, RunName);
        else Services.Registry.Set(Hive.User, RunKey, RunName, $"\"{Environment.ProcessPath}\" {Argument} {LoginArgument}");
    }

    /// <summary>Si viene de una versión que usaba la lista de inicio de Windows, que es más lenta, pasa a la tarea.</summary>
    public static void UpgradeLogin()
    {
        if (Services.Registry.Get(Hive.User, RunKey, RunName) is not null) SetLogin();
    }

    /// <summary>Lo cierra y ya no se abre con Windows. Las opciones se quedan: si se vuelve a instalar Axentra, todo sigue como estaba.</summary>
    public static async Task RemoveAsync()
    {
        try { await StopAsync(); }
        finally { RemoveLogin(); }
    }

    private static void RemoveLogin()
    {
        LogonTask.Remove(RunName);
        // Sin Axentra al encender, nadie abriría los que esperan su turno.
        foreach (var left in DelayedStart.GiveBack(Services.DelayedFile, Services.Startup)) Services.Log.Write($"No se ha podido devolver a Windows el arranque de {left.Name}");
        Services.Registry.Delete(Hive.User, RunKey, RunName);
    }

    /// <summary>Axentra se abre al encender el PC, aunque sea sin ventana.</summary>
    public static bool OpensAtLogin => LogonTask.Exists(RunName) || Services.Registry.Get(Hive.User, RunKey, RunName) is not null;

    public static bool IsRunning
    {
        get
        {
            if (!Mutex.TryOpenExisting(RunningName, out var running)) return false;
            running.Dispose();
            return true;
        }
    }

    /// <summary>Con lo que se abre, y se vuelve a abrir.</summary>
    public static string Again => Environment.GetCommandLineArgs().Contains("--software") ? $"{Argument} --software" : Argument;

    public static void Start()
    {
        if (IsRunning) return;
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Again) { UseShellExecute = false })?.Dispose();
    }

    /// <summary>Lo cierra y deja la barra de Windows como estaba, aunque el dock se hubiera cerrado mal.</summary>
    public static async Task StopAsync()
    {
        Recovery.Forget();
        if (EventWaitHandle.TryOpenExisting(QuitName, out var quit))
            using (quit) quit.Set();
        for (var i = 0; i < 50 && IsRunning; i++) await Task.Delay(100);
        if (IsRunning) throw new InvalidOperationException("El dock no se ha cerrado. Cierra «Axentra» desde el Administrador de tareas.");
        WindowsBanners.Restore(Services.BannersFile, Services.Registry);
        RestoreTaskbar();
    }

    /// <summary>
    /// Al apagar el PC la barra de Windows se queda escondiéndose sola: así al encender no sale un momento antes que el dock.
    /// Si Axentra no llegara a abrirse, aparece al llevar el ratón abajo.
    /// </summary>
    public static void LeaveTaskbar()
    {
        if (!Desktop.IsShuttingDown || DockSettings.Load(Services.DockFile) is not { Enabled: true, AtLogin: true }) RestoreTaskbar();
    }

    public static void RestoreTaskbar()
    {
        if (DockSettings.Load(Services.DockFile).TaskbarWasHidden is not { } before) return;
        Taskbar.IsShown = true;
        Taskbar.AutoHide = before;
        DockSettings.Change(Services.DockFile, s => s.TaskbarWasHidden = null);
    }
}
