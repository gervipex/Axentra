namespace Axentra.Core;

/// <summary>Una carpeta del lanzador: solo agrupa iconos, en el disco no cambia nada.</summary>
public sealed class LauncherFolder
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Items { get; set; } = [];
    /// <summary>Como se la llama en el orden, junto a las rutas de las apps.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Key => LauncherFolders.Prefix + Id;
}

/// <summary>Crear, llenar y deshacer carpetas. Ninguna app se pierde: la que sale de una carpeta queda en su sitio.</summary>
public static class LauncherFolders
{
    public const string Prefix = "carpeta:";

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    public static bool IsFolder(string path) => path.StartsWith(Prefix, StringComparison.Ordinal);
    public static LauncherFolder? Find(LauncherSettings settings, string key) => settings.Folders.FirstOrDefault(f => Same(f.Key, key));

    /// <summary>Junta dos apps en el sitio de la primera.</summary>
    public static LauncherFolder Create(LauncherSettings settings, string onto, string dropped, string name)
    {
        var folder = new LauncherFolder { Id = Guid.NewGuid().ToString("N")[..8], Name = name, Items = [onto, dropped] };
        Forget(settings, dropped);
        foreach (var other in settings.Folders) other.Items.RemoveAll(p => Same(p, onto));
        settings.Folders.Add(folder);
        Replace(settings, onto, [folder.Key]);
        Clean(settings);
        return folder;
    }

    public static void Add(LauncherSettings settings, string key, string path)
    {
        if (Find(settings, key) is not { } folder || folder.Items.Exists(p => Same(p, path))) return;
        Forget(settings, path);
        folder.Items.Add(path);
        Clean(settings);
    }

    /// <summary>La app queda justo detrás de la carpeta. Con una sola dentro, la carpeta se deshace.</summary>
    public static void TakeOut(LauncherSettings settings, string key, string path)
    {
        if (Find(settings, key) is not { } folder || folder.Items.RemoveAll(p => Same(p, path)) == 0) return;
        Replace(settings, key, [key, path]);
        Clean(settings);
    }

    /// <summary>Sus apps vuelven a la cuadrícula, donde estaba la carpeta.</summary>
    public static void Dissolve(LauncherSettings settings, string key)
    {
        if (Find(settings, key) is not { } folder) return;
        settings.Folders.Remove(folder);
        Replace(settings, key, folder.Items);
    }

    public static void Rename(LauncherSettings settings, string key, string name)
    {
        if (Find(settings, key) is { } folder && name.Trim() is { Length: > 0 } good) folder.Name = good;
    }

    // Una app está en un solo sitio: en la cuadrícula o en una carpeta.
    private static void Forget(LauncherSettings settings, string path)
    {
        settings.Order.RemoveAll(p => Same(p, path));
        settings.UsedOrder.RemoveAll(p => Same(p, path));
        foreach (var other in settings.Folders) other.Items.RemoveAll(p => Same(p, path));
    }

    private static void Clean(LauncherSettings settings)
    {
        foreach (var folder in settings.Folders.Where(f => f.Items.Count < 2).ToList()) Dissolve(settings, folder.Key);
    }

    private static void Replace(LauncherSettings settings, string path, IReadOnlyList<string> by)
    {
        foreach (var order in new[] { settings.Order, settings.UsedOrder })
            if (order.FindIndex(p => Same(p, path)) is >= 0 and var at)
            {
                order.RemoveAt(at);
                order.InsertRange(at, by);
            }
    }
}
