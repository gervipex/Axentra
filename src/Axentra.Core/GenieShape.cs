namespace Axentra.Core;

/// <summary>
/// La forma de una ventana al irse al dock: primero se estrecha hacia su icono y después resbala por ese embudo. Al volver, lo mismo al revés.
/// Todo en píxeles de la pantalla.
/// </summary>
public static class GenieShape
{
    private static double Smooth(double t) => Math.Clamp(t, 0, 1) is var c ? c * c * (3 - 2 * c) : 0;

    /// <summary>Un trozo de la ventana: de dónde sale, en partes de su largo, y dónde se pinta.</summary>
    public readonly record struct Slice(double From, double To, ScreenRect Place)
    {
        public bool IsSeen => Place.Width > 0 && Place.Height > 0;
    }

    /// <param name="window">Dónde está la ventana.</param>
    /// <param name="icon">Dónde está su icono en el dock.</param>
    /// <param name="progress">0, en su sitio; 1, dentro del icono.</param>
    /// <param name="slices">En cuántos trozos se corta.</param>
    public static Slice[] At(ScreenRect window, ScreenRect icon, DockSide side, double progress, int slices)
    {
        var isUpright = side != DockSide.Bottom;
        var (first, length) = isUpright ? (window.Left, window.Width) : (window.Top, window.Height);
        var (from, to) = isUpright ? (window.Top, window.Bottom) : (window.Left, window.Right);
        var (narrowFrom, narrowTo) = isUpright ? (icon.Top, icon.Bottom) : (icon.Left, icon.Right);
        var forward = side != DockSide.Left; // hacia la izquierda se va al revés
        var start = forward ? first : first + length;
        var end = side switch { DockSide.Left => icon.Left, DockSide.Right => icon.Right, _ => icon.Bottom };
        var reach = Math.Max(1, Math.Abs(end - start));
        // Se mueve desde el primer fotograma: si arranca despacio parece que la ventana se ha quedado parada.
        var bend = 1 - Math.Pow(1 - Math.Clamp(progress / 0.5, 0, 1), 2);
        var slide = Math.Pow(Math.Clamp((progress - 0.06) / 0.94, 0, 1), 1.9) * reach;
        var made = new Slice[slices];
        int Along(double part) => Math.Clamp((int)Math.Round(first + part * length + (forward ? slide : -slide)), Math.Min(first, end), Math.Max(first + length, end));
        for (var i = 0; i < slices; i++)
        {
            var (part, next) = ((double)i / slices, (i + 1.0) / slices);
            var (near, far) = (Along(part), Along(next));
            // Lo que ha pasado del icono ya está dentro.
            if (forward) far = Math.Min(far, end); else near = Math.Max(near, end);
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

    /// <summary>Se desvanece al final, ya dentro del dock.</summary>
    public static byte Opacity(double progress) => (byte)Math.Round(255 * Math.Clamp((1 - progress) / 0.12, 0, 1));
}
