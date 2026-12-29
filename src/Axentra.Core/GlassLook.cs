namespace Axentra.Core;

/// <summary>Los cristales que se le pueden poner a la barra completa.</summary>
public enum GlassLook { Frosted, Liquid, Clear, Smoked, Milky, Aurora }

/// <param name="Id">Como se guarda.</param>
/// <param name="Base">Lo que tapa aunque se pida toda la transparencia, de 0 a 1.</param>
/// <param name="Smaller">Cuánto se reduce lo que se ve detrás.</param>
/// <param name="Blur">Cuánto se desenfoca una vez reducido.</param>
/// <param name="IsDark">Letras claras siempre, u oscuras siempre; null, según lo de detrás.</param>
public sealed record GlassKind(GlassLook Look, string Id, string Name, string Detail, double Base, int Smaller, float Blur, bool? IsDark = null)
{
    public static readonly IReadOnlyList<GlassKind> All =
    [
        new(GlassLook.Frosted, "esmerilado", "Esmerilado", "Desenfoque suave", 0, 4, 5f),
        new(GlassLook.Liquid, "liquido", "Líquido", "Borde grueso y brillos", 0.05, 3, 1.7f),
        new(GlassLook.Clear, "transparente", "Transparente", "Tu fondo casi nítido", 0, 2, 0.9f),
        new(GlassLook.Smoked, "ahumado", "Ahumado", "Oscuro, el más legible", 0.52, 4, 5f, true),
        new(GlassLook.Milky, "escarchado", "Escarchado", "Blanco, letras oscuras", 0.52, 4, 5f, false),
        new(GlassLook.Aurora, "aurora", "Aurora", "Limpio y con más fondo", 0.04, 4, 5f),
    ];

    public static GlassKind Aurora => All[^1];

    public static GlassKind Of(string? id) => All.FirstOrDefault(k => k.Id == id) ?? All[0];

    /// <param name="cover">Lo que tapa según la transparencia elegida, de 0 a 1.</param>
    public double Strength(double cover) => Base + (1 - Base) * cover;
}
