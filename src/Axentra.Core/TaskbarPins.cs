using System.Text;
using System.Text.RegularExpressions;

namespace Axentra.Core;

/// <summary>Lo que la persona tiene anclado en la barra de Windows. Solo se lee.</summary>
public static partial class TaskbarPins
{
    private static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public static IReadOnlyList<string> Read(IRegistryStore registry)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        var order = registry.Get(Hive.User, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband", "Favorites") as byte[];
        string[] links;
        try { links = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.lnk") : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { links = []; }
        var menu = Launcher.StartMenu();
        return Sort(links, order).Select(p => IsExplorer(p) ? Explorer : Apps.Settle(p, menu)).Select(p => Apps.IsGone(p) ? Moved(p) : p).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Algunas apps, como Claude, pasan a ser de la tienda al actualizarse: el acceso lleva a donde ya no están.
    private static string? Moved(string link) => link.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
        ? StoreApps.List().FirstOrDefault(a => a.Name.Equals(Path.GetFileNameWithoutExtension(link), StringComparison.CurrentCultureIgnoreCase))?.Path : null;

    private static string KeyOf(string pin) => PackageFamily.Of(pin) ?? ShellLink.Resolve(pin);

    /// <summary>Lo que se ha anclado en Windows desde la última vez se pone detrás. Lo que la persona quitó aquí no vuelve.</summary>
    /// <param name="seen">Lo que había anclado la última vez que se miró.</param>
    public static List<string> Update(IReadOnlyList<string> taskbar, IReadOnlyList<string> current, IReadOnlyList<string> seen)
    {
        var known = seen.Concat(current).Select(KeyOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. current, .. taskbar.Where(p => !known.Contains(KeyOf(p)))];
    }

    private static bool IsExplorer(string link) => Path.GetFileNameWithoutExtension(link) is "File Explorer" or "Windows Explorer" or "Explorador de archivos";

    [GeneratedRegex(@"[A-Za-z0-9.\-]{3,50}_[a-z0-9]{13}![A-Za-z0-9._\-]+")] private static partial Regex StoreId();

    /// <summary>Windows guarda el orden en una lista binaria: dentro van los nombres de los accesos directos y de las apps de la tienda.</summary>
    public static IReadOnlyList<string> Sort(IReadOnlyList<string> links, byte[]? order)
    {
        if (order is null) return links;
        var found = new List<(int At, string Path)>();
        foreach (var link in links)
        {
            // Lo que ya no está anclado puede haber dejado su acceso directo en la carpeta.
            var at = order.AsSpan().IndexOf(Encoding.Unicode.GetBytes(Path.GetFileName(link.Replace('\\', Path.DirectorySeparatorChar))));
            if (at >= 0) found.Add((at, link));
        }
        for (var shift = 0; shift < 2 && shift < order.Length; shift++)
            foreach (Match match in StoreId().Matches(Encoding.Unicode.GetString(order, shift, (order.Length - shift) & ~1)))
                found.Add((shift + match.Index * 2, StoreApps.Prefix + match.Value));
        return found.OrderBy(f => f.At).Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Qué poner en el dock la primera vez que se copia la barra. Si lo que había lo puso Axentra por su cuenta se cambia entero;
    /// si la persona lo había ordenado a su gusto, lo suyo se queda detrás.
    /// </summary>
    public static List<string> Merge(IReadOnlyList<string> taskbar, IReadOnlyList<string>? current, IReadOnlyList<string> automatic)
    {
        if (taskbar.Count == 0) return [.. current ?? automatic];
        var chosen = current is null || current.All(p => automatic.Contains(p, StringComparer.OrdinalIgnoreCase)) ? [] : current;
        return taskbar.Concat(chosen).DistinctBy(KeyOf, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>Nombre corto de una app de la tienda: une su identificador con la carpeta desde la que se ejecuta.</summary>
public static partial class PackageFamily
{
    [GeneratedRegex(@"\\(?:WindowsApps|SystemApps)\\([^\\_]+)_(?:[^\\]*_)?([a-z0-9]{13})(?:\\|$)", RegexOptions.IgnoreCase)] private static partial Regex Folder();

    public static string? Of(string path)
    {
        if (path.StartsWith(StoreApps.Prefix, StringComparison.OrdinalIgnoreCase)) return path[StoreApps.Prefix.Length..].Split('!')[0].ToLowerInvariant();
        if (path.Contains(@"\ImmersiveControlPanel", StringComparison.OrdinalIgnoreCase)) return "windows.immersivecontrolpanel_cw5n1h2txyewy";
        return Folder().Match(path) is { Success: true } match ? $"{match.Groups[1].Value}_{match.Groups[2].Value}".ToLowerInvariant() : null;
    }
}
