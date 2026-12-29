namespace Axentra.Core;

/// <summary>Un programa que se ha usado y no está fijado en el dock.</summary>
public sealed record RecentApp(string Key, string Title, string Path, string? Store);

/// <summary>Los últimos programas usados que no están fijados. Se guardan aparte: así no se vuelve a leer el dock entero con cada uno.</summary>
public sealed class RecentApps
{
    public const int Most = 3;
    public List<RecentApp> Items { get; set; } = [];

    /// <summary>Pone delante los que se acaban de abrir y quita los fijados. Devuelve la misma lista si no cambia nada.</summary>
    /// <param name="open">Los abiertos que no están fijados.</param>
    public static IReadOnlyList<RecentApp> Note(IReadOnlyList<RecentApp> before, IReadOnlyList<RecentApp> open, IReadOnlySet<string> pinned)
    {
        bool Has(IEnumerable<RecentApp> list, RecentApp app) => list.Any(a => a.Key.Equals(app.Key, StringComparison.OrdinalIgnoreCase));
        var next = open.Where(a => !Has(before, a)).Concat(before).Where(a => !pinned.Contains(a.Key)).ToList();
        // Los abiertos ya salen por estarlo: solo hace falta recordar unos pocos más.
        next = [.. next.Take(Most + open.Count)];
        return next.SequenceEqual(before) ? before : next;
    }

    /// <summary>Los que salen en el dock además de los abiertos.</summary>
    public static IEnumerable<RecentApp> Shown(IReadOnlyList<RecentApp> recent, IReadOnlySet<string> already) => recent.Where(a => !already.Contains(a.Key)).Take(Most);
}
