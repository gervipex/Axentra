using Avalonia.Threading;
using SkiaSharp;

namespace Axentra;

/// <summary>Devuelve a Windows la memoria de lo que ya se ha cerrado, cuando se deja de usar la barra.</summary>
public static class Rest
{
    private static DispatcherTimer? _timer;

    /// <summary>Dentro de un rato, si no se abre nada más. Se llama en el hilo de la interfaz.</summary>
    public static void Soon()
    {
        if (_timer is null)
        {
            _timer = new() { Interval = TimeSpan.FromSeconds(12) };
            _timer.Tick += (_, _) => { if (Dock.DockHost.IsMoving) return; _timer.Stop(); Now(); };
        }
        _timer.Stop();
        _timer.Start();
    }

    public static void Now() => _ = Task.Run(() =>
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        // Las imágenes sueltan lo suyo al recogerlas: la segunda vez ya no queda nada de ellas.
        GC.WaitForPendingFinalizers();
        SKGraphics.PurgeAllCaches();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    });
}
