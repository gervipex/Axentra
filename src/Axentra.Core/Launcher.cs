using System.Diagnostics;

namespace Axentra.Core;

public sealed record LaunchItem(string Name, string Path);

public static class Launcher
{
    /// <summary>Accesos directos del menú Inicio, sin repetidos ni desinstaladores.</summary>
    public static IReadOnlyList<LaunchItem> StartMenu() => Scan(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));

    /// <summary>El menú Inicio y las apps de la tienda, sin accesos a programas que ya no están.</summary>
    /// <param name="added">Programas sin instalar que ha añadido la persona.</param>
    public static IReadOnlyList<LaunchItem> AllApps(IEnumerable<string>? added = null) => (added ?? []).Where(p => !Apps.IsGone(p)).Select(FromPath).Concat(StartMenu().Where(i => !Apps.IsGone(i.Path))).Concat(StoreApps.List())
        .DistinctBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static IReadOnlyList<LaunchItem> Scan(params string[] folders)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return folders.Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*", options))
            .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".url", StringComparison.OrdinalIgnoreCase) && IsGame(f))
            .Select(FromPath)
            .Where(i => !i.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) && !i.Name.Contains("desinstalar", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // Steam y Epic dejan sus juegos como direcciones propias (steam://…); las demás son páginas web.
    private static bool IsGame(string file)
    {
        try { return File.ReadLines(file).Take(20).Any(l => l.StartsWith("URL=steam:", StringComparison.OrdinalIgnoreCase) || l.StartsWith("URL=com.epicgames.launcher:", StringComparison.OrdinalIgnoreCase)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static LaunchItem FromPath(string path)
    {
        var name = Directory.Exists(path) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) : Path.GetFileNameWithoutExtension(path);
        return WindowsNames.Translate(new(name.Length == 0 ? path : name, path));
    }

    private static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <summary>Abre una página de Configuración de Windows.</summary>
    public static void OpenSettings(string page) => Process.Start(new ProcessStartInfo(Explorer, "ms-settings:" + page))?.Dispose();

    public static void Open(LaunchItem item, bool asAdmin = false)
    {
        if (item.Path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal))
        {
            if (!asAdmin && !Shell.IsAdmin && StoreApps.Start(item.Path[StoreApps.Prefix.Length..])) return;
            Process.Start(new ProcessStartInfo(Explorer, $"\"{item.Path}\""))?.Dispose();
            return;
        }
        if (!Path.Exists(item.Path)) throw new FileNotFoundException($"{item.Name} ya no está en su sitio.");
        // Desde una Axentra con permisos, el Explorador abre el programa con los permisos normales.
        var info = asAdmin ? new ProcessStartInfo(item.Path) { UseShellExecute = true, Verb = "runas" }
            : Shell.IsAdmin ? new ProcessStartInfo(Explorer, $"\"{item.Path}\"")
            : new ProcessStartInfo(item.Path) { UseShellExecute = true };
        Process.Start(info)?.Dispose();
    }
}
