using System.Collections.ObjectModel;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.Dock;

public sealed partial class LaunchpadApp(LaunchItem item, bool likeMac) : ObservableObject
{
    public LaunchItem Item { get; } = item;
    public string Name => Item.Name;
    public string Initial => Name[..1].ToUpperInvariant();
    public LazyIcon Icon { get; } = LazyIcon.ForLauncher(item.Path, likeMac);
    /// <summary>Se está arrastrando: deja su hueco marcado.</summary>
    [ObservableProperty] public partial bool IsMoving { get; set; }
}

/// <summary>Un archivo, una carpeta o una página de Configuración que sale al buscar.</summary>
public sealed class LaunchpadFind
{
    public LaunchpadFind(WindowsPage page) => (Name, Kind, Run, Drawing) = (page.Name, "Ajuste de Windows", () => Desktop.OpenSettings("ms-settings:" + page.Page), Avalonia.Media.Geometry.Parse(Icons.Gear));

    public LaunchpadFind(FoundFile file)
    {
        (Name, Kind, File) = (file.Name, $"{(file.IsFolder ? "Carpeta" : "Archivo")} en {file.Place}", file.Path);
        Run = () => Services.OpenFile(file.Path);
        Icon = new LazyIcon(() => IconReader.LargeForPath(file.Path, huge: false));
    }

    public string Name { get; }
    public string Kind { get; }
    public Action Run { get; }
    /// <summary>Null si no es un archivo.</summary>
    public string? File { get; }
    public Avalonia.Media.Geometry? Drawing { get; }
    public LazyIcon? Icon { get; }
}

public sealed partial class LaunchpadDot(int page) : ObservableObject
{
    public int Page { get; } = page;
    public string Name => $"Página {Page + 1}";
    [ObservableProperty] public partial bool IsActive { get; set; }
}

public partial class LaunchpadModel : ObservableObject
{
    // Se guarda entre aperturas para que salga al instante.
    private static IReadOnlyList<LaunchpadApp> _all = [];
    private static bool _likeMac;
    // Lo que se usa se calcula en segundo plano: leer los accesos directos tarda.
    private static IReadOnlyList<LaunchItem> _used = [];
    private static HashSet<LaunchItem> _extras = [];
    private readonly LauncherSettings _settings = SharedFile.Load<LauncherSettings>(Services.LauncherFile);
    private List<LaunchpadApp> _found = [];
    private bool _loaded;

    public ObservableCollection<LaunchpadApp> Apps { get; } = [];
    public ObservableCollection<LaunchpadDot> Dots { get; } = [];
    /// <summary>Lo que no son apps, debajo de ellas.</summary>
    public ObservableCollection<LaunchpadFind> Finds { get; } = [];

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    /// <summary>Lo que da la cuenta escrita, para leerlo y para pegarlo. Vacío si no es una cuenta.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSum))] public partial string Sum { get; set; } = "";
    public string PlainSum { get; private set; } = "";
    public bool HasSum => Sum.Length > 0;
    [ObservableProperty] public partial bool FindsMore { get; set; }
    /// <summary>No salen todas; al buscar, sí.</summary>
    private bool IsPartial => _settings.Mode != LauncherSettings.Everything;
    [ObservableProperty] public partial int Page { get; set; }
    [ObservableProperty] public partial int Columns { get; set; }
    [ObservableProperty] public partial int Rows { get; set; }
    /// <summary>Buscando ocupan lo justo, para que quepa debajo lo demás.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconSide), nameof(IconCorner), nameof(FoundHeight))] public partial int ShownRows { get; set; } = 1;
    /// <summary>Alto de las apps encontradas; NaN si ocupan toda la pantalla.</summary>
    public double FoundHeight => IsSearching ? _found.Count == 0 ? 0 : ShownRows * (IconSize + (ShowNames ? 46 : 16)) : double.NaN;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconSide), nameof(IconCorner))] public partial double GridHeight { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconSide), nameof(IconCorner))] public partial int IconSize { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconSide), nameof(IconCorner))] public partial bool ShowNames { get; set; }
    [ObservableProperty] public partial int Darkness { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHidden))] public partial string HiddenText { get; set; } = "";
    public bool HasHidden => HiddenText.Length > 0;
    public Avalonia.CornerRadius IconCorner => new(IconSide * 0.23);
    /// <summary>El tamaño elegido, o el que quepa con dos líneas de nombre.</summary>
    public double IconSide => GridHeight == 0 || IsSearching ? IconSize : Math.Clamp(GridHeight / ShownRows - (ShowNames ? 46 : 16), 28, IconSize);
    public bool IsSearching => Search.Trim().Length > 0;
    public int PageCount => Math.Max(1, (_found.Count + PageSize - 1) / PageSize);
    private int PageSize => Columns * ShownRows;

    public LaunchpadModel()
    {
        if (!_settings.HasMacGrid) Save(s => s.UseMacGrid());
        if (!_settings.IsByName) Save(s => s.UseNames());
        (Columns, Rows, IconSize, ShowNames, Darkness, FindsMore) = (Math.Clamp(_settings.Columns, 4, 12), Math.Clamp(_settings.Rows, 3, 8), Math.Clamp(_settings.IconSize, 40, 112), _settings.ShowNames, _settings.Darkness, _settings.FindsMore);
        _loaded = true;
        Filter();
    }

    /// <summary>Busca las apps instaladas. Devuelve true si ha cambiado algo.</summary>
    public static async Task<bool> PreloadAsync()
    {
        var dock = DockSettings.Load(Services.DockFile);
        var (items, used, extras) = await Task.Run(() =>
        {
            var apps = new LauncherApps();
            var all = apps.All;
            return (all, apps.Select(), all.Where(Core.Apps.IsExtra).Concat(Core.Apps.Tools(all)).ToHashSet());
        });
        var likeMac = dock.MacIcons;
        var isSame = used.SequenceEqual(_used);
        (_used, _extras) = (used, extras);
        if (isSame && likeMac == _likeMac && _all.Select(a => a.Item).SequenceEqual(items)) return false;
        var known = likeMac == _likeMac ? _all.ToDictionary(a => a.Item) : [];
        _likeMac = likeMac;
        _all = items.Select(i => known.GetValueOrDefault(i) ?? new LaunchpadApp(i, likeMac)).ToList();
        return true;
    }

    public async Task LoadAsync()
    {
        if (await PreloadAsync()) Filter();
    }

    partial void OnSearchChanged(string value)
    {
        Page = 0;
        FindMore();
        Filter();
    }

    partial void OnFindsMoreChanged(bool value)
    {
        if (!_loaded) return;
        Save(s => s.FindsMore = value);
        FindMore();
        Filter();
    }

    private CancellationTokenSource? _finding;

    // Los ajustes salen al momento. Los archivos, cuando se deja de escribir: recorrer las carpetas a cada letra sería trabajar para nada.
    private async void FindMore()
    {
        const int pages = 3, files = 5, pause = 200;
        _finding?.Cancel();
        var search = Search.Trim();
        var sum = FindsMore ? Calculator.Solve(search) : null;
        (PlainSum, Sum) = (sum?.Plain ?? "", sum is { } made ? $"= {made.Shown}" : "");
        var kept = Finds.Where(f => f.File is not null && FindsMore && search.Length > 2 && f.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
        Finds.Clear();
        if (!FindsMore || search.Length == 0) return;
        foreach (var page in WindowsPages.Find(search, pages)) Finds.Add(new(page));
        foreach (var file in kept) Finds.Add(file); // siguen valiendo: así no parpadean mientras se vuelve a buscar
        var finding = _finding = new();
        await Task.Delay(pause);
        if (finding.IsCancellationRequested) return;
        var found = sum is null ? await Task.Run(() => FileFinder.Find(search, FileFinder.Folders(), files, finding.Token)) : [];
        if (finding.IsCancellationRequested) return;
        if (!Finds.Where(f => f.File is not null).Select(f => f.File).SequenceEqual(found.Select(f => f.Path)))
        {
            foreach (var old in Finds.Where(f => f.File is not null).ToList()) Finds.Remove(old);
            foreach (var file in found) Finds.Add(new(file));
        }
        _isSure = true;
        ShowEmpty();
    }

    // Hasta haber mirado los archivos no se dice que no hay nada.
    private bool _isSure;
    private void ShowEmpty() => IsEmpty = _found.Count == 0 && _all.Count > 0 && Finds.Count == 0 && !HasSum && (_isSure || !FindsMore);

    /// <summary>Al cerrar deja de buscar.</summary>
    public void Stop() => _finding?.Cancel();

    partial void OnPageChanged(int value) => ShowPage();
    partial void OnColumnsChanged(int value) => SaveGrid();
    partial void OnRowsChanged(int value) => SaveGrid();
    partial void OnIconSizeChanged(int value) => SaveGrid();
    partial void OnShowNamesChanged(bool value) => SaveGrid();
    partial void OnDarknessChanged(int value) => SaveGrid();

    private void SaveGrid()
    {
        if (!_loaded) return;
        Save(s => (s.Columns, s.Rows, s.IconSize, s.ShowNames, s.Darkness) = (Columns, Rows, IconSize, ShowNames, Darkness));
        Filter();
    }

    private void Save(Action<LauncherSettings> change)
    {
        change(_settings);
        try { SharedFile.Change(Services.LauncherFile, change); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Write($"Error al guardar el lanzador: {e.Message}"); }
    }

    private void Filter()
    {
        var apps = _all.ToDictionary(a => a.Item);
        var hidden = _settings.Hidden.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Al buscar se encuentra todo, con las que se usan delante. Las ayudas y demás van detrás.
        var isUsed = IsPartial && !IsSearching;
        var place = _used.Select((item, i) => (item, i)).ToDictionary(p => p.item, p => p.i);
        var items = isUsed ? _used.Where(apps.ContainsKey).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase) : _all.Select(a => a.Item).OrderBy(_extras.Contains).ThenBy(i => IsSearching ? place.GetValueOrDefault(i, int.MaxValue) : 0);
        var sorted = LauncherSettings.Sort(items, isUsed ? _settings.UsedOrder : IsSearching ? [] : _settings.Order).Select(i => apps[i]);
        _found = sorted.Where(a => !hidden.Contains(a.Item.Path) && WindowsNames.Matches(a.Item, Search.Trim())).ToList();
        var count = _all.Count(a => hidden.Contains(a.Item.Path));
        HiddenText = count switch { 0 => "", 1 => "Volver a mostrar la app oculta", _ => $"Volver a mostrar las {count} apps ocultas" };
        ShownRows = IsSearching ? Math.Clamp((_found.Count + Columns - 1) / Columns, 1, Math.Min(2, Rows)) : Rows;
        OnPropertyChanged(nameof(FoundHeight));
        OnPropertyChanged(nameof(IconSide));
        OnPropertyChanged(nameof(IconCorner));
        OnPropertyChanged(nameof(IsSearching));
        _isSure = false;
        ShowEmpty();
        ShowPage();
    }

    private void ShowPage()
    {
        var count = PageCount;
        if (Page >= count) { Page = count - 1; return; } // vuelve a entrar aquí con la página buena
        // Cambia solo lo que es distinto, para no repintar toda la cuadrícula al arrastrar.
        var wanted = _found.Skip(Page * PageSize).Take(PageSize).ToList();
        while (Apps.Count > wanted.Count) Apps.RemoveAt(Apps.Count - 1);
        for (var i = 0; i < wanted.Count; i++)
            if (i == Apps.Count) Apps.Add(wanted[i]);
            else if (Apps[i] != wanted[i]) Apps[i] = wanted[i];
        while (Dots.Count > count) Dots.RemoveAt(Dots.Count - 1);
        while (Dots.Count < count) Dots.Add(new(Dots.Count));
        foreach (var dot in Dots) dot.IsActive = dot.Page == Page;
    }

    [RelayCommand] private void GoTo(LaunchpadDot dot) => Page = dot.Page;
    public void Turn(int by) => Page = Math.Clamp(Page + by, 0, PageCount - 1);

    /// <summary>Pone la app en un hueco de la página que se ve.</summary>
    public void Place(LaunchpadApp app, int cell)
    {
        var from = _found.IndexOf(app);
        var to = Math.Min(Page * PageSize + cell, _found.Count - 1);
        if (from < 0 || from == to) return;
        _found.RemoveAt(from);
        _found.Insert(to, app);
        ShowPage();
    }

    public void SaveOrder()
    {
        var shown = _found.Select(a => a.Item.Path).ToList();
        Save(s => { if (IsPartial) s.UsedOrder = shown; else s.Order = LauncherSettings.Reorder(shown, s.Order); });
    }

    public void MoveFirst(LaunchpadApp app)
    {
        Save(s =>
        {
            if (IsPartial) s.UsedOrder = LauncherSettings.Reorder([app.Item.Path], s.UsedOrder);
            else s.Order = LauncherSettings.Reorder([app.Item.Path], s.Order);
        });
        Page = 0;
        Filter();
    }

    public void Hide(LaunchpadApp app)
    {
        Save(s => s.Hidden.Add(app.Item.Path));
        Filter();
    }

    [RelayCommand]
    private void ShowHidden()
    {
        Save(s => s.Hidden = []);
        Filter();
    }

    [RelayCommand]
    private void ResetOrder()
    {
        Save(s => { if (IsPartial) s.UsedOrder = []; else s.Order = []; });
        Filter();
    }
}
