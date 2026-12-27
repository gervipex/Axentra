using System.Runtime.InteropServices;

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

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryStringW(uint flags, uint kind, string extension, string? verb, [Out] char[] text, ref uint length);

    /// <summary>El programa que abre los archivos de esa extensión, o null.</summary>
    private static string? OpenerOf(string extension)
    {
        const uint executable = 2;
        var text = new char[1024];
        var length = (uint)text.Length;
        return extension.Length > 1 && AssocQueryStringW(0, executable, extension, null, text, ref length) == 0 && length > 1 ? new string(text, 0, (int)length - 1) : null;
    }

    /// <summary>Los recientes que se abren con un programa.</summary>
    public static IReadOnlyList<(string Name, string Path)> For(string program, int most = 8) => Of(List(40), OpenerOf, program, most);

    public static IReadOnlyList<(string Name, string Path)> Of(IReadOnlyList<(string Name, string Path)> files, Func<string, string?> opener, string program, int most)
    {
        var openers = files.Select(f => Path.GetExtension(f.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(e => e, opener, StringComparer.OrdinalIgnoreCase);
        return files.Where(f => program.Equals(openers[Path.GetExtension(f.Path)], StringComparison.OrdinalIgnoreCase)).Take(most).ToList();
    }
}
