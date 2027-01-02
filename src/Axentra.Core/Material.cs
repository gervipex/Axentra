namespace Axentra.Core;

/// <summary>El material elegido en Apariencia. Lo que no se ha tocado a mano sale del propio material.</summary>
public sealed class MaterialChoice
{
    public string Kind { get; set; } = Material.Normal;
    /// <summary>También en la barra de cristal, la barra superior y el dock; si no, solo en paneles, menús, avisos y tarjetas.</summary>
    public bool Everywhere { get; set; } = true;
    /// <summary>De 0, opaco, a 100, sin nada de color.</summary>
    public int? Clear { get; set; }
    public int? Blur { get; set; }
    public int? Edge { get; set; }
    public int? Shade { get; set; }
    /// <summary>Viveza de lo que se ve detrás; 100 es tal cual.</summary>
    public int? Color { get; set; }
    public int? Contrast { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public bool IsTouched => (Clear ?? Blur ?? Edge ?? Shade ?? Color ?? Contrast) is not null;

    /// <summary>null: cada superficie, con el cristal de siempre.</summary>
    public Material? Resolve() => Kind == Material.Normal && !IsTouched ? null : Shown;

    /// <summary>Lo que enseñan los controles, aunque se use el cristal de siempre.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Material Shown
    {
        get
        {
            var made = Material.Of(Kind);
            return made with
            {
                Clear = Math.Clamp(Clear ?? made.Clear, 0, 100), Blur = Math.Clamp(Blur ?? made.Blur, 0, Material.MostBlur), Edge = Math.Clamp(Edge ?? made.Edge, 0, 100), Shade = Math.Clamp(Shade ?? made.Shade, 0, 100),
                Color = Math.Clamp(Color ?? made.Color, Material.LeastColor, Material.MostColor), Contrast = Math.Clamp(Contrast ?? made.Contrast, Material.LeastContrast, Material.MostContrast),
            };
        }
    }
}

/// <summary>De qué está hecha una superficie translúcida. Es el único sitio donde se dice cómo es cada material.</summary>
/// <param name="Tint">El color que lleva encima.</param>
/// <param name="Clear">Cuánto deja ver, de 0 a 100.</param>
/// <param name="Blur">Desenfoque de lo de detrás, en puntos.</param>
/// <param name="Edge">Lo que se ve el filo blanco, de 0 a 100.</param>
/// <param name="Shade">Lo que se ve la sombra, de 0 a 100.</param>
/// <param name="IsDark">Sus letras son claras.</param>
public sealed record Material(string Kind, string Name, string Detail, uint Tint, int Clear, int Blur, int Edge, int Shade, int Color, int Contrast, bool IsDark)
{
    public const string Normal = "ahora";
    public const int MostBlur = 80, LeastColor = 50, MostColor = 250, LeastContrast = 80, MostContrast = 130;

    public static readonly IReadOnlyList<Material> All =
    [
        new(Normal, "Como ahora", "Lo que ves hoy", 0xFF122632, 74, 20, 30, 35, 150, 100, true),
        new("claro", "Claro", "Blanco y luminoso", 0xFFFFFFFF, 45, 24, 60, 25, 160, 100, false),
        new("oscuro", "Oscuro", "Ahumado", 0xFF0E141A, 50, 24, 22, 45, 140, 100, true),
        new("acrilico", "Acrílico", "Más color de detrás", 0xFF283C4A, 66, 38, 25, 35, 210, 105, true),
        new("esmerilado", "Esmerilado", "Muy borroso", 0xFFE1EAEE, 58, 60, 50, 25, 120, 100, false),
        new("liso", "Liso", "Sin transparencia", 0xFF1B262E, 0, 0, 18, 40, 100, 100, true),
    ];

    /// <summary>Uno que no se conoce, de una versión más nueva, se ve como siempre.</summary>
    public static Material Of(string kind) => All.FirstOrDefault(m => m.Kind == kind) ?? All[0];

    public double Cover => 1 - Clear / 100.0;
    public bool IsSolid => Clear == 0;

    /// <summary>Cómo se reduce y desenfoca lo de detrás: lo muy borroso se hace más pequeño, que cuesta menos y se ve igual.</summary>
    public GlassKind Glass
    {
        get
        {
            var smaller = Blur <= 30 ? 3 : 6;
            return new(GlassLook.Frosted, 0, smaller, Math.Max(0.3f, (float)Blur / smaller));
        }
    }
}
