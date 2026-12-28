using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Axentra.Core;

/// <param name="Created">Momento de inicio; distingue dos programas que reutilizan el mismo número.</param>
public sealed record ProcessSample(int Id, int ParentId, long Created, string Name, string Title, string? Path,
    long MemoryBytes, double? CpuPercent, double? BytesPerSecond, int Threads, bool IsProtected);

public sealed class ProcessService
{
    // Cerrar cualquiera de estos apaga la sesión, el equipo o la protección antivirus.
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "Secure System", "Memory Compression", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost", "explorer", "sihost", "conhost", "MsMpEng", "Axentra",
    };

    private static readonly Dictionary<string, string> Titles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["System"] = "Sistema (núcleo de Windows)", ["Memory Compression"] = "Compresión de memoria",
        ["Registry"] = "Registro de Windows", ["Secure System"] = "Sistema seguro",
    };

    private sealed record Counters(long Cpu, long Bytes, string Title, string? Path);
    private Dictionary<(int, long), Counters> _previous = [];
    private long _stamp;

    public static bool IsCritical(string name) => Critical.Contains(name);

    /// <summary>Todos los procesos, con el uso desde la llamada anterior.</summary>
    public IReadOnlyList<ProcessSample> Sample()
    {
        var now = Stopwatch.GetTimestamp();
        var seconds = _stamp == 0 ? 0 : Stopwatch.GetElapsedTime(_stamp, now).TotalSeconds;
        _stamp = now;
        var current = new Dictionary<(int, long), Counters>();
        var samples = new List<ProcessSample>();
        foreach (var raw in Read())
        {
            var key = (raw.Id, raw.Created);
            var before = _previous.GetValueOrDefault(key);
            var path = before is null ? PathOf(raw.Id) : before.Path;
            var title = before?.Title ?? TitleOf(raw.Name, path);
            current[key] = new(raw.Cpu, raw.Bytes, title, path);
            var known = before is not null && seconds > 0;
            samples.Add(new(raw.Id, raw.ParentId, raw.Created, raw.Name, title, path, raw.Memory,
                known ? Math.Clamp((raw.Cpu - before!.Cpu) / (seconds * TimeSpan.TicksPerSecond * Environment.ProcessorCount) * 100, 0, 100) : null,
                known ? Math.Max(0, raw.Bytes - before!.Bytes) / seconds : null, raw.Threads, IsCritical(raw.Name)));
        }
        _previous = current;
        return samples;
    }

    public static string TitleOf(string name, string? path)
    {
        if (Titles.TryGetValue(name, out var title)) return title;
        if (path is null || !File.Exists(path)) return name;
        return FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 } description ? WindowsNames.Translate(description, path) : name;
    }

    private sealed record Raw(int Id, int ParentId, long Created, string Name, long Memory, long Cpu, long Bytes, int Threads);

    /// <summary>Lo que lleva gastado cada proceso. Es una sola pregunta a Windows.</summary>
    public static IReadOnlyList<ProgramLoad> Loads() => [.. Read().Select(r => new ProgramLoad(r.Id, r.Created, r.Name, r.Cpu, r.Bytes, r.Memory)).DistinctBy(l => (l.Id, l.Created))];

    // Una sola llamada da los datos de todos los procesos, también de los que no se pueden abrir sin permisos.
    // Los desplazamientos son los de SYSTEM_PROCESS_INFORMATION en 64 bits.
    private static List<Raw> Read()
    {
        const int processInformation = 5;
        var list = new List<Raw>();
        NativeInfo.Read(processInformation, (data, _) =>
        {
            for (nint entry = data; ;)
            {
                var id = (int)Marshal.ReadInt64(entry, 80);
                if (id != 0)
                {
                    var file = Marshal.ReadIntPtr(entry, 64) is var text and not 0 ? Marshal.PtrToStringUni(text, Marshal.ReadInt16(entry, 56) / 2) : "";
                    var memory = Marshal.ReadInt64(entry, 8) is > 0 and var own ? own : Marshal.ReadInt64(entry, 144);
                    list.Add(new(id, (int)Marshal.ReadInt64(entry, 88), Marshal.ReadInt64(entry, 32),
                        file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file, memory,
                        Marshal.ReadInt64(entry, 40) + Marshal.ReadInt64(entry, 48),
                        Marshal.ReadInt64(entry, 232) + Marshal.ReadInt64(entry, 240), Marshal.ReadInt32(entry, 4)));
                }
                if (Marshal.ReadInt32(entry) is var next and not 0) entry += next;
                else break;
            }
        });
        return list;
    }

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref int size);

    private static Dictionary<(int, long), string?> _paths = [];

    /// <summary>Los procesos que hay ahora, con su ruta si Windows deja verla. Solo pregunta la de los nuevos.</summary>
    public static IReadOnlyList<(int Id, string Path)> Paths()
    {
        var known = _paths;
        var now = Read().DistinctBy(p => (p.Id, p.Created)).ToDictionary(p => (p.Id, p.Created), p => known.TryGetValue((p.Id, p.Created), out var path) ? path : PathOf(p.Id));
        _paths = now;
        return now.Where(p => p.Value is not null).Select(p => (p.Key.Item1, p.Value!)).ToList();
    }

    /// <summary>Ruta del programa, o null si Windows no deja verla.</summary>
    public static string? PathOf(int id)
    {
        const uint queryLimited = 0x1000;
        var handle = OpenProcess(queryLimited, false, id);
        if (handle == 0) return NativeInfo.ImageOf(id);
        try
        {
            var name = new StringBuilder(1024);
            var size = name.Capacity;
            return QueryFullProcessImageNameW(handle, 0, name, ref size) ? name.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int kind, [Out] nint[] info, int size, out int written);

    /// <summary>El que lo ha abierto, o 0 si ya no está o Windows no deja verlo.</summary>
    public static int ParentOf(int id)
    {
        const uint queryLimited = 0x1000;
        const int basic = 0, parent = 5; // el sexto dato de PROCESS_BASIC_INFORMATION
        var handle = OpenProcess(queryLimited, false, id);
        if (handle == 0) return 0;
        try
        {
            var info = new nint[6];
            return NtQueryInformationProcess(handle, basic, info, info.Length * nint.Size, out _) == 0 ? (int)info[parent] : 0;
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>El proceso y los que ha abierto, sin los protegidos.</summary>
    public static IReadOnlyList<ProcessSample> Tree(ProcessSample root, IReadOnlyList<ProcessSample> all)
    {
        var tree = new List<ProcessSample> { root };
        for (var i = 0; i < tree.Count; i++)
            // Un hijo nunca es más antiguo que su padre: si lo es, el número del padre se ha reutilizado.
            tree.AddRange(all.Where(p => p.ParentId == tree[i].Id && p.Created >= tree[i].Created && !p.IsProtected && !tree.Contains(p)));
        return tree;
    }

    /// <summary>Los finaliza y espera a que se vayan. Devuelve los que siguen ahí, y si es porque Windows no ha dado permiso.</summary>
    public static (IReadOnlyList<ProcessSample> Left, bool IsDenied) End(IReadOnlyList<ProcessSample> targets)
    {
        const int accessDenied = 5, longest = 3000, pause = 50;
        var isDenied = false;
        // El número puede haber pasado a otro programa desde que se pintó la lista.
        List<ProcessSample> Alive() => Read().Select(p => (p.Id, p.Created)).ToHashSet() is var now ? targets.Where(t => !IsCritical(t.Name) && now.Contains((t.Id, t.Created))).ToList() : [];
        if (Shell.IsAdmin)
            try { Process.EnterDebugMode(); } catch (System.ComponentModel.Win32Exception) { } // para los de los servicios
        // Primero todos y luego se espera: así ninguno tiene tiempo de volver a abrir a otro.
        foreach (var target in Alive())
            try
            {
                using var process = Process.GetProcessById(target.Id);
                process.Kill();
            }
            catch (System.ComponentModel.Win32Exception e) { isDenied |= e.NativeErrorCode == accessDenied; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // ya se había cerrado
        var left = Alive();
        for (var start = Environment.TickCount64; left.Count > 0 && !isDenied && Environment.TickCount64 - start < longest; left = Alive()) Thread.Sleep(pause);
        return (left, isDenied && left.Count > 0);
    }

    [DllImport("kernel32.dll")]
    private static extern bool K32EmptyWorkingSet(nint process);

    /// <summary>Pide a los programas que suelten la memoria que no están usando. Devuelve los bytes recuperados.</summary>
    public static long TrimMemory()
    {
        const uint setQuotaAndQueryLimited = 0x1100;
        var before = SystemMonitor.Memory().UsedBytes;
        var playing = Games.IsGame(OpenWindows.Foreground) ? OpenWindows.ProcessOf(OpenWindows.Foreground) : 0;
        // Los juegos y sus antitrampas no se tocan.
        var games = Paths().Where(p => Games.IsInLibrary(p.Path)).Select(p => p.Id).Append(playing).ToHashSet();
        foreach (var process in Read().Where(p => !IsCritical(p.Name) && !games.Contains(p.Id) && !Games.IsGuard(p.Name)))
        {
            var handle = OpenProcess(setQuotaAndQueryLimited, false, process.Id);
            if (handle == 0) continue;
            K32EmptyWorkingSet(handle);
            CloseHandle(handle);
        }
        return Math.Max(0, before - SystemMonitor.Memory().UsedBytes);
    }
}
