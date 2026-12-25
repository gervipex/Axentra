using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Axentra;

/// <summary>Fondo translúcido y desenfocado. Si Windows no puede hacerlo, las ventanas siguen con su color normal.</summary>
public static class Glass
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // Windows tiene su propio interruptor para los efectos de transparencia y manda sobre este.
    public static bool IsAllowed => Services.Registry.Get(Core.Hive.User, Personalize, "EnableTransparency") is not 0;
    public static bool IsWanted => Services.Settings.Glass && IsAllowed;

    public static bool IsActive(TopLevel window) => window.ActualTransparencyLevel == WindowTransparencyLevel.AcrylicBlur;

    public static void Prepare(Window window)
    {
        window.TransparencyLevelHint = IsWanted ? [WindowTransparencyLevel.AcrylicBlur] : [WindowTransparencyLevel.None];
        window.Background = Brushes.Transparent;
    }

    /// <summary>La ventana principal: fondo y menú dejan ver un poco lo de detrás; las tarjetas siguen siendo opacas.</summary>
    public static void Attach(Window window)
    {
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == TopLevel.ActualTransparencyLevelProperty || e.Property == ThemeVariantScope.ActualThemeVariantProperty) Paint(window);
        };
        Refresh(window);
    }

    public static void Refresh(Window window)
    {
        window.TransparencyLevelHint = IsWanted ? [WindowTransparencyLevel.AcrylicBlur] : [WindowTransparencyLevel.None];
        Paint(window);
    }

    private static void Paint(Window window)
    {
        foreach (var (key, source, opacity) in new[] { ("WindowBg", "Bg", 0.72), ("SideBg", "Side", 0.45) })
            if (window.TryFindResource(source, window.ActualThemeVariant, out var found) && found is ISolidColorBrush brush)
                window.Resources[key] = new SolidColorBrush(brush.Color, IsActive(window) ? opacity : 1);
    }
}
