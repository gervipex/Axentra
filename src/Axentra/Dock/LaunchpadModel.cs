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

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    /// <summary>Solo las que se usan; buscar encuentra siempre todas.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SortText))] public partial bool OnlyUsed { get; set; }
    public string SortText => OnlyUsed ? "Ordenar por uso" : "Ordenar por nombre";
    [ObservableProperty] public partial int Page { get; set; }
    [ObservableProperty] public partial int Columns { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconSide), nameof(IconCorner))] public partial int Rows { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconSide), nameof(IconCorner))] public partial double GridHeight { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconSide), nameof(IconCorner))] public partial int IconSize { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IconSide), nameof(IconCorner))] public partial bool ShowNames { get; set; }
    [ObservableProperty] public partial int Darkness { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHidden))] public partial string HiddenText { get; set; } = "";
    public bool HasHidden => HiddenText.Length > 0;
    public Avalonia.CornerRadius IconCorner => new(IconSide * 0.23);
    /// <summary>El tamaño elegido, o el que quepa con dos líneas de nombre.</summary>
    public double IconSide => GridHeight == 0 ? IconSize : Math.Clamp(GridHeight / Rows - (ShowNames ? 46 : 16), 28, IconSize);
    public bool IsSearching => Search.Trim().Length > 0;
    public int PageCount => Math.Max(1, (_found.Count + PageSize - 1) / PageSize);
    private int PageSize => Columns * Rows;

    public LaunchpadModel()
    {
        if (!_settings.HasMacGrid) Save(s => s.UseMacGrid());
        (Columns, Rows, IconSize, ShowNames, Darkness) = (Math.Clamp(_settings.Columns, 4, 12), Math.Clamp(_settings.Rows, 3, 8), Math.Clamp(_settings.IconSize, 40, 112), _settings.ShowNames, _settings.Darkness);
        OnlyUsed = _settings.OnlyUsed;
        _loaded = true;
        Filter();
    }

    /// <summary>Busca las apps instaladas. Devuelve true si ha cambiado algo.</summary>
    public static async Task<bool> PreloadAsync()
    {
        var dock = DockSettings.Load(Services.DockFile);
        var chosen = Services.Settings.Pinned.Concat(dock.Pinned ?? []).Select(AppUse.KeyOf).ToHashSet();
        var (items, used, extras) = await Task.Run(() =>
        {
            var all = Core.Launcher.AllApps();
            var ranking = new AppRanking(Services.Registry, SharedFile.Load<AppUse>(Services.UseFile), DateTime.UtcNow);
            var most = LauncherSettings.Used(all, ranking.Of, Core.Apps.IsExtra, i => chosen.Contains(AppUse.KeyOf(i.Path)), 40);
            return (all, most, all.Where(Core.Apps.IsExtra).ToHashSet());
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

    partial void OnSearchChanged(string value) { Page = 0; Filter(); }
    partial void OnOnlyUsedChanged(bool value)
    {
        if (!_loaded) return;
        Save(s => s.OnlyUsed = value);
        Page = 0;
        Filter();
    }

    [RelayCommand] private void ShowUsed() => OnlyUsed = true;
    [RelayCommand] private void ShowAll() => OnlyUsed = false;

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
        ShowPage();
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
        var isUsed = OnlyUsed && !IsSearching;
        var place = _used.Select((item, i) => (item, i)).ToDictionary(p => p.item, p => p.i);
        var items = isUsed ? _used.Where(apps.ContainsKey) : _all.Select(a => a.Item).OrderBy(_extras.Contains).ThenBy(i => IsSearching ? place.GetValueOrDefault(i, int.MaxValue) : 0);
        var sorted = LauncherSettings.Sort(items, isUsed ? _settings.UsedOrder : IsSearching ? [] : _settings.Order).Select(i => apps[i]);
        _found = sorted.Where(a => !hidden.Contains(a.Item.Path) && a.Name.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        var count = _all.Count(a => hidden.Contains(a.Item.Path));
        HiddenText = count switch { 0 => "", 1 => "Volver a mostrar la app oculta", _ => $"Volver a mostrar las {count} apps ocultas" };
        IsEmpty = _found.Count == 0 && _all.Count > 0;
        ShowPage();
    }

    private void ShowPage()
    {
        var count = PageCount;
        if (Page >= count) { Page = count - 1; return; } // vuelve a entrar aquí con la página buena
        // Cambia solo lo que es distinto, para no repintar toda la cuadrícula al arrastrar.
        var wanted = _found.Skip(Page * PageSize).Take(PageSize).ToList();
        if (!Apps.SequenceEqual(wanted))
        {
            Apps.Clear();
            foreach (var app in wanted) Apps.Add(app);
        }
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
        Save(s => { if (OnlyUsed) s.UsedOrder = shown; else s.Order = LauncherSettings.Reorder(shown, s.Order); });
    }

    public void MoveFirst(LaunchpadApp app)
    {
        Save(s =>
        {
            if (OnlyUsed) s.UsedOrder = LauncherSettings.Reorder([app.Item.Path], s.UsedOrder);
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
        Save(s => { if (OnlyUsed) s.UsedOrder = []; else s.Order = []; });
        Filter();
    }
}
