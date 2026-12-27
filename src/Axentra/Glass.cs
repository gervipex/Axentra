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

    // Este cristal lo dibuja Axentra, no Windows: solo depende de su propio interruptor, para que se vea igual en todos los equipos
    // aunque en uno estén apagados los efectos de transparencia de Windows.
    public static bool IsLiquid => Services.Settings.Glass;

    // Cada color liso con el suyo de cristal: translúcido, con el borde brillante y la luz por dentro.
    private static readonly (string Key, string Glass)[] Swaps =
        [("Card", "GlassCard"), ("Rim", "GlassRim"), ("CardShadow", "GlassCardShadow"), ("ButtonBg", "GlassButtonBg"), ("ButtonOver", "GlassButtonOver"), ("ButtonRim", "GlassButtonRim"), ("ButtonShadow", "GlassButtonShadow"),
         ("PrimaryBg", "GlassPrimaryBg"), ("NavSolid", "GlassNav"), ("Muted", "GlassMuted"), ("BannerRim", "GlassRim"), ("PrimaryRim", "GlassPrimaryRim"), ("Raised", "GlassRaised"), ("Note", "GlassNote"), ("Hover", "GlassHover"), ("DialogBg", "GlassDialogBg")];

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
        // Windows pinta su barra de título debajo de la ventana, y a través del cristal se vería.
        const int captionColor = 35;
        var none = unchecked((int)0xFFFFFFFE);
        if (window.TryGetPlatformHandle() is { Handle: not 0 } own) DwmSetWindowAttribute(own.Handle, captionColor, ref none, sizeof(int));
        foreach (var (key, glass) in Swaps)
            if (IsLiquid && Application.Current!.TryFindResource(glass, window.ActualThemeVariant, out var found)) window.Resources[key] = found;
            else window.Resources.Remove(key);
        (window as Views.MainWindow)?.SeeBehind();
        Backdrop.Repaint();
    }
}
