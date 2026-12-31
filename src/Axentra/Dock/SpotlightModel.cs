using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Una línea de resultados.</summary>
public sealed record SpotlightHit(string Section, string Name, string Detail, string Verb, Action Run)
{
    /// <summary>Para reconocerla si la lista cambia mientras se elige.</summary>
    public required string Key { get; init; }
    public LazyIcon? Icon { get; init; }
    public string? Drawing { get; init; }
    /// <summary>Archivo o carpeta del disco, si lo es: se puede enseñar en su sitio y copiar su ruta.</summary>
    public string? Path { get; init; }
    public LaunchItem? App { get; init; }
    public int Score { get; init; }
}

/// <summary>Lo que se busca y en qué orden sale. Las apps son las mismas del lanzador: no se buscan dos veces.</summary>
public sealed class SpotlightModel
{
    public const string Best = "Mejor resultado", Apps = "Aplicaciones", OpenNow = "Ventanas abiertas", Documents = "Documentos", Folders = "Carpetas", Pages = "Configuración", Others = "Otros resultados", Math = "Calculadora", Dates = "Fecha y hora", Recent = "Abierto hace poco", Suggested = "Sugerencias", Places = "Escritorios";
    private readonly SpotlightSettings _settings = SharedFile.Load<SpotlightSettings>(Services.SpotlightFile);
    private IReadOnlyList<(OpenWindow Window, string App)> _windows = [];
    private IReadOnlyList<(Guid Id, string Name)> _desktops = [];
    private readonly Dictionary<string, LazyIcon> _icons = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _finding;
    private IReadOnlyList<FoundFile> _files = [];
    private string _search = "";
    private string? _best;
    private static bool _hasTold;

    /// <summary>Por secciones, ya en orden.</summary>
    public IReadOnlyList<SpotlightHit> Hits { get; private set; } = [];
    public bool IsLooking { get; private set; }
    public event Action? Changed;
    /// <summary>Hay que copiar esto y cerrar.</summary>
    public event Action<string>? Copies;

    public async Task LoadAsync()
    {
        WindowsIndex.Retry();
        Show();
        var windows = _settings.FindsWindows ? Task.Run(() => (IReadOnlyList<(OpenWindow, string)>)OpenWindows.List(everywhere: true).Where(w => w.ProcessId != Environment.ProcessId).Select(w => (w, TrayApps.NameOf(w.Path))).ToList()) : Task.FromResult(_windows);
        var apps = LaunchpadModel.PreloadAsync();
        _windows = await windows;
        if (_settings.FindsWindows) _desktops = await Task.Run(ReadDesktops);
        Show();
        if (await apps) Show();
    }

    // Con uno solo no hay a dónde ir.
    private static IReadOnlyList<(Guid, string)> ReadDesktops()
    {
        var (all, names) = (VirtualDesktops.All(), SharedFile.Load<MissionSettings>(Services.MissionFile));
        return all.Count < 2 ? [] : [.. all.Select((d, i) => (d.Id, names.NameOf(all, i)))];
    }

    public void Stop() => _finding?.Cancel();

    /// <summary>Lo rápido sale con cada letra. Los archivos, al dejar de escribir un momento, y lo que ya no se busca se abandona.</summary>
    public async void Search(string text)
    {
        const int pause = 140, most = 40, few = 6;
        _finding?.Cancel();
        _search = text.Trim();
        _files = _search.Length > 2 ? _files.Where(f => f.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase)).ToList() : []; // siguen valiendo: así no parpadean
        _best = null;
        var isCalculation = Calculator.Solve(_search) is not null;
        IsLooking = _settings.FindsFiles && _search.Length > 2 && !isCalculation;
        Show();
        if (!IsLooking) return;
        var finding = _finding = new();
        await Task.Delay(pause);
        if (finding.IsCancellationRequested) return;
        var (search, places) = (_search, _settings.Places ?? FileFinder.Folders());
        var quick = await Task.Run(() => WindowsIndex.Find(search, places, most, finding.Token));
        if (finding.IsCancellationRequested) return;
        if (!_hasTold)
        {
            _hasTold = true;
            Services.Log.Write(quick is null ? $"El buscador mira las carpetas: el índice de Windows no responde ({WindowsIndex.Trouble})" : "El buscador usa el índice de Windows");
        }
        if (quick is { Count: > 0 }) { _files = quick; Show(); }
        // El índice puede no cubrir todas las carpetas: si trae poco, se miran.
        if (quick is null || quick.Count < few)
        {
            var slow = await Task.Run(() => FileFinder.Find(search, places, most, finding.Token));
            if (finding.IsCancellationRequested) return;
            _files = [.. (quick ?? []).Concat(slow).DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase)];
        }
        IsLooking = false;
        Show();
    }

    private LazyIcon IconOf(string path) => _icons.TryGetValue(path, out var icon) ? icon : _icons[path] = new LazyIcon(() => IconReader.LargeForPath(path, huge: false));

    private void Show()
    {
        Hits = _search.Length == 0 ? Ideas() : Found();
        Changed?.Invoke();
    }

    private void Note(string name, string path) => Task.Run(() =>
    {
        try { SharedFile.Change<SpotlightSettings>(Services.SpotlightFile, s => s.Note(name, path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Write($"No se ha podido guardar lo abierto desde el buscador: {e.Message}"); }
    });

    private SpotlightHit App(LaunchpadApp app, string section, int score) => new(section, app.Name, LaunchpadModel.KindFor(app.Item) is { Length: > 0 } kind ? $"Aplicación · {kind}" : "Aplicación", "Abrir", () =>
    {
        Note(app.Name, app.Item.Path);
        Task.Run(() =>
        {
            try { Services.Open(app.Item); }
            catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { Services.Log.Write($"Error al abrir {app.Name}: {e.Message}"); }
        });
    })
    { Key = "app " + app.Item.Path, Icon = app.Icon, App = app.Item, Score = score };

    private SpotlightHit File(FoundFile file, string section)
    {
        var opener = file.IsFolder ? "" : FileKinds.OpenerOf(file.Path);
        var parts = new[] { file.IsFolder ? "Carpeta" : FileKinds.NameOf(file.Path), file.Place, file.Changed == default ? "" : FileKinds.When(file.Changed.ToLocalTime(), DateTime.Now), opener.Length > 0 ? "se abre con " + opener : "" };
        return new(section, file.Name, string.Join(" · ", parts.Where(p => p.Length > 0)), "Abrir", () => { Note(file.Name, file.Path); Services.OpenFile(file.Path); }) { Key = "archivo " + file.Path, Icon = IconOf(file.Path), Path = file.Path };
    }

    // Sin escribir nada: lo último que se abrió desde aquí y lo que más se usa.
    private List<SpotlightHit> Ideas()
    {
        const int most = 4;
        var past = _settings.KeepsHistory ? _settings.History.Take(most).Select(h => LaunchpadModel.Find(h.Path) is { } app ? App(app, Recent, 0)
            : new SpotlightHit(Recent, h.Name, "Abierto desde aquí", "Abrir", () => { Note(h.Name, h.Path); Services.OpenFile(h.Path); }) { Key = "archivo " + h.Path, Icon = IconOf(h.Path), Path = h.Path }).ToList() : [];
        var known = past.Select(p => p.Key).ToHashSet();
        return [.. past, .. LaunchpadModel.MostUsed(2 * most).Select(a => App(a, Suggested, 0)).Where(a => !known.Contains(a.Key)).Take(most)];
    }

    private List<SpotlightHit> Found()
    {
        const int apps = 4, windows = 3, files = 5, folders = 3, pages = 3;
        var plain = AppSearch.Plain(_search);
        List<SpotlightHit> first = [], rest = [];
        if (Calculator.Solve(_search) is { } sum)
            first.Add(new(Math, $"{_search.TrimEnd('=', ' ')} = {sum.Shown}", "Resultado", "Copiar", () => Copies?.Invoke(sum.Plain)) { Key = "cuenta", Drawing = Icons.Chip });
        if (DateAnswers.Solve(_search, DateTime.Now) is { } day)
            first.Add(new(Dates, day, "En este PC", "Copiar", () => Copies?.Invoke(day)) { Key = "fecha", Drawing = Icons.Clock });
        rest.AddRange(LaunchpadModel.Find(plain, apps + 1).Select(a => App(a.App, Apps, a.Score)));
        rest.AddRange(_windows.Select(w => (w.Window, w.App, Score: System.Math.Max(AppSearch.Score(new(w.Window.Title, ""), plain), AppSearch.Score(new(w.App, ""), plain) - 1))).Where(w => w.Score > 0).OrderByDescending(w => w.Score).Take(windows)
            .Select(w => new SpotlightHit(OpenNow, w.Window.Title, w.App, "Traer al frente", () => OpenWindows.Activate(w.Window.Handle)) { Key = "ventana " + w.Window.Handle, Icon = IconOf(w.Window.Path), Score = w.Score - 5 }));
        rest.AddRange(_desktops.Select(d => (d.Id, d.Name, Score: AppSearch.Score(new(d.Name, ""), plain))).Where(d => d.Score > 0).Take(windows)
            .Select(d => new SpotlightHit(Places, d.Name, "Escritorio de Windows", "Ir", () => Task.Run(() => VirtualDesktops.GoTo(d.Id))) { Key = "escritorio " + d.Id, Drawing = Icons.Windows, Score = d.Score - 5 }));
        if (_settings.FindsFiles)
        {
            rest.AddRange(_files.Where(f => !f.IsFolder).Take(files).Select(f => File(f, Documents)));
            rest.AddRange(_files.Where(f => f.IsFolder).Take(folders).Select(f => File(f, Folders)));
        }
        if (_settings.FindsPages)
            rest.AddRange(WindowsPages.Find(_search, pages).Select(p => new SpotlightHit(Pages, p.Name, "Ajuste de Windows", "Abrir", () => Desktop.OpenSettings("ms-settings:" + p.Page)) { Key = "ajuste " + p.Page, Drawing = Icons.Gear, Score = System.Math.Max(35, AppSearch.Score(new(p.Name, ""), plain)) }));
        if (_settings.FindsWeb)
            rest.Add(new(Others, $"Buscar «{_search}» en internet", "Con tu navegador de siempre", "Buscar", () => OpenWeb(_settings.WebFor(_search))) { Key = "internet", Drawing = Icons.Globe });
        // El mejor no cambia cuando llegan los archivos: se podría estar pulsando Intro.
        if (first.Count == 0 && rest.Find(h => h.Key == _best) is var best && (best ??= rest.Where(h => h.Score > 0).MaxBy(h => h.Score) ?? (IsLooking ? null : rest.FirstOrDefault())) is not null)
        {
            _best = best.Key;
            rest.Remove(best);
            first.Add(best with { Section = Best });
        }
        else if (first.Count > 0) rest.RemoveAll(h => h.Section == Others);
        return [.. first, .. rest.Where((h, _) => h.Section != Apps || rest.Where(o => o.Section == Apps).Take(apps).Contains(h))];
    }

    private static void OpenWeb(string address) => Task.Run(() =>
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Services.Log.Write($"No se ha podido abrir el navegador: {e.Message}"); }
    });
}
