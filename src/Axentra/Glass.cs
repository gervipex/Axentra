using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Axentra;

/// <summary>Estilo cristal de una ventana. El fondo lo dibuja LiquidGlass; aquí se vuelven translúcidas las tarjetas.</summary>
public static class Glass
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // Windows tiene su propio interruptor para los efectos de transparencia y manda sobre este.
    public static bool IsAllowed => Services.Registry.Get(Core.Hive.User, Personalize, "EnableTransparency") is not 0;
    public static bool IsLiquid => Services.Settings.Glass && IsAllowed;

    /// <summary>Enciende los dos interruptores: el de Windows y el de Axentra.</summary>
    public static void TurnOn()
    {
        if (!IsAllowed)
        {
            Services.Registry.Set(Core.Hive.User, Personalize, "EnableTransparency", 1);
            Core.LiveSettings.Broadcast("ImmersiveColorSet");
        }
        Services.Settings.Glass = true;
    }

    public static void Attach(Window window)
    {
        window.Opened += (_, _) => Refresh(window);
        window.PropertyChanged += (_, e) => { if (e.Property == ThemeVariantScope.ActualThemeVariantProperty) Refresh(window); };
        Refresh(window);
    }

    public static void Refresh(Window window)
    {
        const int darkMode = 20;
        var dark = window.ActualThemeVariant == ThemeVariant.Dark ? 1 : 0;
        if (window.TryGetPlatformHandle() is { Handle: not 0 } handle) DwmSetWindowAttribute(handle.Handle, darkMode, ref dark, sizeof(int));
        foreach (var (key, opacity) in new[] { ("Card", 0.74), ("Hover", 0.8), ("Raised", 0.8), ("Note", 0.8) })
            if (Application.Current!.TryFindResource(key, window.ActualThemeVariant, out var found) && found is ISolidColorBrush brush)
                window.Resources[key] = new SolidColorBrush(brush.Color, IsLiquid ? opacity : 1);
        Backdrop.Repaint();
    }
}
