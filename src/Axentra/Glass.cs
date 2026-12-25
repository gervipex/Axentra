using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Axentra;

/// <summary>Fondo translúcido y desenfocado. Lo pinta Windows 11; donde no puede, él mismo pone un color liso.</summary>
public static class Glass
{
    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);

    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // Windows tiene su propio interruptor para los efectos de transparencia y manda sobre este.
    public static bool IsAllowed => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && Services.Registry.Get(Core.Hive.User, Personalize, "EnableTransparency") is not 0;
    public static bool IsWanted => Services.Settings.Glass && IsAllowed;

    public static bool IsActive(TopLevel window) => IsWanted && window.ActualTransparencyLevel == WindowTransparencyLevel.Transparent;

    /// <summary>La ventana tiene que usar WindowBg y SideBg como fondos; las tarjetas siguen siendo opacas.</summary>
    public static void Attach(Window window)
    {
        window.Opened += (_, _) => Refresh(window);
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == TopLevel.ActualTransparencyLevelProperty || e.Property == ThemeVariantScope.ActualThemeVariantProperty) Paint(window);
            // Al maximizar cambia el marco de la ventana.
            if (e.Property == Window.WindowStateProperty) Dispatcher.UIThread.Post(() => Paint(window), DispatcherPriority.Background);
        };
        Refresh(window);
    }

    public static void Refresh(Window window)
    {
        window.TransparencyLevelHint = IsWanted ? [WindowTransparencyLevel.Transparent] : [WindowTransparencyLevel.None];
        Paint(window);
    }

    private static void Paint(Window window)
    {
        var active = IsActive(window) && AskWindows(window, true);
        if (!active) AskWindows(window, false);
        foreach (var (key, source, opacity) in new[] { ("WindowBg", "Bg", 0.68), ("SideBg", "Side", 0.45) })
            if (window.TryFindResource(source, window.ActualThemeVariant, out var found) && found is ISolidColorBrush brush)
                window.Resources[key] = new SolidColorBrush(brush.Color, active ? opacity : 1);
    }

    private static bool AskWindows(Window window, bool glass)
    {
        const int darkMode = 20, backdrop = 38, none = 1, acrylic = 3;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || window.TryGetPlatformHandle() is not { Handle: not 0 } handle) return false;
        var dark = window.ActualThemeVariant == ThemeVariant.Dark ? 1 : 0;
        DwmSetWindowAttribute(handle.Handle, darkMode, ref dark, sizeof(int));
        if (glass)
        {
            var all = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            if (DwmExtendFrameIntoClientArea(handle.Handle, ref all) != 0) return false;
        }
        var kind = glass ? acrylic : none;
        return DwmSetWindowAttribute(handle.Handle, backdrop, ref kind, sizeof(int)) == 0;
    }
}
