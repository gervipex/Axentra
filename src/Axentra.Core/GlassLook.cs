namespace Axentra.Core;

/// <summary>Cómo se ve el cristal de una franja: el esmerilado de siempre, o el de la barra completa, con los colores vivos del fondo.</summary>
public enum GlassLook { Frosted, Vivid }

/// <param name="Base">Lo que tapa aunque se pida toda la transparencia, de 0 a 1.</param>
/// <param name="Smaller">Cuánto se reduce lo que se ve detrás.</param>
/// <param name="Blur">Cuánto se desenfoca una vez reducido.</param>
public sealed record GlassKind(GlassLook Look, double Base, int Smaller, float Blur)
{
    public static readonly GlassKind Frosted = new(GlassLook.Frosted, 0, 4, 5f);
    /// <summary>El de la barra completa, con letras siempre claras.</summary>
    public static readonly GlassKind Bar = new(GlassLook.Vivid, 0.18, 4, 5f);
    /// <summary>El azul que lleva encima el de la barra.</summary>
    public const uint BarTint = 0xFF0F283A;

    /// <param name="cover">Lo que tapa según la transparencia elegida, de 0 a 1.</param>
    public double Strength(double cover) => Base + (1 - Base) * cover;
}
