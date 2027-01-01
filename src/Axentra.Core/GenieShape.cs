namespace Axentra.Core;

/// <summary>
/// La forma de una ventana al irse al dock: primero se estrecha hacia su icono y después resbala por ese embudo. Al volver, lo mismo al revés.
/// Todo en píxeles de la pantalla.
/// </summary>
public static class GenieShape
{
    private static double Smooth(double t) => 0.5 - 0.5 * Math.Cos(Math.PI * Math.Clamp(t, 0, 1));

    // Cubic Bezier (0.42, 0, 0.58, 1): arranca y frena despacio. Se busca el punto de la curva que toca.
    private static double Solve(double goal, bool byTime, bool wantsTime)
    {
        static double Time(double m) => 3 * (1 - m) * (1 - m) * m * 0.42 + 3 * (1 - m) * m * m * 0.58 + m * m * m;
        static double Way(double m) => 3 * (1 - m) * m * m + m * m * m;
        var (low, high) = (0.0, 1.0);
        for (var i = 0; i < 40; i++)
        {
            var middle = (low + high) / 2;
            if ((byTime ? Time(middle) : Way(middle)) < goal) low = middle; else high = middle;
        }
        return wantsTime ? Time(high) : Way(high);
    }

    /// <summary>Lo recorrido, de 0 a 1, en esa parte del tiempo.</summary>
    public static double Ease(double time) => time <= 0 ? 0 : time >= 1 ? 1 : Solve(time, true, false);
    /// <summary>En qué parte del tiempo se ha recorrido eso.</summary>
    public static double WhenAt(double way) => way <= 0 ? 0 : way >= 1 ? 1 : Solve(way, false, true);

    /// <summary>
    /// Cuánto se ha formado el embudo y cuánto ha resbalado la ventana por él, los dos de 0 a 1. El reparto es el que se ha medido en el dock del Mac:
    /// los lados acaban de doblarse justo cuando el borde de la ventana llega a su sitio, y cada parte dura según lo que recorre.
    /// </summary>
    /// <param name="aside">Lo que se mueven los lados.</param>
    /// <param name="gap">Lo que hay entre la ventana y su sitio.</param>
    /// <param name="travel">Lo que resbala en total.</param>
    public static (double Bend, double Slide) Phases(double progress, double aside, double gap, double travel)
    {
        static double Length(double far) => Math.Max(50, Math.Truncate(Math.Log(far / 2 + 1)) * 50);
        var (bends, slides) = (Length(aside), Length(travel));
        var reach = slides * WhenAt(gap / Math.Max(1, travel));
        var lead = Math.Max(bends - reach, 0);
        var along = (slides + lead) * Math.Clamp(progress, 0, 1);
        return (Ease(along / Math.Max(bends, reach)), Ease((along - lead) / slides));
    }

    /// <summary>Un trozo de la ventana: de dónde sale, en partes de su largo, y dónde se pinta.</summary>
    public readonly record struct Slice(double From, double To, ScreenRect Place)
    {
        public bool IsSeen => Place.Width > 0 && Place.Height > 0;
    }

    /// <summary>La forma en un momento, sin cortarla en trozos.</summary>
    public static GenieCurve Curve(ScreenRect window, ScreenRect icon, DockSide side, double progress)
    {
        var isUpright = side != DockSide.Bottom;
        var (first, length) = isUpright ? (window.Left, window.Width) : (window.Top, window.Height);
        var (from, to) = isUpright ? (window.Top, window.Bottom) : (window.Left, window.Right);
        var (narrowFrom, narrowTo) = isUpright ? (icon.Top, icon.Bottom) : (icon.Left, icon.Right);
        var forward = side != DockSide.Left; // hacia la izquierda se va al revés
        var start = forward ? first : first + length;
        // Entra por el borde de su sitio, como en el Mac. Si la ventana ya lo tapaba, por donde acaba ella: así no se le corta un trozo al empezar.
        double end = side switch
        {
            DockSide.Left => Math.Clamp(window.Left, icon.Left, icon.Right),
            DockSide.Right => Math.Clamp(window.Right, icon.Left, icon.Right),
            _ => Math.Clamp(window.Bottom, icon.Top, icon.Bottom),
        };
        var reach = Math.Max(1, Math.Abs(end - start));
        var (bend, slid) = Phases(progress, Math.Max(Math.Abs(narrowFrom - from), Math.Abs(narrowTo - to)), reach - length, reach);
        return new(first, length, from, to, narrowFrom, narrowTo, start, end, slid * reach * (forward ? 1 : -1), bend, isUpright);
    }

    /// <param name="window">Dónde está la ventana.</param>
    /// <param name="icon">Dónde está su icono en el dock.</param>
    /// <param name="progress">0, en su sitio; 1, dentro del icono.</param>
    /// <param name="slices">En cuántos trozos se corta.</param>
    public static Slice[] At(ScreenRect window, ScreenRect icon, DockSide side, double progress, int slices)
    {
        var (first, length, from, to, narrowFrom, narrowTo, start, end, slide, bend, isUpright) = Curve(window, icon, side, progress);
        var forward = end >= start;
        var reach = Math.Max(1, Math.Abs(end - start));
        var made = new Slice[slices];
        int Along(double part) => Math.Clamp((int)Math.Round(first + part * length + slide), (int)Math.Min(first, end), (int)Math.Max(first + length, end));
        for (var i = 0; i < slices; i++)
        {
            var (part, next) = ((double)i / slices, (i + 1.0) / slices);
            var (near, far) = (Along(part), Along(next));
            // Lo que ha pasado del icono ya está dentro.
            if (forward) far = Math.Min(far, (int)end); else near = Math.Max(near, (int)end);
            var narrow = Smooth(Math.Abs((near + far) / 2.0 - start) / reach) * bend;
            var (a, b) = ((int)Math.Round(from + (narrowFrom - from) * narrow), (int)Math.Round(to + (narrowTo - to) * narrow));
            made[i] = new(part, next, isUpright ? new() { Left = near, Right = far, Top = a, Bottom = b } : new() { Left = a, Right = b, Top = near, Bottom = far });
        }
        return made;
    }

    /// <summary>A medio camino entre dos sitios: 0, el primero; 1, el segundo.</summary>
    public static ScreenRect Between(ScreenRect from, ScreenRect to, double part)
    {
        var t = Smooth(part);
        int Mix(int a, int b) => (int)Math.Round(a + (b - a) * t);
        return new() { Left = Mix(from.Left, to.Left), Top = Mix(from.Top, to.Top), Right = Mix(from.Right, to.Right), Bottom = Mix(from.Bottom, to.Bottom) };
    }

    /// <summary>Donde suelen estar los iconos: el centro del borde del dock.</summary>
    public static ScreenRect Guess(ScreenRect screen, DockSide side, int size)
    {
        var (x, y) = (screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
        return side switch
        {
            DockSide.Left => new() { Left = screen.Left, Right = screen.Left + size, Top = y - size / 2, Bottom = y + size / 2 },
            DockSide.Right => new() { Left = screen.Right - size, Right = screen.Right, Top = y - size / 2, Bottom = y + size / 2 },
            _ => new() { Left = x - size / 2, Right = x + size / 2, Top = screen.Bottom - size, Bottom = screen.Bottom },
        };
    }
}

/// <summary>Una ventana doblándose hacia su icono: lo que se necesita para pintarla entera de una vez.</summary>
/// <param name="First">Dónde empieza a lo largo del camino, y <paramref name="Length"/>, cuánto mide.</param>
/// <param name="From">Un lado de la ventana, y <paramref name="To"/>, el otro.</param>
/// <param name="NarrowFrom">Los mismos lados en el icono.</param>
/// <param name="Start">Dónde empieza el embudo, y <paramref name="End"/>, dónde acaba.</param>
/// <param name="Slide">Lo que ha resbalado por él.</param>
/// <param name="Bend">Cuánto se ha formado, de 0 a 1.</param>
public readonly record struct GenieCurve(double First, double Length, int From, int To, int NarrowFrom, int NarrowTo, double Start, double End, double Slide, double Bend, bool IsUpright);
