using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Lo que no se está usando gasta menos. Los juegos no se tocan nunca.</summary>
public sealed class CalmSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Programas que se han dejado siempre normales.</summary>
    public List<string> Except { get; set; } = [];
}

/// <param name="IsUnseen">Ninguna de sus ventanas se ve: están minimizadas o tapadas.</param>
public sealed record CalmApp(string Path, bool IsUnseen);

/// <summary>Decide qué programas se calman. Aquí no se toca nada.</summary>
public static class CalmRules
{
    // Mientras no se ven pueden estar grabando, exportando un vídeo o abriendo un juego.
    private static readonly HashSet<string> Busy = new(
        ["obs64", "obs32", "streamlabs", "Adobe Premiere Pro", "AfterFX", "Resolve", "HandBrake", "blender", "ffmpeg", "CapCut", "vmware", "vmware-vmx", "VirtualBoxVM", "vmconnect", "mstsc", "msrdc", "AnyDesk", "TeamViewer", "parsecd",
         "steam", "steamwebhelper", "EpicGamesLauncher", "EADesktop", "EALauncher", "EABackgroundService", "Battle.net", "RiotClientServices", "Riot Client", "upc", "UbisoftConnect", "GalaxyClient", "XboxPcApp", "Minecraft", "HoYoPlay", "itch", "Heroic", "Amazon Games UI", "Amazon Games", "RobloxPlayerBeta", "CurseForge", "ModrinthApp", "PrismLauncher", "Agent", "Playnite.DesktopApp", "Playnite.FullscreenApp", "Axentra"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Hay programas que no se calman nunca, se usen o no.</summary>
    public static bool MayCalm(string path, string windows)
    {
        var name = path[(path.LastIndexOf('\\') + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        // Lo que abra un programa en calma nace también en calma: los que abren juegos se dejan siempre normales.
        return !Busy.Contains(name) && !name.Contains("launcher", StringComparison.OrdinalIgnoreCase) && !Games.IsInLibrary(path) && !Games.IsGuard(name)
            && (windows.Length == 0 || !path.StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase))
            && StartupAdvice.For(name, "", path).Need is not (StartupNeed.Essential or StartupNeed.Keep);
    }

    /// <summary>Una ventana está tapada si otra que tiene delante la cubre entera.</summary>
    /// <param name="windows">De la de delante a la de detrás; sin sitio las minimizadas.</param>
    public static IReadOnlyList<CalmApp> Group(IReadOnlyList<(string Path, ScreenRect? Area)> windows)
    {
        var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < windows.Count; i++)
        {
            var (path, area) = windows[i];
            var isUnseen = area is not { } own || windows.Take(i).Any(w => w.Area is { } over && over.Left <= own.Left && over.Top <= own.Top && over.Right >= own.Right && over.Bottom >= own.Bottom);
            seen[path] = seen.GetValueOrDefault(path, true) && isUnseen;
        }
        return seen.Select(s => new CalmApp(s.Key, s.Value)).ToList();
    }

    /// <summary>Los que se pueden calmar ahora.</summary>
    public static IEnumerable<string> Pick(IReadOnlyList<CalmApp> apps, string? inFront, IReadOnlySet<string> sounding, CalmSettings settings, string windows) =>
        apps.Where(a => a.IsUnseen && !a.Path.Equals(inFront, StringComparison.OrdinalIgnoreCase) && !sounding.Contains(a.Path)
            && !settings.Except.Contains(a.Path, StringComparer.OrdinalIgnoreCase) && MayCalm(a.Path, windows)).Select(a => a.Path);
}

/// <summary>
/// Pide a Windows que los programas que no se ven gasten menos: es su «modo de eficiencia», y se quita en cuanto se vuelve a ellos.
/// Con un juego delante no hace nada, para no abrir procesos mientras mira un antitrampas.
/// </summary>
public sealed class CalmKeeper(Func<CalmSettings> settings) : IDisposable
{
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(nint process, int kind, in Throttling state, int size);
    [DllImport("kernel32.dll")] private static extern bool GetProcessInformation(nint process, int kind, ref Throttling state, int size);
    [DllImport("kernel32.dll")] private static extern bool SetPriorityClass(nint process, uint priority);
    [DllImport("kernel32.dll")] private static extern uint GetPriorityClass(nint process);
    [StructLayout(LayoutKind.Sequential)] private struct Throttling { public uint Version, Control, State; }

    private const int PowerThrottling = 4;
    private const uint Speed = 1, Normal = 0x20, BelowNormal = 0x4000, Query = 0x1000, Change = 0x200;

    /// <summary>Hay que llevar este rato sin verse: cambiar de ventana un momento no cuenta.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private readonly Lock _turn = new();
    private readonly Dictionary<string, long> _since = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _calm = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private bool _isGone, _hasLooked;

    public IReadOnlyCollection<string> Calm { get { lock (_turn) return [.. _calm.Keys]; } }

    /// <summary>Se llama cada pocos segundos, fuera del hilo de la ventana.</summary>
    /// <param name="windows">Las abiertas, de la de delante a la de detrás.</param>
    public void Check(IReadOnlyList<OpenWindow> windows)
    {
        var front = OpenWindows.Foreground;
        if (Games.IsGame(front)) return;
        lock (_turn)
        {
            if (_isGone) return;
            var now = settings();
            if (!now.Enabled) { WakeAll(); return; }
            var inFront = OpenWindows.ProcessOf(front) is var id and not 0 ? ProcessService.PathOf(id) : null;
            if (!_hasLooked) Adopt(windows);
            var apps = CalmRules.Group(windows.Select(w => (w.Path, OpenWindows.IsMinimized(w.Handle) ? null : OpenWindows.AreaOf(w.Handle))).ToList());
            var unseen = CalmRules.Pick(apps, inFront, new HashSet<string>(), now, _windows).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // Preguntar por el sonido cuesta algo más: solo si hay a quién calmar.
            if (unseen.Count > 0) unseen.ExceptWith(Volume.Apps().Where(a => a.IsSounding).Select(a => a.Path));
            foreach (var path in _calm.Keys.Where(p => !unseen.Contains(p)).ToList()) Wake(path);
            foreach (var path in _since.Keys.Where(p => !unseen.Contains(p)).ToList()) _since.Remove(path);
            var ready = unseen.Where(p => _since.TryGetValue(p, out var since) ? Environment.TickCount64 - since >= Patience.TotalMilliseconds : !_since.TryAdd(p, Environment.TickCount64)).ToList();
            if (ready.Count == 0) return;
            var running = ProcessService.Paths().ToLookup(p => p.Path, p => p.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var path in ready)
            {
                var known = _calm.GetValueOrDefault(path) ?? [];
                known.AddRange(running[path].Except(known).Where(Settle).ToList());
                if (known.Count > 0) _calm[path] = known;
            }
        }
    }

    /// <summary>Se ha vuelto a este programa: recupera toda su fuerza sin esperar.</summary>
    public void Front(nint window)
    {
        lock (_turn) if (_calm.Count > 0 && OpenWindows.ProcessOf(window) is var id and not 0 && _calm.FirstOrDefault(c => c.Value.Contains(id)).Key is { } path) { Wake(path); _since.Remove(path); }
    }

    // Si la vez anterior Axentra se cerró de golpe, lo que dejó en calma sigue siendo cosa suya.
    private void Adopt(IReadOnlyList<OpenWindow> windows)
    {
        _hasLooked = true;
        foreach (var app in windows.Where(w => CalmRules.MayCalm(w.Path, _windows) && IsCalm(w.ProcessId)).GroupBy(w => w.Path, StringComparer.OrdinalIgnoreCase))
            _calm[app.Key] = ProcessService.Paths().Where(p => p.Path.Equals(app.Key, StringComparison.OrdinalIgnoreCase) && IsCalm(p.Id)).Select(p => p.Id).ToList();
    }

    private void Wake(string path)
    {
        if (!_calm.Remove(path, out var ids)) return;
        foreach (var id in ids) if (path.Equals(ProcessService.PathOf(id), StringComparison.OrdinalIgnoreCase)) Restore(id);
    }

    private void WakeAll()
    {
        foreach (var path in _calm.Keys.ToList()) Wake(path);
        _since.Clear();
    }

    // Solo se cambia lo que está normal: lo que un programa haya elegido para sí se respeta.
    public static bool Settle(int id) => With(id, process =>
    {
        var state = new Throttling { Version = 1 };
        if (GetPriorityClass(process) != Normal || !GetProcessInformation(process, PowerThrottling, ref state, 12) || (state.Control & Speed) != 0) return false;
        return SetProcessInformation(process, PowerThrottling, new() { Version = 1, Control = Speed, State = Speed }, 12) && SetPriorityClass(process, BelowNormal);
    });

    public static void Restore(int id) => With(id, process =>
    {
        SetProcessInformation(process, PowerThrottling, new() { Version = 1 }, 12);
        return GetPriorityClass(process) == BelowNormal && SetPriorityClass(process, Normal);
    });

    /// <summary>El dock no tiene nunca el foco, y Windows puede darle menos fuerza que a lo que se está usando: sus movimientos salían a tirones. Quieto no gasta nada.</summary>
    public static void KeepSmooth()
    {
        const uint aboveNormal = 0x8000;
        With(Environment.ProcessId, process => SetProcessInformation(process, PowerThrottling, new() { Version = 1, Control = Speed }, 12) & SetPriorityClass(process, aboveNormal), Query | Change);
    }

    /// <summary>Está en calma ahora mismo.</summary>
    public static bool IsCalm(int id) => With(id, process =>
    {
        var state = new Throttling { Version = 1 };
        return GetPriorityClass(process) == BelowNormal && GetProcessInformation(process, PowerThrottling, ref state, 12) && (state.State & Speed) != 0;
    }, Query);

    private static bool With(int id, Func<nint, bool> act, uint access = Query | Change)
    {
        var process = OpenProcess(access, false, id);
        if (process == 0) return false;
        try { return act(process); }
        finally { CloseHandle(process); }
    }

    public void Dispose()
    {
        lock (_turn) { _isGone = true; WakeAll(); }
    }
}
