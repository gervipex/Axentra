using System.Diagnostics;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Enciende y apaga el dock desde la ventana de Axentra. El dock es otro proceso, así que sigue al cerrarla.</summary>
public static class DockControl
{
    public const string Argument = "--dock";
    public const string RunningName = "Axentra.Dock.Abierto", QuitName = "Axentra.Dock.Salir";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Axentra Dock";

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
        Taskbar.AutoHide = before;
        DockSettings.Change(Services.DockFile, s => s.TaskbarWasHidden = null);
    }

    public static bool OpensWithWindows
    {
        get => Services.Registry.Get(Hive.User, RunKey, RunName) is string;
        set
        {
            if (value) Services.Registry.Set(Hive.User, RunKey, RunName, $"\"{Environment.ProcessPath}\" {Argument}");
            else Services.Registry.Delete(Hive.User, RunKey, RunName);
        }
    }
}
