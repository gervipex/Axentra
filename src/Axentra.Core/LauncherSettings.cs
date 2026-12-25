namespace Axentra.Core;

/// <summary>Pantalla con todas las apps.</summary>
public sealed class LauncherSettings
{
    /// <summary>La tecla Windows abre el lanzador en lugar del menú Inicio.</summary>
    public bool Enabled { get; set; }
    public int Columns { get; set; } = 8;
    public int Rows { get; set; } = 5;
    public int IconSize { get; set; } = 60;
    public bool ShowNames { get; set; } = true;
    /// <summary>De 0, casi transparente, a 100, opaco.</summary>
    public int Darkness { get; set; } = 70;
    /// <summary>Rutas en el orden elegido. Las que no están van detrás, por nombre.</summary>
    public List<string> Order { get; set; } = [];
    public List<string> Hidden { get; set; } = [];

    /// <summary>Pone cada app en su sitio.</summary>
    public static IReadOnlyList<LaunchItem> Sort(IEnumerable<LaunchItem> items, IReadOnlyList<string> order)
    {
        var place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in order) place.TryAdd(path, place.Count);
        return items.OrderBy(i => place.GetValueOrDefault(i.Path, int.MaxValue)).ToList(); // conserva el orden de las demás
    }
}
