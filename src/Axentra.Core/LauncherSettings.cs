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
    /// <summary>Enseña solo las que se usan, con las más usadas delante.</summary>
    public bool OnlyUsed { get; set; } = true;
    /// <summary>Como <see cref="Order"/>, para cuando se ven solo las que se usan.</summary>
    public List<string> UsedOrder { get; set; } = [];

    /// <summary>
    /// Las que se usan, de más a menos, y siempre las elegidas a mano. Con menos de seis, por ejemplo en un PC nuevo, salen todas las que no son extras.
    /// </summary>
    public static IReadOnlyList<LaunchItem> Used(IReadOnlyList<LaunchItem> items, Func<LaunchItem, double> use, Func<LaunchItem, bool> isExtra, Func<LaunchItem, bool> isChosen, int most)
    {
        var real = items.Where(i => isChosen(i) || !isExtra(i)).Select(i => (Item: i, Use: use(i), Chosen: isChosen(i))).ToList();
        var used = real.Where(r => r.Use >= 0.5 || r.Chosen).OrderByDescending(r => r.Chosen && r.Use < 0.5 ? 0.5 : r.Use).Take(most).Select(r => r.Item).ToList();
        return used.Count >= 6 ? used : real.OrderByDescending(r => r.Use).Select(r => r.Item).ToList();
    }

    /// <summary>Quien no había tocado la cuadrícula pasa a la nueva; quien la eligió se queda con la suya.</summary>
    public void UseMacGrid()
    {
        if (HasMacGrid) return;
        HasMacGrid = true;
        if (this is not { Columns: 8, Rows: 5, IconSize: 60, Darkness: 70 }) return;
        var normal = new LauncherSettings();
        (Columns, IconSize, Darkness) = (normal.Columns, normal.IconSize, normal.Darkness);
    }

    /// <summary>El orden nuevo de lo que se ve, sin olvidar el sitio de lo que ahora no se ve.</summary>
    public static List<string> Reorder(IReadOnlyList<string> shown, IReadOnlyList<string> before) =>
        [.. shown, .. before.Except(shown, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Pone cada app en su sitio.</summary>
    public static IReadOnlyList<LaunchItem> Sort(IEnumerable<LaunchItem> items, IReadOnlyList<string> order)
    {
        var place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in order) place.TryAdd(path, place.Count);
        return items.OrderBy(i => place.GetValueOrDefault(i.Path, int.MaxValue)).ToList(); // conserva el orden de las demás
    }
}
