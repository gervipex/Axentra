namespace Axentra.Core;

/// <summary>La fila de iconos de la barra de cristal, entre el tiempo y los botones de la derecha.</summary>
public static class BarRow
{
    /// <summary>Lo que queda entre los iconos y lo que tienen a cada lado: más que entre ellos, para que se vea dónde acaba la fila.</summary>
    public const double Apart = 18;
    private const double Least = 3;

    /// <summary>Tamaño de los iconos: el pedido, o menor en una pantalla pequeña en la que no caben ni juntándolos.</summary>
    public static double Size(int count, double wanted, double inset, double left, double right)
    {
        const double smallest = 14;
        var fits = Math.Floor((right - left - 2 * inset - (count - 1) * Least) / Math.Max(1, count));
        return Math.Min(wanted, Math.Max(smallest, fits));
    }

    /// <summary>Hueco entre dos iconos: el que se pide, o menos si no caben.</summary>
    public static double Gap(int count, double size, double inset, double left, double right, double most) =>
        count < 2 ? most : Math.Clamp((right - left - 2 * inset - count * size) / (count - 1), Least, Math.Max(Least, most));

    /// <summary>Centro de la fila: el de la pantalla, o el más cercano en el que no toca lo de los lados.</summary>
    public static double Middle(int count, double size, double gap, double inset, double left, double right, double wanted)
    {
        var half = Half(count, size, gap, inset);
        return Math.Max(left + half, Math.Min(wanted, right - half));
    }

    public static double Half(int count, double size, double gap, double inset) => (count * size + (count - 1) * gap + 2 * inset) / 2;
}
