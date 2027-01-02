using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Axentra.Core;

namespace Axentra;

/// <summary>Qué es una superficie de cristal, para saber si lleva el material elegido.</summary>
public enum Surface
{
    /// <summary>Con su cristal propio, elija lo que elija: el lanzador, las muestras.</summary>
    Own,
    /// <summary>Paneles, menús, avisos y tarjetas.</summary>
    Panel,
    /// <summary>La barra de cristal, la superior y el dock.</summary>
    Bar,
    /// <summary>La ventana de Axentra: la pinta Windows.</summary>
    Window,
}

/// <summary>El material elegido, para todo lo que lo usa. Sin elegir ninguno es null y cada superficie se ve como siempre.</summary>
public static class Materials
{
    public static Material? Panels { get; private set; }
    public static Material? Bars { get; private set; }

    public static void Load(DockSettings settings)
    {
        Panels = settings.Material.Resolve();
        Bars = settings.Material.Everywhere ? Panels : null;
    }

    public static Material? For(Surface surface) => surface switch { Surface.Panel => Panels, Surface.Bar => Bars, _ => null };

    /// <summary>Las letras que pide el material; null si no hay ninguno.</summary>
    public static ThemeVariant? Variant(Surface surface) => For(surface) is { } material ? material.IsDark ? ThemeVariant.Dark : ThemeVariant.Light : null;

    /// <summary>Letras claras u oscuras en un panel: las de su material, o las que se lean sobre lo que tiene detrás.</summary>
    /// <param name="light">Claridad de lo de detrás, de 0 a 1; null si no se sabe, y entonces se quedan las que haya.</param>
    public static void Match(Window window, double? light)
    {
        if (Variant(Surface.Panel) is { } chosen) window.RequestedThemeVariant = chosen;
        else if (light is { } now) window.RequestedThemeVariant = now < 0.55 ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    /// <summary>Lo que hay detrás de un panel, con el desenfoque que toca.</summary>
    public static Backdrop? Behind(Avalonia.PixelRect area) => Panels switch { null => Backdrop.Capture(area), { IsSolid: true } => null, { Glass: var glass } => Backdrop.Capture(area, glass.Smaller, glass.Blur) };

    /// <summary>La sombra de un panel: la suya, tan marcada como diga el material.</summary>
    /// <param name="shape">Sitio, difuminado y crecimiento, como en BoxShadow.</param>
    public static BoxShadows Shadow(string shape, byte alpha) => BoxShadows.Parse($"{shape} #{(Panels is { } material ? (byte)Math.Round(material.Shade * 2.55) : alpha):X2}000000");
}
