using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Axentra.Core;
using Axentra.Dock;

namespace Axentra;

/// <summary>El icono de Axentra junto al reloj: dice que está funcionando, aunque no se vea ninguna ventana, y desde él se abre y se cierra.</summary>
public static class Presence
{
    private static TrayIcon? _icon;
    private static DispatcherTimer? _look;

    /// <summary>Lo que sigue en segundo plano: el icono está siempre.</summary>
    public static void Start(Action quit) => Show(Open, () => _ = QuitAllAsync(quit));

    /// <summary>La ventana: solo lleva el icono si no hay nada en segundo plano que ya lo tenga, para que no salgan dos.</summary>
    public static void StartWithWindow(Action open, Action quit)
    {
        void Look()
        {
            if (DockControl.IsRunning) Remove();
            else if (_icon is null) Show(open, quit);
        }
        _look = new() { Interval = TimeSpan.FromSeconds(2) };
        _look.Tick += (_, _) => Look();
        _look.Start(); // la primera vez también espera: al abrirse la ventana puede estar arrancando lo demás
    }

    private static void Show(Action open, Action quit)
    {
        NativeMenuItem Item(string text, Action run)
        {
            var item = new NativeMenuItem(text);
            item.Click += (_, _) => run();
            return item;
        }
        using var picture = AssetLoader.Open(new("avares://Axentra/Assets/axentra.ico"));
        _icon = new() { Icon = new(picture), ToolTipText = "Axentra está activo", Menu = [Item("Abrir Axentra", open), new NativeMenuItemSeparator(), Item("Cerrar Axentra", quit)] };
        _icon.Clicked += (_, _) => open();
        TrayIcon.SetIcons(Application.Current!, [_icon]); // hasta aquí Windows no lo pone
    }

    /// <summary>Lo quita. Si no, Windows lo deja dibujado hasta que se pasa el ratón por encima.</summary>
    public static void Remove()
    {
        if (_icon is null) return;
        TrayIcon.SetIcons(Application.Current!, null);
        _icon.Dispose();
        _icon = null;
    }

    public static void End()
    {
        _look?.Stop();
        Remove();
    }

    /// <summary>Pone delante la ventana de Axentra, o la abre si no lo está.</summary>
    public static void Open() => Task.Run(() =>
    {
        try
        {
            var own = Environment.ProcessPath!;
            if (OpenWindows.List(everywhere: true).FirstOrDefault(w => w.ProcessId != Environment.ProcessId && w.Path.Equals(own, StringComparison.OrdinalIgnoreCase)) is { } open) OpenWindows.Activate(open.Handle);
            else Process.Start(new ProcessStartInfo(own) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e) when (e is IOException or Win32Exception) { Services.Log.Write($"No se ha podido abrir la ventana desde su icono: {e.Message}"); }
    });

    // La ventana y lo de segundo plano son dos programas: se cierran los dos. Al volver a abrir Axentra, o al encender el PC, vuelve todo.
    private static async Task QuitAllAsync(Action quit)
    {
        await Task.Run(() =>
        {
            try
            {
                Recovery.Forget();
                Resident.Quit();
                foreach (var window in OpenWindows.List(everywhere: true).Where(w => w.ProcessId != Environment.ProcessId && w.Path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))) OpenWindows.Close(window.Handle);
            }
            catch (Exception e) when (e is IOException or Win32Exception or InvalidOperationException) { Services.Log.Write($"Error al cerrar Axentra desde su icono: {e.Message}"); }
        });
        quit();
    }
}
