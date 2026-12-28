namespace Axentra.Core;

/// <summary>Las cuentas de lo que refleja la barra de cristal: píxeles de cuatro bytes, fila a fila.</summary>
public static class Reflection
{
    /// <summary>Las filas al revés: lo que toca la barra queda arriba.</summary>
    public static byte[] Flip(byte[] pixels, int row)
    {
        var flipped = new byte[pixels.Length];
        for (int from = 0, to = pixels.Length - row; to >= 0; from += row, to -= row) Buffer.BlockCopy(pixels, from, flipped, to, row);
        return flipped;
    }

    public static byte[] Mix(byte[] from, byte[] to, double share)
    {
        var mixed = new byte[to.Length];
        for (var i = 0; i < mixed.Length; i++) mixed[i] = (byte)(from[i] + (to[i] - from[i]) * share);
        return mixed;
    }

    /// <summary>Un cursor que parpadea o una línea de texto no cuentan.</summary>
    public static bool Differs(byte[] before, byte[] now)
    {
        const double least = 1.5;
        long sum = 0;
        for (var i = 0; i < now.Length; i++) sum += Math.Abs(before[i] - now[i]);
        return sum > least * now.Length;
    }

    /// <summary>Con un margen: con un vídeo a media luz las letras no van de claras a oscuras.</summary>
    public static bool IsDark(double light, bool? was) => light < (was switch { true => 0.62, false => 0.48, null => 0.55 });
}
