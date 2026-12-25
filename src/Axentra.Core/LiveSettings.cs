using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Avisa a Windows de un ajuste recién cambiado, para que se note sin cerrar sesión.</summary>
public static class LiveSettings
{
    [StructLayout(LayoutKind.Sequential)] private struct AnimationInfo { public int Size, MinAnimate; }
    [StructLayout(LayoutKind.Sequential)] private struct StickyKeys { public int Size, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct FilterKeys { public int Size, Flags, Wait, Delay, Repeat, Bounce; }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SetAnimation(uint action, int param, ref AnimationInfo info, uint options);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SetSticky(uint action, int param, ref StickyKeys info, uint options);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool Filter(uint action, int param, ref FilterKeys info, uint options);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SetNumber(uint action, int param, nint unused, uint options);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeoutW(nint window, uint message, nint wParam, string area, uint flags, uint timeout, out nint result);

    public static void Notify(Tweak tweak)
    {
        // Después de deshacer, el valor puede no existir: entonces vale el de fábrica.
        int Current() => tweak.Settings[0] is var s && new WindowsRegistryStore().Get(s.Hive, s.Path, s.Name) is string text && int.TryParse(text, out var value)
            ? value : int.Parse((string)s.WindowsDefault!);
        switch (tweak.Id)
        {
            case "window-animations":
                var animation = new AnimationInfo { Size = Marshal.SizeOf<AnimationInfo>(), MinAnimate = Current() };
                SetAnimation(0x49, animation.Size, ref animation, 0);
                break;
            case "key-delay":
                SetNumber(0x17, Current(), 0, 0);
                break;
            case "sticky-keys":
                var sticky = new StickyKeys { Size = Marshal.SizeOf<StickyKeys>(), Flags = Current() };
                SetSticky(0x3B, sticky.Size, ref sticky, 0);
                break;
            case "filter-keys":
                var filter = new FilterKeys { Size = Marshal.SizeOf<FilterKeys>() };
                if (!Filter(0x32, filter.Size, ref filter, 0)) break;
                filter.Flags = Current();
                Filter(0x33, filter.Size, ref filter, 0);
                break;
            case "transparency": Broadcast("ImmersiveColorSet"); break;
            case "start-recs" or "explorer-ads" or "track-apps" or "taskbar-animations": Broadcast("TraySettings"); break;
        }
    }

    internal static void Broadcast(string area)
    {
        const nint everyone = 0xFFFF;
        const uint settingChange = 0x1A, abortIfHung = 2;
        SendMessageTimeoutW(everyone, settingChange, 0, area, abortIfHung, 500, out _);
    }
}
