using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>
/// Cierra un menú de la barra al pulsar en otro programa. La barra nunca tiene el foco, así que nadie avisa de que se ha pulsado fuera:
/// el menú se quedaba abierto y se comía el siguiente clic.
/// </summary>
public static class MenuGuard
{
    private const int Escape = 0x1B;
    private static DispatcherTimer? _timer;

    public static void Watch(Action close, bool withEscape = false)
    {
        _timer?.Stop();
        OpenWindows.ClickedElsewhere(); // olvida el clic que lo ha abierto
        KeyHook.WasPressed(Escape);
        var timer = _timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
        var until = DateTime.UtcNow.AddMinutes(1);
        timer.Tick += (_, _) =>
        {
            if (!OpenWindows.ClickedElsewhere() && !(withEscape && KeyHook.WasPressed(Escape)) && DateTime.UtcNow < until) return;
            timer.Stop();
            close();
        };
        timer.Start();
    }
}
