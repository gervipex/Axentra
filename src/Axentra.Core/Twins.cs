using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Axentra.Core;

/// <summary>Una de las veces que está guardado el mismo archivo.</summary>
/// <param name="Changed">Cuándo cambió por última vez, para saber si sigue siendo el que se comparó.</param>
public sealed record TwinCopy(string Path, DateTime Created, DateTime Changed)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Place => System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <summary>El mismo archivo guardado más de una vez. La primera copia es la que mejor puesta está.</summary>
public sealed record TwinGroup(long Bytes, IReadOnlyList<TwinCopy> Copies)
{
    public long Extra => Bytes * (Copies.Count - 1);
}

/// <summary>Busca archivos repetidos en las carpetas de la persona, por lo que llevan dentro. Solo lee, y solo cuando se le pide.</summary>
public static partial class Twins
{
    /// <summary>Por debajo no merece la pena leerlos.</summary>
    public const long Little = 1 << 20;
    private const int Edge = 64 << 10;
    private const FileAttributes InCloud = FileAttributes.Offline | (FileAttributes)0x400000 | (FileAttributes)0x40000;

    private static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".jpg", ".jpeg", ".png", ".heic", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".raw", ".cr2", ".nef", ".arw", ".dng", ".psd",
        ".doc", ".docx", ".xls", ".xlsx", ".xlsm", ".ppt", ".pptx", ".pdf", ".csv", ".odt", ".rtf", ".epub", ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".wma", ".zip", ".rar", ".7z", ".iso", ".exe", ".msi", ".msix", ".apk",
    };

    // Partidas, proyectos y programas: ahí una copia igual suele hacer falta.
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", "My Games", "Mis juegos", "Rockstar Games", "Electronic Arts", "EA Games", "EA SPORTS", "steamapps", "SteamLibrary", "Epic Games", "Riot Games", "XboxGames", "Saved Games", "Battlefield", "Call of Duty", "Ubisoft", "WindowsPowerShell", "PowerShell",
    };
    private static bool IsSkipped(string folder) => folder.StartsWith('.') || Skipped.Contains(folder) || folder.StartsWith("FC 2", StringComparison.OrdinalIgnoreCase) || folder.StartsWith("FIFA ", StringComparison.OrdinalIgnoreCase);

    // Un programa o un proyecto guardado entre los documentos: se reconoce por lo que lleva dentro.
    private static bool IsProgram(string folder)
    {
        try { return Directory.Exists(Path.Combine(folder, ".git")) || Directory.EnumerateFiles(folder, "*.dll").Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <param name="told">Cuánto lleva leído y cuánto le toca leer, de vez en cuando.</param>
    public static IReadOnlyList<TwinGroup> Find(IReadOnlyList<string> folders, Action<long, long> told, CancellationToken stop)
    {
        var sizes = new Dictionary<long, List<TwinCopy>>();
        foreach (var folder in FileFinder.Outermost(folders).Where(Directory.Exists)) Collect(folder, sizes, stop, 0);
        // Con el mismo tamaño, primero el principio y el final: casi nunca hace falta leer el archivo entero.
        var close = new List<(long Bytes, List<TwinCopy> Copies)>();
        foreach (var (bytes, copies) in sizes.Where(s => s.Value.Count > 1))
            foreach (var same in Split(copies, c => HashOf(c.Path, bytes, true, null, stop))) close.Add((bytes, same));
        long read = 0, all = close.Sum(c => c.Bytes * c.Copies.Count), step = 0;
        var groups = new List<TwinGroup>();
        foreach (var (bytes, copies) in close.OrderByDescending(c => c.Bytes))
            foreach (var same in Split(copies, c => HashOf(c.Path, bytes, bytes <= 2 * Edge, Tell, stop))) groups.Add(new(bytes, Order(same)));
        return groups.OrderByDescending(g => g.Extra).ToList();

        void Tell(int more)
        {
            const long often = 64 << 20;
            read += more;
            if (read / often == step) return;
            step = read / often;
            told(read, all);
        }
    }

    private static void Collect(string folder, Dictionary<long, List<TwinCopy>> sizes, CancellationToken stop, int depth)
    {
        const int deepest = 60;
        stop.ThrowIfCancellationRequested();
        if (depth > deepest || depth > 0 && IsProgram(folder)) return;
        var inside = new List<string>();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        try
        {
            foreach (var (path, isFolder, bytes, created, changed) in new FileSystemEnumerable<(string, bool, long, DateTime, DateTime)>(folder,
                (ref FileSystemEntry e) => (e.ToFullPath(), e.IsDirectory, e.IsDirectory || (e.Attributes & InCloud) != 0 ? 0 : e.Length, e.CreationTimeUtc.UtcDateTime, e.LastWriteTimeUtc.UtcDateTime), options))
            {
                if (isFolder) { if (!IsSkipped(Path.GetFileName(path))) inside.Add(path); continue; }
                if (bytes < Little || !Kinds.Contains(Path.GetExtension(path))) continue;
                if (!sizes.TryGetValue(bytes, out var same)) sizes[bytes] = same = [];
                same.Add(new(path, created, changed));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var next in inside) Collect(next, sizes, stop, depth + 1);
    }

    private static IEnumerable<List<TwinCopy>> Split(List<TwinCopy> copies, Func<TwinCopy, string?> hash) =>
        copies.Select(c => (Copy: c, Hash: hash(c))).Where(c => c.Hash is not null).GroupBy(c => c.Hash).Select(g => g.Select(c => c.Copy).ToList()).Where(g => g.Count > 1).ToList();

    /// <returns>Null si no se deja leer o ya no mide lo mismo.</returns>
    private static string? HashOf(string path, long bytes, bool onlyEdges, Action<int>? told, CancellationToken stop)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            if (file.Length != bytes) return null;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[onlyEdges ? Edge : 1 << 20];
            if (onlyEdges && bytes > 2 * Edge)
            {
                file.ReadExactly(buffer);
                hash.AppendData(buffer);
                file.Position = bytes - Edge;
                file.ReadExactly(buffer);
                hash.AppendData(buffer);
            }
            else
                for (int got; (got = file.Read(buffer)) > 0; told?.Invoke(got))
                {
                    stop.ThrowIfCancellationRequested();
                    hash.AppendData(buffer, 0, got);
                }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    [GeneratedRegex(@"\(\d+\)$|\bcop(ia|y)\b|^Copia de ", RegexOptions.IgnoreCase)] private static partial Regex CopyName();
    /// <summary>Lleva el nombre que pone Windows a una copia, como «foto (1)» o «foto - copia».</summary>
    public static bool IsNamedCopy(string name) => CopyName().IsMatch(Path.GetFileNameWithoutExtension(name));

    private static readonly string Desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static bool IsUnder(string path, string folder) => folder.Length > 0 && path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    /// <summary>En Descargas y en el Escritorio las cosas están de paso.</summary>
    private static int Passing(string path) => Home.Length > 0 && IsUnder(path, Path.Combine(Home, "Downloads")) ? 2 : IsUnder(path, Desk) ? 1 : 0;

    /// <summary>Delante la que mejor está: ordenada en una carpeta, sin nombre de copia y la más antigua.</summary>
    public static IReadOnlyList<TwinCopy> Order(IEnumerable<TwinCopy> copies) =>
        copies.OrderBy(c => Passing(c.Path)).ThenBy(c => IsNamedCopy(c.Name)).ThenBy(c => c.Created).ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Sobra a simple vista. Dos iguales en carpetas ordenadas pueden estar ahí a propósito: esas las decide la persona.</summary>
    public static bool IsSpare(TwinGroup group, TwinCopy copy) => copy != group.Copies[0] && (Passing(copy.Path) > 0 || IsNamedCopy(copy.Name));

    /// <summary>Las que se pueden quitar ahora mismo: siguen como se compararon, y se queda otra igual que tampoco ha cambiado.</summary>
    public static IReadOnlyList<TwinCopy> Removable(TwinGroup group, IReadOnlyCollection<TwinCopy> chosen) =>
        group.Copies.Any(c => !chosen.Contains(c) && IsSame(c, group.Bytes)) ? chosen.Where(c => IsSame(c, group.Bytes)).ToList() : [];

    private static bool IsSame(TwinCopy copy, long bytes)
    {
        try { return new FileInfo(copy.Path) is { Exists: true } file && file.Length == bytes && file.LastWriteTimeUtc == copy.Changed; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
