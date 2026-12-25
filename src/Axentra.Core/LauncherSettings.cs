namespace Axentra.Core;

/// <summary>Pantalla con todas las apps.</summary>
public sealed class LauncherSettings
{
    /// <summary>La tecla Windows abre el lanzador en lugar del menú Inicio.</summary>
    public bool Enabled { get; set; }
    public int Columns { get; set; } = 7;
    public int Rows { get; set; } = 5;
    public int IconSize { get; set; } = 84;
    /// <summary>La cuadrícula ya es la de estilo Mac; las guardadas antes de la 0.7.3 se pasan una vez.</summary>
    public bool HasMacGrid { get; set; }
    public bool ShowNames { get; set; } = true;
    /// <summary>De 0, casi transparente, a 100, opaco.</summary>
    public int Darkness { get; set; } = 45;
    /// <summary>Rutas en el orden elegido. Las que no están van detrás, por nombre.</summary>
    public List<string> Order { get; set; } = [];
    public List<string> Hidden { get; set; } = [];

    /// <summary>Quien no había tocado la cuadrícula pasa a la nueva; quien la eligió se queda con la suya.</summary>
    public void UseMacGrid()
    {
        if (HasMacGrid) return;
        HasMacGrid = true;
        if (this is not { Columns: 8, Rows: 5, IconSize: 60, Darkness: 70 }) return;
        var normal = new LauncherSettings();
        (Columns, IconSize, Darkness) = (normal.Columns, normal.IconSize, normal.Darkness);
    }

    /// <summary>Pone cada app en su sitio.</summary>
    public static IReadOnlyList<LaunchItem> Sort(IEnumerable<LaunchItem> items, IReadOnlyList<string> order)
    {
        var place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in order) place.TryAdd(path, place.Count);
        return items.OrderBy(i => place.GetValueOrDefault(i.Path, int.MaxValue)).ToList(); // conserva el orden de las demás
    }
}
