namespace Axentra.Core;

public enum IconFill { Loose, Square }

/// <summary>Cómo es el dibujo de un icono, para ponerlos todos con la misma forma, como en el Mac.</summary>
/// <param name="Fill">Square si ya es un cuadrado lleno: basta con redondearlo. Loose si es una figura suelta: necesita una base.</param>
/// <param name="IsPale">Casi blanco: en una base clara no se vería.</param>
public sealed record IconShape(IconFill Fill, int Left, int Top, int Width, int Height, bool IsPale)
{
    /// <summary>null si el icono está vacío.</summary>
    public static IconShape? Of(IconImage icon)
    {
        const int visible = 24;
        var (size, pixels) = (icon.Size, icon.Pixels);
        var (left, top, right, bottom) = (size, size, -1, -1);
        long light = 0, painted = 0;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var at = (y * size + x) * 4;
                if (pixels[at + 3] <= visible) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
                light += (pixels[at] * 11 + pixels[at + 1] * 59 + pixels[at + 2] * 30) / 100 * 255 / pixels[at + 3];
                painted++;
            }
        if (painted == 0) return null;
        var (width, height) = (right - left + 1, bottom - top + 1);
        var alike = Math.Min(width, height) > 0.94 * Math.Max(width, height);
        // Un cuadrado de esquinas redondeadas cubre más del 90 % de su caja; un círculo, el 79 %.
        var square = alike && painted > 0.9 * width * height && Math.Max(width, height) > size * 0.6;
        return new(square ? IconFill.Square : IconFill.Loose, left, top, width, height, light / painted > 225);
    }
}
