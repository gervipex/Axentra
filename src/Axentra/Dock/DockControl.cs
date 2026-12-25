using System.Diagnostics;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Enciende y apaga la parte de Axentra que sigue al cerrar la ventana: el dock, el lanzador, las teclas y los FPS. Es otro proceso.</summary>
public static class DockControl
{
    public const string Argument = "--dock", LoginArgument = "--inicio";
    public const string RunningName = "Axentra.Dock.Abierto", ReloadName = "Axentra.Dock.Releer", QuitName = "Axentra.Dock.Salir";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Axentra Dock";

    /// <summary>Alguna de esas cosas está activada.</summary>
    public static bool IsNeeded => DockSettings.Load(Services.DockFile).Enabled ||
        SharedFile.Load<LauncherSettings>(Services.LauncherFile).Enabled || SharedFile.Load<KeySettings>(Services.KeysFile).Enabled || GameSettings.Load(Services.GameFile).Enabled;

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

    /// <summary>Se abre al entrar en Windows solo si hace falta.</summary>
    public static void SetLogin()
    {
        var dock = DockSettings.Load(Services.DockFile);
        var needed = dock is { Enabled: true, AtLogin: true } ||
            SharedFile.Load<LauncherSettings>(Services.LauncherFile).Enabled || SharedFile.Load<KeySettings>(Services.KeysFile).Enabled || GameSettings.Load(Services.GameFile).Enabled;
        if (needed) Services.Registry.Set(Hive.User, RunKey, RunName, $"\"{Environment.ProcessPath}\" {Argument} {LoginArgument}");
        else Services.Registry.Delete(Hive.User, RunKey, RunName);
    }

    /// <summary>Lo apaga todo y no vuelve a abrirse.</summary>
    public static async Task DisableAllAsync()
    {
        await StopAsync();
        DockSettings.Change(Services.DockFile, s => s.Enabled = false);
        SharedFile.Change<LauncherSettings>(Services.LauncherFile, s => s.Enabled = false);
        SharedFile.Change<KeySettings>(Services.KeysFile, s => s.Enabled = false);
        SharedFile.Change<GameSettings>(Services.GameFile, s => s.Enabled = false);
        SetLogin();
    }

    public static bool IsRunning
    {
        get
        {
            if (!Mutex.TryOpenExisting(RunningName, out var running)) return false;
            running.Dispose();
            return true;
        }
    }

    public static void Start()
    {
        if (IsRunning) return;
        var arguments = Environment.GetCommandLineArgs().Contains("--software") ? $"{Argument} --software" : Argument;
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, arguments) { UseShellExecute = false })?.Dispose();
    }

    /// <summary>Lo cierra y deja la barra de Windows como estaba, aunque el dock se hubiera cerrado mal.</summary>
    public static async Task StopAsync()
    {
        if (EventWaitHandle.TryOpenExisting(QuitName, out var quit))
            using (quit) quit.Set();
        for (var i = 0; i < 50 && IsRunning; i++) await Task.Delay(100);
        if (IsRunning) throw new InvalidOperationException("El dock no se ha cerrado. Cierra «Axentra» desde el Administrador de tareas.");
        RestoreTaskbar();
    }

    public static void RestoreTaskbar()
    {
        if (DockSettings.Load(Services.DockFile).TaskbarWasHidden is not { } before) return;
        Taskbar.IsShown = true;
        Taskbar.AutoHide = before;
        DockSettings.Change(Services.DockFile, s => s.TaskbarWasHidden = null);
    }
}
