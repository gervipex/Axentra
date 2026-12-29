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
    /// <summary>Ya sale por nombre. Hasta la 0.8.16 salía por uso, y las apps cambiaban de sitio al abrirlas.</summary>
    public bool IsByName { get; set; }
    public bool ShowNames { get; set; } = true;
    /// <summary>De 0, casi transparente, a 100, opaco.</summary>
    public int Darkness { get; set; } = 45;
    /// <summary>Rutas en el orden elegido. Las que no están van detrás, por nombre.</summary>
    public List<string> Order { get; set; } = [];
    public List<string> Hidden { get; set; } = [];
    public const string Automatic = "automatico", Installed = "instaladas", Picked = "elegidas", Everything = "todas";
    /// <summary>Qué apps enseña: una de las cuatro de arriba. Vacío si se guardó antes de la 0.8.2.</summary>
    public string Shows { get; set; } = "";
    /// <summary>Hasta la 0.8.1 solo se elegía entre las usadas y todas.</summary>
    public bool OnlyUsed { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore] public string Mode => Shows is Automatic or Installed or Picked or Everything ? Shows : OnlyUsed ? Automatic : Everything;
    /// <summary>Las elegidas a mano, para <see cref="Picked"/>.</summary>
    public List<string> Chosen { get; set; } = [];
    /// <summary>Como <see cref="Order"/>, para cuando no se ven todas.</summary>
    public List<string> UsedOrder { get; set; } = [];
    /// <summary>Al buscar también salen cuentas, archivos y páginas de Configuración.</summary>
    public bool FindsMore { get; set; } = true;
    /// <summary>La barra espaciadora enseña el archivo marcado en el Explorador.</summary>
    public bool ShowsFiles { get; set; } = true;

    public List<LauncherFolder> Folders { get; set; } = [];
    /// <summary>Programas sin instalar, añadidos a mano. Salen siempre.</summary>
    public List<string> Added { get; set; } = [];
    /// <summary>Categoría puesta a mano a una app, por su ruta. Vacía si la persona no quiere que tenga.</summary>
    public Dictionary<string, string> Kinds { get; set; } = [];
    public bool ShowsKinds { get; set; } = true;
    public const string ByHand = "", ByUse = "uso", ByKind = "categoria";
    /// <summary>A mano, que parte del orden por nombre; por uso o por categoría.</summary>
    public string SortBy { get; set; } = ByHand;
    /// <summary>De 0, los iconos juntos en el centro, a 100, toda la pantalla.</summary>
    public int Spacing { get; set; } = 100;
    public const int SoftBlur = 0, NormalBlur = 1, StrongBlur = 2;
    public int Blur { get; set; } = NormalBlur;
    /// <summary>En centésimas: 100 es la de siempre y 200, el doble de deprisa.</summary>
    public int Speed { get; set; } = 100;
    /// <summary>El dock sigue a la vista con el lanzador abierto.</summary>
    public bool KeepsDock { get; set; }

    /// <summary>
    /// Las que se usan, de más a menos, y siempre las elegidas a mano. Con menos de seis, por ejemplo en un PC nuevo, salen todas las que no son extras.
    /// </summary>
    public static IReadOnlyList<LaunchItem> Used(IReadOnlyList<LaunchItem> items, Func<LaunchItem, double> use, Func<LaunchItem, bool> isExtra, Func<LaunchItem, bool> isChosen, int most)
    {
        var real = items.Where(i => isChosen(i) || !isExtra(i)).Select(i => (Item: i, Use: use(i), Chosen: isChosen(i))).ToList();
        var used = real.Where(r => r.Use >= 0.5 || r.Chosen).OrderByDescending(r => r.Chosen && r.Use < 0.5 ? 0.5 : r.Use).Take(most).Select(r => r.Item).ToList();
        return used.Count >= 6 ? used : real.OrderByDescending(r => r.Use).Select(r => r.Item).ToList();
    }

    /// <summary>Las apps que tocan según lo elegido.</summary>
    /// <param name="isFavorite">Marcada con la estrella: sale aunque sea del sistema.</param>
    /// <param name="isInDock">Puesta en el dock: cuenta como usada, pero no hace salir a las del sistema.</param>
    public static IReadOnlyList<LaunchItem> Select(string mode, IReadOnlyList<LaunchItem> items, IReadOnlyList<string> chosen, Func<LaunchItem, double> use, Func<LaunchItem, bool> isFavorite, Func<LaunchItem, bool> isInDock)
    {
        const int most = 40;
        if (mode == Everything) return items;
        if (mode == Picked && items.Where(i => chosen.Contains(i.Path, StringComparer.OrdinalIgnoreCase)).ToList() is { Count: > 0 } picked) return picked;
        var tools = Apps.Tools(items);
        bool IsExtra(LaunchItem item) => tools.Contains(item) || Apps.IsExtra(item);
        // Configuración es la única de Windows que sale siempre: se busca a menudo. Quien no la quiera la quita con el botón derecho.
        bool IsKept(LaunchItem item) => isFavorite(item) || Apps.IsSettings(item);
        var own = items.Where(i => IsKept(i) || !Apps.IsSystem(i)).ToList();
        return mode == Installed ? own.Where(i => IsKept(i) || !IsExtra(i)).OrderByDescending(use).ToList()
            : Used(own, use, IsExtra, i => IsKept(i) || isInDock(i) || Apps.IsGame(i), most);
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

    /// <summary>Olvida una vez el orden de antes, que se guardaba partiendo del de uso.</summary>
    public void UseNames()
    {
        if (IsByName) return;
        (IsByName, Order, UsedOrder) = (true, [], []);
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
