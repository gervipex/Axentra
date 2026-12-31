using Avalonia.Controls;
using Axentra.Core;

namespace Axentra.Dock;

public static class FrontKeeper
{
    /// <summary>Windows no siempre deja ponerse delante a un programa que está en segundo plano.</summary>
    public static async Task TakeFrontAsync(Window window, Func<bool> hasEnded)
    {
        const int tries = 5, pause = 60;
        for (var i = 0; i < tries && !hasEnded(); i++)
        {
            await Task.Delay(pause);
            if (hasEnded() || KeyHook.OwnWindowIsActive) return;
            KeySender.MuteWindowsKey(); // quien manda una tecla puede pasar delante
            if (window.TryGetPlatformHandle()?.Handle is { } own) OpenWindows.Activate(own);
            window.Activate();
        }
    }
}
