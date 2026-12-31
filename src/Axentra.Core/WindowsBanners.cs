namespace Axentra.Core;

/// <summary>Lo que se ha cambiado, para dejarlo como estaba.</summary>
public sealed class BannerNotes
{
    /// <summary>Programas a los que se les ha apagado el cartel, con lo que tenían puesto: -1 si nada.</summary>
    public Dictionary<string, int> Before { get; set; } = [];
    /// <summary>Programas que han mandado una llamada o una alarma: esas llevan botones que solo pone Windows.</summary>
    public HashSet<string> Kept { get; set; } = [];
}

/// <summary>
/// El cartel con el que Windows avisa de una notificación. Se apaga programa a programa con el mismo ajuste que tiene Configuración, y todas siguen llegando a Windows:
/// solo cambia quién las enseña. Mientras Axentra no esté abierta, vuelve a estar como lo tenía la persona.
/// </summary>
public static class WindowsBanners
{
    private const string Name = "ShowBanner";
    private const int Nothing = -1;
    // Alarmas y llamadas al móvil: siempre con Windows.
    private static readonly string[] Always = ["Microsoft.WindowsAlarms", "Microsoft.YourPhone"];

    private static string KeyOf(string app) => $@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\{app}";

    /// <summary>La persona no ha apagado los avisos de ese programa.</summary>
    public static bool MayShow(string app, BannerNotes notes, IRegistryStore registry) =>
        notes.Before.TryGetValue(app, out var before) ? before != 0 : registry.Get(Hive.User, KeyOf(app), Name) is not 0;

    /// <summary>Los que tienen que quedarse con el cartel de Windows.</summary>
    public static bool IsKept(string app, BannerNotes notes) => notes.Kept.Contains(app) || Always.Any(a => app.StartsWith(a, StringComparison.OrdinalIgnoreCase));

    /// <summary>Apaga los que falten. Se apunta antes de tocar nada: si Axentra se cerrara a medias, se sabe qué hay que devolver.</summary>
    public static void Quiet(IEnumerable<string> apps, IEnumerable<string> calls, string file, IRegistryStore registry)
    {
        var notes = SharedFile.Load<BannerNotes>(file);
        var kept = calls.Where(a => !notes.Kept.Contains(a)).ToList();
        var fresh = apps.Where(a => a.Length > 0 && !notes.Before.ContainsKey(a) && !kept.Contains(a) && !IsKept(a, notes) && registry.Get(Hive.User, KeyOf(a), Name) is not 0).Distinct().ToList();
        if (fresh.Count == 0 && kept.Count == 0) return;
        var back = notes.Before.Where(b => kept.Contains(b.Key)).ToList();
        SharedFile.Change<BannerNotes>(file, n =>
        {
            foreach (var app in fresh) n.Before[app] = registry.Get(Hive.User, KeyOf(app), Name) is int before ? before : Nothing;
            n.Kept.UnionWith(kept);
        });
        foreach (var app in fresh) registry.Set(Hive.User, KeyOf(app), Name, 0);
        foreach (var (app, before) in back) Return(app, before, registry);
        if (back.Count > 0) SharedFile.Change<BannerNotes>(file, n => { foreach (var (app, _) in back) n.Before.Remove(app); });
    }

    public static void Restore(string file, IRegistryStore registry)
    {
        var notes = SharedFile.Load<BannerNotes>(file);
        if (notes.Before.Count == 0) return;
        foreach (var (app, before) in notes.Before) Return(app, before, registry);
        SharedFile.Change<BannerNotes>(file, n => n.Before.Clear());
    }

    // Si la persona lo ha vuelto a encender mientras tanto, manda lo suyo.
    private static void Return(string app, int before, IRegistryStore registry)
    {
        if (registry.Get(Hive.User, KeyOf(app), Name) is not 0) return;
        if (before == Nothing) registry.Delete(Hive.User, KeyOf(app), Name); else registry.Set(Hive.User, KeyOf(app), Name, before);
    }
}
