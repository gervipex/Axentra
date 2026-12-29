using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Axentra.Core;

namespace Axentra;

/// <param name="Light">El que se usa sobre fondos claros: se lee con letra blanca encima.</param>
/// <param name="Dark">El que se usa sobre fondos oscuros.</param>
public sealed record AccentColor(string Id, string Name, Color Light, Color Dark);

/// <summary>El color de los botones, los iconos y lo que está encendido. Los tonos del tema están escritos en verde: los demás salen de girarlos.</summary>
public static class Accents
{
    public static IReadOnlyList<AccentColor> All { get; } =
    [
        New("verde", "Verde", "#19796B", "#55C7B3"), New("azul", "Azul", "#2262D4", "#82B1FF"), New("violeta", "Violeta", "#6E46D6", "#B7A1FF"),
        New("rosa", "Rosa", "#BE3474", "#FF94C0"), New("naranja", "Naranja", "#B4530B", "#FFB071"), New("gris", "Gris", "#46505F", "#B4BFCE"),
    ];

    private static AccentColor New(string id, string name, string light, string dark) => new(id, name, Color.Parse(light), Color.Parse(dark));

    private static AccentColor _shown = All[0];
    private static List<(Color Original, bool IsDark, Action<Color> Set)>? _tones;

    public static AccentColor Find(string id) => id == WallpaperAccent.Id ? WallpaperAccent.Color : All.FirstOrDefault(a => a.Id == id) ?? All[0];

    /// <summary>Lo cambia en todas las ventanas de este proceso.</summary>
    public static void Apply(string id)
    {
        if (id == WallpaperAccent.Id) WallpaperAccent.Load();
        var wanted = Find(id);
        if (wanted == _shown) return;
        _shown = wanted;
        var green = All[0];
        foreach (var (original, isDark, set) in _tones ??= Tones())
            set(isDark ? Turn(original, green.Dark, wanted.Dark) : Turn(original, green.Light, wanted.Light));
    }

    private static List<(Color, bool, Action<Color>)> Tones()
    {
        var tones = new List<(Color, bool, Action<Color>)>();
        var app = Application.Current!;
        void Add(Color color, bool isDark, Action<Color> set) { if (IsGreen(color)) tones.Add((color, isDark, set)); }
        void AddBrush(object? brush, bool isDark)
        {
            if (brush is SolidColorBrush solid) Add(solid.Color, isDark, c => solid.Color = c);
            if (brush is GradientBrush gradient) foreach (var stop in gradient.GradientStops) Add(stop.Color, isDark, c => stop.Color = c);
        }
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            if (app.Resources.ThemeDictionaries.TryGetValue(theme, out var found) && found is ResourceDictionary colors)
                foreach (var key in colors.Keys.Where(k => k is not ("Fine" or "FineBg")).ToList()) // «Bien» es verde con cualquier color
                    if (colors.TryGetResource(key, theme, out var value)) AddBrush(value, theme == ThemeVariant.Dark);
        foreach (var key in new[] { "Brand", "BrandHover" })
            if (app.Resources.TryGetResource(key, null, out var value)) AddBrush(value, true);
        foreach (var fluent in app.Styles.OfType<FluentTheme>())
            foreach (var (theme, palette) in fluent.Palettes) Add(palette.Accent, theme == ThemeVariant.Dark, c => palette.Accent = c);
        return tones;
    }

    public static bool IsGreen(Color color) => Polar(color) is { Chroma: > 0.008 } tone && Math.Abs(tone.Hue - Polar(All[0].Light).Hue) < 0.4;

    /// <summary>El mismo tono respecto de <paramref name="to"/> que el que tenía respecto de <paramref name="from"/>.</summary>
    public static Color Turn(Color color, Color from, Color to)
    {
        if (color.R == from.R && color.G == from.G && color.B == from.B) return new(color.A, to.R, to.G, to.B);
        var (tone, before, after) = (Polar(color), Polar(from), Polar(to));
        var share = Math.Min(1, tone.Chroma / before.Chroma); // uno muy pálido se queda igual de claro
        return FromPolar(color.A, tone.Light + (after.Light - before.Light) * share, tone.Chroma * after.Chroma / before.Chroma, after.Hue);
    }

    private static Tone Polar(Color color) => Tone.Of(color.R, color.G, color.B);

    private static Color FromPolar(byte alpha, double light, double chroma, double hue)
    {
        var (r, g, b) = new Tone(light, chroma, hue).ToBytes();
        return new(alpha, r, g, b);
    }
}
