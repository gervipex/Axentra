using Avalonia.Media;

namespace Axentra.Dock;

/// <summary>Letras propias, con cortes, para los PC que no tienen Anurati. Solo las que hacen falta para los días de la semana. Miden 100 de alto.</summary>
public static class OwnLetters
{
    private sealed record Letter(double Width, string Strokes, string[] Cuts);
    private static readonly Dictionary<char, Letter> All = new()
    {
        ['A'] = new(104, "M10,100 L52,8 L94,100", ["M14,46 L50,74"]),
        ['B'] = new(84, "M0,8.5 H52 A20,20 0 0 1 52,48.5 H24 M50,49.5 H54 A21,21 0 0 1 54,91.5 H0", []),
        ['C'] = new(88, "M80,20 A41.5,41.5 0 1 0 80,80", ["M-6,72 L34,36"]),
        ['D'] = new(92, "M0,8.5 H42 A41.5,41.5 0 0 1 42,91.5 H0", ["M58,64 L92,104"]),
        ['E'] = new(74, "M74,8.5 H0 M56,50 H0 M74,91.5 H0", []),
        ['G'] = new(94, "M80,20 A41.5,41.5 0 1 0 85,56 H54", ["M-6,72 L34,36"]),
        ['I'] = new(17, "M8.5,0 V100", ["M-6,42 L24,24"]),
        ['J'] = new(66, "M57.5,0 V58 A25,33.5 0 0 1 7,64", ["M66,44 L44,58"]),
        ['L'] = new(68, "M8.5,0 V91.5 H68", ["M-6,72 L24,50"]),
        ['M'] = new(112, "M8.5,100 V12 L56,66 L103.5,12 V100", ["M-6,50 L30,68"]),
        ['N'] = new(92, "M8.5,100 V12 L83.5,88 V0", ["M-6,50 L30,68"]),
        ['O'] = new(100, "M50,8.5 A41.5,41.5 0 1 1 49.9,8.5 Z", ["M62,34 L104,-4", "M38,66 L-4,104"]),
        ['R'] = new(82, "M0,8.5 H50 A21,21 0 0 1 50,50.5 H8.5 V100 M42,50.5 L76,100", ["M-6,82 L30,58"]),
        ['S'] = new(80, "M76,8.5 H29 A20.5,20.5 0 0 0 29,49.5 H51 A21,21 0 0 1 51,91.5 H2", ["M10,60 L46,24"]),
        ['T'] = new(80, "M0,8.5 H80 M40,30 V100", []),
        ['U'] = new(88, "M8.5,0 V52 A35.5,39.5 0 0 0 79.5,52 V0", ["M-6,34 L26,56"]),
        ['V'] = new(104, "M10,0 L52,92 L94,0", ["M90,54 L54,26"]),
    };

    private static readonly Dictionary<char, (Geometry, double)> Drawn = [];

    public static (Geometry Shape, double Width) Of(char letter)
    {
        if (Drawn.TryGetValue(letter, out var known)) return known;
        if (!All.TryGetValue(letter, out var drawing)) return (new StreamGeometry(), 40);
        var shape = Thick(drawing.Strokes, 17);
        foreach (var cut in drawing.Cuts) shape = new CombinedGeometry(GeometryCombineMode.Exclude, shape, Thick(cut, 7));
        shape = new CombinedGeometry(GeometryCombineMode.Intersect, shape, new RectangleGeometry(new(-20, 0, 160, 100)));
        return Drawn[letter] = (shape, drawing.Width);
    }

    private static Geometry Thick(string strokes, double width) => Geometry.Parse(strokes).GetWidenedGeometry(new Pen(Brushes.Black, width, lineJoin: PenLineJoin.Miter, miterLimit: 6));
}
