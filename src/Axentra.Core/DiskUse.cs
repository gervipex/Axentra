using System.IO.Enumeration;
using System.Runtime.InteropServices;

namespace Axentra.Core;

public enum SpaceKind { Games, Programs, Videos, Pictures, Documents, Other, Windows }

/// <summary>Algo que ocupa mucho: un juego entero o un archivo de la persona.</summary>
/// <param name="Changed">La última vez que cambió.</param>
public sealed record BigThing(string Path, long Bytes, SpaceKind Kind, bool IsFolder, DateTime Changed)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Place => System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <param name="Old">Lo que hay en Descargas sin tocar desde hace más de un año.</param>
public sealed record SpaceReport(IReadOnlyDictionary<SpaceKind, long> Kinds, IReadOnlyList<BigThing> Biggest, long Old, int OldCount, long Total, long Free);

/// <summary>Mira qué ocupa un disco. Solo lee nombres y tamaños, y solo cuando se le pide.</summary>
public sealed class DiskUse
{
    /// <summary>Lo que ocupa menos no se nombra: quitarlo no serviría de nada.</summary>
    public const long Big = 200L << 20;
    private const int Most = 40;
    // Un archivo que solo está en la nube tiene tamaño y aquí no ocupa nada.
    private const FileAttributes InCloud = FileAttributes.Offline | (FileAttributes)0x400000 | (FileAttributes)0x40000;
    // Comprimido por Windows o con huecos: ocupa menos de lo que mide.
    private const FileAttributes Shrunk = FileAttributes.Compressed | FileAttributes.SparseFile;
    private static readonly EnumerationOptions Everything = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, BufferSize = 1 << 16 };

    // Un disco rápido contesta a varias preguntas a la vez.
    private readonly SemaphoreSlim _helpers = new(Math.Clamp(Environment.ProcessorCount, 2, 6));
    private readonly long[] _kinds = new long[Enum.GetValues<SpaceKind>().Length];
    private readonly PriorityQueue<BigThing, long> _biggest = new();
    private readonly string _downloads;
    private readonly DateTime _year;
    private readonly CancellationToken _stop;
    private long _old, _read;
    private int _oldCount;

    private DiskUse(string downloads, DateTime now, CancellationToken stop) => (_downloads, _year, _stop) = (downloads, now.AddYears(-1), stop);

    /// <param name="root">La raíz del disco, como C:\.</param>
    /// <param name="told">Cuántos bytes lleva mirados, de vez en cuando.</param>
    public static SpaceReport Read(string root, long total, long free, string downloads, DateTime now, Action<long> told, CancellationToken stop)
    {
        var use = new DiskUse(downloads, now, stop);
        use.Enter(root, "", null, told, 0);
        stop.ThrowIfCancellationRequested();
        // Lo de Windows no se recorre: es todo lo que no es de lo demás, con la memoria en disco, las copias y lo que no se deja leer.
        use._kinds[(int)SpaceKind.Windows] = Math.Max(0, total - free - use._kinds.Sum());
        var biggest = use._biggest.UnorderedItems.Select(i => i.Element).OrderByDescending(b => b.Bytes).ToList();
        return new(Enum.GetValues<SpaceKind>().ToDictionary(k => k, k => use._kinds[(int)k]), biggest, use._old, use._oldCount, total, free);
    }

    // Las carpetas se cuentan desde la raíz del disco, sin la letra.
    private static readonly string[] Skipped = [@"\Windows", @"\$Recycle.Bin", @"\System Volume Information", @"\$WinREAgent", @"\Recovery", @"\Windows.old", @"\$WINDOWS.~BT"];
    private static readonly string[] Installed = [@"\Program Files", @"\Program Files (x86)", @"\ProgramData"];
    private static readonly string[] GameStores = [@"\steamapps\common", @"\Epic Games", @"\EA Games", @"\Origin Games", @"\Riot Games", @"\XboxGames", @"\Ubisoft Game Launcher\games", @"\GOG Galaxy\Games", @"\GOG Games"];

    /// <summary>Dentro de esa carpeta cada carpeta es un juego.</summary>
    public static bool HoldsGames(string place) => GameStores.Any(s => place.EndsWith(s, StringComparison.OrdinalIgnoreCase));
    public static bool IsSkipped(string place) => Skipped.Contains(place, StringComparer.OrdinalIgnoreCase);

    /// <summary>De programas: ahí los archivos sueltos no se ofrecen para borrar.</summary>
    public static bool IsInstalled(string place) => Installed.Contains(place, StringComparer.OrdinalIgnoreCase)
        || place.Count(c => c == '\\') == 3 && place.StartsWith(@"\Users\", StringComparison.OrdinalIgnoreCase) && place.EndsWith(@"\AppData", StringComparison.OrdinalIgnoreCase);

    public static SpaceKind KindOf(ReadOnlySpan<char> name)
    {
        var dot = name.LastIndexOf('.');
        return dot < 0 ? SpaceKind.Other : name[dot..].ToString().ToLowerInvariant() switch
        {
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".webm" or ".m4v" or ".mpg" or ".mpeg" or ".flv" or ".ts" => SpaceKind.Videos,
            ".jpg" or ".jpeg" or ".png" or ".heic" or ".gif" or ".bmp" or ".webp" or ".tif" or ".tiff" or ".raw" or ".cr2" or ".nef" or ".arw" or ".dng" or ".psd" => SpaceKind.Pictures,
            ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".pdf" or ".txt" or ".csv" or ".odt" or ".rtf" or ".pst" or ".ost" => SpaceKind.Documents,
            _ => SpaceKind.Other,
        };
    }

    /// <param name="within">Todo lo de dentro es de esto; null si depende de cada archivo.</param>
    /// <returns>Lo que ocupa la carpeta entera.</returns>
    private long Enter(string folder, string place, SpaceKind? within, Action<long> told, int depth)
    {
        const int deepest = 120;
        const long worth = 1 << 20; // por debajo no compensa preguntar
        if (_stop.IsCancellationRequested || depth > deepest) return 0;
        long own = 0;
        var inside = new List<string>();
        var isOldPlace = folder.Equals(_downloads, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(_downloads + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        try
        {
            var entries = new FileSystemEnumerable<(string? Folder, long Bytes)>(folder, (ref FileSystemEntry e) =>
            {
                if (e.IsDirectory) return (e.FileName.ToString(), 0);
                var bytes = (e.Attributes & InCloud) != 0 ? 0 : (e.Attributes & Shrunk) != 0 && e.Length >= worth ? OnDisk(e.ToFullPath(), e.Length) : e.Length;
                if (bytes == 0) return (null, 0);
                var kind = within ?? KindOf(e.FileName);
                Interlocked.Add(ref _kinds[(int)kind], bytes);
                if (within is not null) return (null, bytes);
                var changed = e.LastWriteTimeUtc.UtcDateTime;
                // Al bajarlo se queda la fecha que traía: cuenta también cuándo llegó.
                if (isOldPlace && changed < _year && e.CreationTimeUtc.UtcDateTime < _year) { Interlocked.Add(ref _old, bytes); Interlocked.Increment(ref _oldCount); }
                // En la raíz del disco están los de Windows, como el de la memoria virtual.
                if (bytes >= Big && place.Length > 0 && (e.Attributes & FileAttributes.System) == 0) Keep(new(e.ToFullPath(), bytes, kind, false, changed));
                return (null, bytes);
            }, Everything);
            foreach (var (name, bytes) in entries)
            {
                own += bytes;
                if (name is not null) inside.Add(name);
                if (_stop.IsCancellationRequested) return own;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        const long step = 1L << 30;
        var read = Interlocked.Add(ref _read, own);
        if (read / step != (read - own) / step) told(read);
        const int split = 6;
        var areGames = HoldsGames(place);
        var others = new List<Thread>();
        foreach (var name in inside)
        {
            var next = $@"{place}\{name}";
            if (IsSkipped(next)) continue;
            var path = Path.Combine(folder, name);
            // En Archivos de programa también hay tiendas de juegos.
            var kind = HoldsGames(next) || areGames ? SpaceKind.Games : within ?? (IsInstalled(next) ? SpaceKind.Programs : null);
            void Go()
            {
                var bytes = Enter(path, next, kind, told, depth + 1);
                if (areGames && bytes >= Big) Keep(new(path, bytes, SpaceKind.Games, true, default));
                Interlocked.Add(ref own, bytes);
            }
            if (depth >= split || !_helpers.Wait(0)) { Go(); continue; }
            var other = new Thread(() => { try { Go(); } finally { _helpers.Release(); } }) { IsBackground = true, Priority = Thread.CurrentThread.Priority, Name = "Espacio" };
            other.Start();
            others.Add(other);
        }
        foreach (var other in others) other.Join();
        return own;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetCompressedFileSizeW(string file, out uint high);

    private static long OnDisk(string file, long length)
    {
        if (!OperatingSystem.IsWindows()) return length;
        const uint failed = uint.MaxValue;
        var low = GetCompressedFileSizeW(file, out var high);
        return low == failed && Marshal.GetLastPInvokeError() != 0 ? length : (long)high << 32 | low;
    }

    private void Keep(BigThing thing)
    {
        lock (_biggest)
        {
            _biggest.Enqueue(thing, thing.Bytes);
            if (_biggest.Count > Most) _biggest.Dequeue();
        }
    }
}
