namespace Axentra.Core;

/// <summary>Borde de la pantalla en el que está el dock.</summary>
public enum DockSide { Bottom, Left, Right }

/// <summary>
/// El dock se calcula siempre como si estuviera abajo: a lo largo y hacia el borde. Aquí se pasa eso a la ventana de verdad cuando va a un lado.
/// </summary>
/// <param name="Depth">Fondo de la ventana: su alto abajo, y su ancho a un lado.</param>
public readonly record struct DockFrame(DockSide Side, double Depth)
{
    public bool IsUpright => Side != DockSide.Bottom;

    /// <summary>De un punto de la ventana a lo largo del dock y hacia el borde.</summary>
    public (double Along, double Down) Flat(double x, double y) => Side switch
    {
        DockSide.Left => (y, Depth - x),
        DockSide.Right => (y, x),
        _ => (x, y),
    };

    /// <summary>Dónde cae en la ventana algo medido a lo largo del dock y hacia el borde.</summary>
    public (double X, double Y, double Width, double Height) Place(double along, double down, double wide, double tall) => Side switch
    {
        DockSide.Left => (Depth - down - tall, along, tall, wide),
        DockSide.Right => (down, along, tall, wide),
        _ => (along, down, wide, tall),
    };

    /// <summary>Lo mismo con una zona en píxeles.</summary>
    public ScreenRect Place(ScreenRect flat, int depth) => Side switch
    {
        DockSide.Left => new() { Left = depth - flat.Bottom, Right = depth - flat.Top, Top = flat.Left, Bottom = flat.Right },
        DockSide.Right => new() { Left = flat.Top, Right = flat.Bottom, Top = flat.Left, Bottom = flat.Right },
        _ => flat,
    };

    /// <summary>La franja de la pantalla pegada a su borde.</summary>
    /// <param name="above">Lo que ocupa la barra de arriba: a un lado, el dock empieza debajo de ella.</param>
    public static ScreenRect Strip(DockSide side, ScreenRect screen, int depth, int above) => side switch
    {
        DockSide.Left => screen with { Right = screen.Left + depth, Top = screen.Top + above },
        DockSide.Right => screen with { Left = screen.Right - depth, Top = screen.Top + above },
        _ => screen with { Top = screen.Bottom - depth },
    };

    /// <summary>El tamaño de icono más grande, hasta el elegido, con el que caben todos.</summary>
    /// <param name="length">Lo largo que puede ser el dock.</param>
    /// <param name="zoom">Lo que crece el que se señala.</param>
    public static double Fit(double wanted, double length, int icons, double gapShare, double zoom)
    {
        if (icons == 0 || length <= 0) return wanted;
        const double spare = 1.6; // lo que se ensancha el dock por cada tanto que crece el señalado
        return Math.Clamp(length / (icons * (1 + gapShare) + 0.6 + (zoom - 1) * spare), Math.Min(wanted, DockSettings.SmallestIcon), wanted);
    }
}
