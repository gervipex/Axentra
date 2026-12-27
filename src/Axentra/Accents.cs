using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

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

    public static AccentColor Find(string id) => All.FirstOrDefault(a => a.Id == id) ?? All[0];

    /// <summary>Lo cambia en todas las ventanas de este proceso.</summary>
    public static void Apply(string id)
    {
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
                foreach (var key in colors.Keys.ToList())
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

    // OKLab: con el mismo valor de claridad, dos colores distintos se ven igual de claros.
    private static (double Light, double Chroma, double Hue) Polar(Color color)
    {
        static double Linear(byte part) => part / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        var (r, g, b) = (Linear(color.R), Linear(color.G), Linear(color.B));
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var (x, y) = (1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, Math.Sqrt(x * x + y * y), Math.Atan2(y, x) is var hue && hue < 0 ? hue + 2 * Math.PI : hue);
    }

    private static Color FromPolar(byte alpha, double light, double chroma, double hue)
    {
        var (x, y) = (chroma * Math.Cos(hue), chroma * Math.Sin(hue));
        double Cube(double a, double b) => Math.Pow(light + a * x + b * y, 3);
        var (l, m, s) = (Cube(0.3963377774, 0.2158037573), Cube(-0.1055613458, -0.0638541728), Cube(-0.0894841775, -1.2914855480));
        static byte Part(double v) => (byte)Math.Round(255 * Math.Clamp(v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055, 0, 1));
        return new(alpha, Part(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s), Part(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s), Part(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s));
    }
}
