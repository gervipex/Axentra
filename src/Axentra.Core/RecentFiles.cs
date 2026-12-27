namespace Axentra.Core;

/// <summary>Los últimos archivos abiertos, los mismos que apunta Windows en su lista de recientes.</summary>
public static class RecentFiles
{
    public static IReadOnlyList<(string Name, string Path)> List(int most = 12)
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (!Directory.Exists(folder)) return [];
        return new DirectoryInfo(folder).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(60)
            .Select(f => ShellLink.Read(f.FullName).Target)
            // En una carpeta de red apagada, preguntar si existe tarda muchos segundos.
            .Where(t => t.Length > 0 && !t.StartsWith(@"\\", StringComparison.Ordinal) && File.Exists(t))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(most).Select(t => (Path.GetFileName(t), t)).ToList();
    }
}
