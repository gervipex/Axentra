using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>La animación con la que Windows minimiza y abre las ventanas.</summary>
public static class WindowAnimation
{
    [StructLayout(LayoutKind.Sequential)] private struct Info { public int Size, IsOn; }
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool Ask(uint what, int size, ref Info info, uint how);

    /// <summary>
    /// La deja como la tiene elegida la persona en Windows. Hasta la 0.8.64 Axentra la apagaba mientras estaba abierto, y si se cerró mal sigue apagada.
    /// </summary>
    /// <returns>true si la ha vuelto a encender.</returns>
    public static bool GiveBack(IRegistryStore registry)
    {
        var info = new Info { Size = Marshal.SizeOf<Info>() };
        if (registry.Get(Hive.User, @"Control Panel\Desktop\WindowMetrics", "MinAnimate") is "0" || !Ask(0x48, info.Size, ref info, 0) || info.IsOn != 0) return false;
        info.IsOn = 1;
        return Ask(0x49, info.Size, ref info, 0);
    }
}

/// <summary>Avisa de que se ha apretado el ratón en una ventana de otro programa, que puede ser en su botón de minimizar. Hay que crearlo en un hilo que atienda mensajes.</summary>
public sealed class PressWatch : IDisposable
{
    private delegate void Heard(nint hook, uint what, nint window, int part, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, Heard heard, int process, uint thread, uint how);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);

    private readonly Heard _heard; // Windows no la guarda: sin esto se perdería
    private readonly nint _hook;

    public PressWatch(Action<nint> pressed)
    {
        const uint held = 8, root = 2, notOurs = 2;
        _heard = (_, _, window, _, _, _, _) => { if (window != 0) pressed(GetAncestor(window, root)); };
        _hook = SetWinEventHook(held, held, 0, _heard, 0, 0, notOurs);
    }

    public void Dispose() => UnhookWinEvent(_hook);
}
