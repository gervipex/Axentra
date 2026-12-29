namespace Axentra.Core;

/// <summary>Un color en OKLab: con la misma claridad, dos colores distintos se ven igual de claros.</summary>
public readonly record struct Tone(double Light, double Chroma, double Hue)
{
    public static Tone Of(byte red, byte green, byte blue)
    {
        static double Linear(byte part) => part / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        var (r, g, b) = (Linear(red), Linear(green), Linear(blue));
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var (x, y) = (1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        return new(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, Math.Sqrt(x * x + y * y), Math.Atan2(y, x) is var hue && hue < 0 ? hue + 2 * Math.PI : hue);
    }

    /// <summary>De 0 a 255, sin recortar: fuera de ahí, ninguna pantalla puede enseñarlo.</summary>
    private (double R, double G, double B) Parts()
    {
        var (light, x, y) = (Light, Chroma * Math.Cos(Hue), Chroma * Math.Sin(Hue));
        double Cube(double a, double b) => Math.Pow(light + a * x + b * y, 3);
        var (l, m, s) = (Cube(0.3963377774, 0.2158037573), Cube(-0.1055613458, -0.0638541728), Cube(-0.0894841775, -1.2914855480));
        static double Part(double v) => 255 * (v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055);
        return (Part(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s), Part(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s), Part(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s));
    }

    public (byte R, byte G, byte B) ToBytes()
    {
        static byte Part(double v) => (byte)Math.Round(Math.Clamp(v, 0, 255));
        var (r, g, b) = Parts();
        return (Part(r), Part(g), Part(b));
    }

    /// <summary>El mismo tono, tan vivo como se pueda enseñar.</summary>
    public Tone Fit()
    {
        var tone = this;
        static bool Shows((double R, double G, double B) p) => Math.Min(p.R, Math.Min(p.G, p.B)) >= -0.5 && Math.Max(p.R, Math.Max(p.G, p.B)) <= 255.5;
        while (tone.Chroma > 0.005 && !Shows(tone.Parts())) tone = tone with { Chroma = tone.Chroma - 0.004 };
        return tone;
    }

    /// <summary>Contraste con el blanco, de 1 a 21. La letra se lee bien desde 4,5.</summary>
    public double OnWhite()
    {
        static double Linear(byte part) => part / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        var (r, g, b) = ToBytes();
        return 1.05 / (0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b) + 0.05);
    }
}

/// <summary>El color que más destaca en el fondo, y de qué fondo salió. Lo leen la ventana y la barra, para llevar siempre el mismo.</summary>
public sealed class WallpaperColor
{
    /// <summary>Lo que se guarda como origen cuando el fondo lo pinta un programa de fondos animados.</summary>
    public const string Live = "animado";

    public string Source { get; set; } = "";
    /// <summary>En radianes; null si el fondo no tiene ningún color claro.</summary>
    public double? Hue { get; set; }
    /// <summary>Lo vivo que es, de 0 a 0,37.</summary>
    public double Chroma { get; set; }
    /// <summary>Veces seguidas que ese color ya no estaba en el fondo animado.</summary>
    public int Missing { get; set; }

    /// <summary>Tonos que lleva el borde de la barra Aurora.</summary>
    public const int Most = 5;
    /// <summary>Los tonos que más se ven, en el orden del arco iris. Null si aún no se han mirado; ninguno si el fondo es gris.</summary>
    public List<double>? Hues { get; set; }

    private const int Parts = 36;
    private const double Dull = 0.035; // por debajo es un gris

    // Cuánto pesa cada tono: los puntos vivos cuentan más que los apagados.
    private static (double[] Weights, double[] Chromas, double Share) Weigh(ReadOnlySpan<byte> pixels)
    {
        var (weights, chromas) = (new double[Parts], new double[Parts]);
        int seen = 0, vivid = 0;
        for (var i = 0; i + 3 < pixels.Length; i += 4, seen++)
        {
            var tone = Tone.Of(pixels[i + 2], pixels[i + 1], pixels[i]);
            if (tone.Chroma < Dull || tone.Light is < 0.18 or > 0.97) continue;
            var part = (int)(tone.Hue / (2 * Math.PI) * Parts) % Parts;
            vivid++;
            weights[part] += tone.Chroma;
            chromas[part] += tone.Chroma * tone.Chroma;
        }
        return (weights, chromas, seen == 0 ? 0 : (double)vivid / seen);
    }

    // El tono y sus vecinos: un cielo no es de un solo color.
    private static double Around(double[] values, int at) => values[at] + 0.8 * (values[(at + 1) % Parts] + values[(at + Parts - 1) % Parts]) + 0.4 * (values[(at + 2) % Parts] + values[(at + Parts - 2) % Parts]);

    /// <param name="pixels">Una copia pequeña del fondo, en BGRA.</param>
    public static WallpaperColor Of(ReadOnlySpan<byte> pixels, string source)
    {
        var (weights, chromas, share) = Weigh(pixels);
        if (share < 0.04) return new() { Source = source, Hues = [] };
        var best = Enumerable.Range(0, Parts).MaxBy(i => Around(weights, i));
        double x = 0, y = 0;
        for (var near = -2; near <= 2; near++)
        {
            var (part, angle) = ((best + near + Parts) % Parts, (best + near + 0.5) * 2 * Math.PI / Parts);
            (x, y) = (x + weights[part] * Math.Cos(angle), y + weights[part] * Math.Sin(angle));
        }
        var hue = Math.Atan2(y, x);
        return new() { Source = source, Hue = hue < 0 ? hue + 2 * Math.PI : hue, Chroma = Around(chromas, best) / Around(weights, best), Hues = Several(weights) };
    }

    // Los tonos que destacan, bien separados. Si hay pocos se completan con vecinos del primero, para que el borde siempre cambie de color.
    private static List<double> Several(double[] weights)
    {
        const int apart = 4;
        static int Between(int a, int b) => Math.Min(Math.Abs(a - b), Parts - Math.Abs(a - b));
        var ranked = Enumerable.Range(0, Parts).OrderByDescending(i => Around(weights, i)).ToList();
        var least = Around(weights, ranked[0]) * 0.03;
        List<int> found = [];
        foreach (var part in ranked)
            if (found.Count < Most && Around(weights, part) > least && found.All(f => Between(f, part) >= apart)) found.Add(part);
        for (var step = 3; found.Count < Most; step++)
            foreach (var part in new[] { (ranked[0] + step) % Parts, (ranked[0] - step + Parts) % Parts })
                if (found.Count < Most && found.All(f => Between(f, part) >= 3)) found.Add(part);
        // Se empieza después del hueco más grande: así dos vecinos nunca son contrarios si se puede evitar.
        found.Sort();
        var from = Enumerable.Range(0, found.Count).MaxBy(i => (found[i] - found[(i + found.Count - 1) % found.Count] + Parts) % Parts);
        return [.. Enumerable.Range(0, found.Count).Select(i => (found[(from + i) % found.Count] + 0.5) * 2 * Math.PI / Parts)];
    }

    /// <summary>Los colores del borde, de izquierda a derecha. Con un fondo gris son plateados, y sin haberlo mirado, los del arco iris.</summary>
    public IReadOnlyList<(byte R, byte G, byte B)> ForEdge()
    {
        double[] rainbow = [3.2, 1.5, 0.2, 5.3, 4.4];
        var hues = Hues is { Count: Most } own ? [.. own] : rainbow;
        return [.. hues.Select(h => new Tone(0.78, Hues is { Count: 0 } ? 0.03 : 0.16, h).Fit().ToBytes())];
    }

    /// <summary>Un fondo animado cambia de escena a cada rato: se queda el color de antes mientras siga saliendo, y hacen falta dos veces seguidas sin él para cambiarlo.</summary>
    public WallpaperColor After(ReadOnlySpan<byte> pixels)
    {
        var next = Of(pixels, Live);
        if (Source != Live) return next;
        if (Hue is not { } hue ? next.Hue is null : IsThere(pixels, hue)) return Missing == 0 && Hues is not null ? this : new() { Source = Live, Hue = Hue, Chroma = Chroma, Hues = Hues ?? next.Hues };
        return Missing > 0 ? next : new() { Source = Live, Hue = Hue, Chroma = Chroma, Hues = Hues, Missing = 1 };
    }

    private static bool IsThere(ReadOnlySpan<byte> pixels, double hue)
    {
        var weights = Weigh(pixels).Weights;
        return Around(weights, (int)(hue / (2 * Math.PI) * Parts) % Parts) >= 0.12 * weights.Sum() && weights.Sum() > 0;
    }

    /// <summary>Para fondos claros: oscuro lo justo para que se lea con letra blanca encima. Un fondo sin color da un gris azulado.</summary>
    public (byte R, byte G, byte B) ForLight()
    {
        var tone = new Tone(0.56, Vivid(0.07, 0.19), Hue ?? 4.5).Fit();
        while (tone.OnWhite() < 5) tone = (tone with { Light = tone.Light - 0.01 }).Fit();
        return tone.ToBytes();
    }

    /// <summary>Para fondos oscuros.</summary>
    public (byte R, byte G, byte B) ForDark() => new Tone(0.8, Vivid(0.05, 0.12), Hue ?? 4.5).Fit().ToBytes();

    private double Vivid(double least, double most) => Hue is null ? 0.025 : Math.Clamp(Chroma * 1.2, least, most);
}
