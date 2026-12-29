using System.Collections.ObjectModel;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.Dock;

public sealed partial class LaunchpadApp : ObservableObject
{
    public LaunchpadApp(LaunchItem item, bool likeMac)
    {
        (Item, Icon) = (item, LazyIcon.ForLauncher(item.Path, likeMac));
        HasLetter = Icon.IsMissing;
        Icon.PropertyChanged += (_, _) => HasLetter = Icon.IsMissing;
    }

    /// <summary>Una carpeta con sus apps.</summary>
    public LaunchpadApp(LauncherFolder folder, IReadOnlyList<LaunchpadApp> inside) =>
        (Item, Icon, Inside, Minis) = (new(folder.Name, folder.Key), new(), inside, inside.Take(9).Select(a => a.Icon).ToList());

    public LaunchItem Item { get; }
    public string Name => Item.Name;
    public string Initial => Name[..1].ToUpperInvariant();
    public LazyIcon Icon { get; }
    public IReadOnlyList<LaunchpadApp> Inside { get; } = [];
    public IReadOnlyList<LazyIcon>? Minis { get; }
    public bool IsFolder => Minis is not null;
    /// <summary>Mientras no hay icono se ve su letra.</summary>
    [ObservableProperty] public partial bool HasLetter { get; set; }
    /// <summary>Marcada con las flechas del teclado.</summary>
    [ObservableProperty] public partial bool IsMarked { get; set; }
    /// <summary>Al soltar, lo que se arrastra se junta con ella.</summary>
    [ObservableProperty] public partial bool IsTarget { get; set; }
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

/// <summary>Una categoría de las de arriba. Sin nombre propio, todas.</summary>
public sealed partial class LaunchpadKind(string kind) : ObservableObject
{
    public string Kind { get; } = kind;
    public string Name => Kind.Length == 0 ? "Todas" : Kind;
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
    // De qué va cada una y qué programa abre: también sale de los accesos directos.
    private static Dictionary<LaunchItem, (string Kind, string File)> _facts = [];
    private readonly LauncherSettings _settings = SharedFile.Load<LauncherSettings>(Services.LauncherFile);
    private List<LaunchpadApp> _found = [];
    private bool _loaded;

    public ObservableCollection<LaunchpadApp> Apps { get; } = [];
    public ObservableCollection<LaunchpadDot> Dots { get; } = [];
    public ObservableCollection<LaunchpadKind> Kinds { get; } = [];
    /// <summary>Categoría que se ve; vacía, todas.</summary>
    [ObservableProperty] public partial string Kind { get; set; } = "";
    [ObservableProperty] public partial bool ShowsKinds { get; set; }
    [ObservableProperty] public partial bool HasKinds { get; set; }
    [ObservableProperty] public partial int Spacing { get; set; }
    [ObservableProperty] public partial int Speed { get; set; }
    [ObservableProperty] public partial int Blur { get; set; }
    [ObservableProperty] public partial bool KeepsDock { get; set; }
    [ObservableProperty] public partial string SortBy { get; set; } = "";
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

    // ---- Para Spotlight, que busca en las mismas apps

    /// <param name="search">Ya pasada por <see cref="AppSearch.Plain"/>.</param>
    public static IReadOnlyList<(LaunchpadApp App, int Score)> Find(string search, int most)
    {
        var place = _used.Select((item, i) => (item, i)).ToDictionary(p => p.item, p => p.i);
        return _all.Select(a => (App: a, Score: AppSearch.Score(a.Item, search, _facts.GetValueOrDefault(a.Item).File ?? "", _facts.GetValueOrDefault(a.Item).Kind ?? "") - (_extras.Contains(a.Item) ? 30 : 0)))
            .Where(a => a.Score > 0).OrderByDescending(a => a.Score / 20).ThenBy(a => place.GetValueOrDefault(a.App.Item, int.MaxValue)).ThenByDescending(a => a.Score).Take(most).ToList();
    }

    public static LaunchpadApp? Find(string path) => _all.FirstOrDefault(a => a.Item.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
    public static IEnumerable<LaunchpadApp> MostUsed(int most) => _used.Take(most).Select(i => _all.FirstOrDefault(a => a.Item == i)).OfType<LaunchpadApp>();
    public static string KindFor(LaunchItem item) => _facts.GetValueOrDefault(item).Kind ?? "";

    public LaunchpadModel()
    {
        if (!_settings.HasMacGrid) Save(s => s.UseMacGrid());
        if (!_settings.IsByName) Save(s => s.UseNames());
        (ShowsKinds, Spacing, Speed, Blur, KeepsDock, SortBy) = (_settings.ShowsKinds, Math.Clamp(_settings.Spacing, 0, 100), Math.Clamp(_settings.Speed, 50, 200), Math.Clamp(_settings.Blur, 0, 2), _settings.KeepsDock, _settings.SortBy);
        (Columns, Rows, IconSize, ShowNames, Darkness, FindsMore) = (Math.Clamp(_settings.Columns, 4, 12), Math.Clamp(_settings.Rows, 3, 8), Math.Clamp(_settings.IconSize, 40, 112), _settings.ShowNames, _settings.Darkness, _settings.FindsMore);
        _loaded = true;
        Filter();
    }

    /// <summary>Busca las apps instaladas. Devuelve true si ha cambiado algo.</summary>
    public static async Task<bool> PreloadAsync()
    {
        var dock = DockSettings.Load(Services.DockFile);
        var (items, used, extras, facts) = await Task.Run(() =>
        {
            var apps = new LauncherApps();
            var all = apps.All;
            return (all, apps.Select(), all.Where(Core.Apps.IsExtra).Concat(Core.Apps.Tools(all)).ToHashSet(),
                all.ToDictionary(i => i, i => (AppCategories.Of(i), i.Path.StartsWith(StoreApps.Prefix, StringComparison.OrdinalIgnoreCase) ? "" : Path.GetFileNameWithoutExtension(Core.Apps.TargetOf(i.Path)))));
        });
        var likeMac = dock.MacIcons;
        var isSame = used.SequenceEqual(_used);
        (_used, _extras, _facts) = (used, extras, facts);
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
        (Marked, Opened) = (null, null);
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
    partial void OnKindChanged(string value)
    {
        (Marked, Opened, Page) = (null, null, 0);
        Filter();
    }

    partial void OnShowsKindsChanged(bool value) { if (!value) Kind = ""; SaveGrid(); }
    partial void OnSpacingChanged(int value) => SaveGrid();
    partial void OnSpeedChanged(int value) => SaveGrid();
    partial void OnBlurChanged(int value) => SaveGrid();
    partial void OnKeepsDockChanged(bool value) => SaveGrid();

    [RelayCommand] private void ShowKind(LaunchpadKind kind) => Kind = kind.Kind;
    [RelayCommand] private void UseBlur(string blur) => Blur = int.Parse(blur, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Por nombre olvida el orden hecho a mano; por uso y por categoría lo guardan para la vuelta.</summary>
    [RelayCommand]
    private void Arrange(string by)
    {
        Save(s => s.SortBy = by);
        SortBy = by;
        Page = 0;
        Filter();
    }
    partial void OnColumnsChanged(int value) => SaveGrid();
    partial void OnRowsChanged(int value) => SaveGrid();
    partial void OnIconSizeChanged(int value) => SaveGrid();
    partial void OnShowNamesChanged(bool value) => SaveGrid();
    partial void OnDarknessChanged(int value) => SaveGrid();

    private void SaveGrid()
    {
        if (!_loaded) return;
        Save(s =>
        {
            (s.Columns, s.Rows, s.IconSize, s.ShowNames, s.Darkness) = (Columns, Rows, IconSize, ShowNames, Darkness);
            (s.ShowsKinds, s.Spacing, s.Speed, s.Blur, s.KeepsDock) = (ShowsKinds, Spacing, Speed, Blur, KeepsDock);
        });
        Filter();
    }

    private void Save(Action<LauncherSettings> change)
    {
        change(_settings);
        try { SharedFile.Change(Services.LauncherFile, change); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Write($"Error al guardar el lanzador: {e.Message}"); }
    }

    /// <summary>La categoría puesta a mano, o la que se reconoce.</summary>
    public string KindOf(LaunchItem item) => _settings.Kinds.TryGetValue(item.Path, out var kind) ? kind : _facts.GetValueOrDefault(item).Kind ?? "";

    /// <summary>Se ven todas a la vez, con sus carpetas: solo así se pueden ordenar.</summary>
    public bool IsWhole => !IsSearching && Kind.Length == 0;

    private void Filter()
    {
        var hidden = _settings.Hidden.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = _all.Where(a => !hidden.Contains(a.Item.Path)).ToList();
        ShowKinds(seen);
        _found = IsWhole ? Whole(seen) : Matching(seen);
        var count = _all.Count - seen.Count;
        HiddenText = count switch { 0 => "", 1 => "Volver a mostrar la app oculta", _ => $"Volver a mostrar las {count} apps ocultas" };
        ShownRows = IsSearching ? Math.Clamp((_found.Count + Columns - 1) / Columns, 1, Math.Min(2, Rows)) : Rows;
        OnPropertyChanged(nameof(FoundHeight));
        OnPropertyChanged(nameof(IconSide));
        OnPropertyChanged(nameof(IconCorner));
        OnPropertyChanged(nameof(IsSearching));
        _isSure = false;
        ShowEmpty();
        ShowPage();
        if (Opened is { } open) Open(_found.FirstOrDefault(a => a.Item.Path == open.Item.Path) ?? (IsWhole ? null : open));
    }

    private void ShowKinds(IReadOnlyList<LaunchpadApp> seen)
    {
        var there = seen.Where(a => !_extras.Contains(a.Item)).Select(a => KindOf(a.Item)).ToHashSet();
        List<string> wanted = ["", .. AppCategories.All.Where(there.Contains)];
        HasKinds = ShowsKinds && wanted.Count > 2;
        if (!Kinds.Select(k => k.Kind).SequenceEqual(wanted))
        {
            Kinds.Clear();
            foreach (var kind in wanted) Kinds.Add(new(kind));
        }
        foreach (var kind in Kinds) kind.IsActive = kind.Kind == Kind;
    }

    // Al buscar o al mirar una categoría se encuentra todo, también lo que está en carpetas. Las que se usan van delante, y las ayudas y demás, detrás.
    private List<LaunchpadApp> Matching(IReadOnlyList<LaunchpadApp> seen)
    {
        var place = _used.Select((item, i) => (item, i)).ToDictionary(p => p.item, p => p.i);
        var search = AppSearch.Plain(Search.Trim());
        return seen.Where(a => Kind.Length == 0 || KindOf(a.Item) == Kind && (IsSearching || !_extras.Contains(a.Item)))
            .Select(a => (App: a, Score: AppSearch.Score(a.Item, search, _facts.GetValueOrDefault(a.Item).File ?? "", KindOf(a.Item)))).Where(a => a.Score > 0)
            .OrderBy(a => _extras.Contains(a.App.Item)).ThenByDescending(a => a.Score / 50) // las que se llaman así, antes que las que solo se parecen
            .ThenBy(a => IsSearching ? place.GetValueOrDefault(a.App.Item, int.MaxValue) : 0).ThenByDescending(a => a.Score).Select(a => a.App).ToList();
    }

    private Dictionary<string, LaunchpadApp> _folders = new(StringComparer.OrdinalIgnoreCase);

    // La cuadrícula entera, con las carpetas y sin lo que hay en ellas.
    private List<LaunchpadApp> Whole(IReadOnlyList<LaunchpadApp> seen)
    {
        var byPath = new Dictionary<string, LaunchpadApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in seen) byPath.TryAdd(app.Item.Path, app);
        // Una carpeta que no ha cambiado sigue siendo la misma: así no se repinta.
        var folders = _settings.Folders.Select(f => (Folder: f, Inside: f.Items.Select(p => byPath.GetValueOrDefault(p)).OfType<LaunchpadApp>().ToList())).Where(f => f.Inside.Count > 0)
            .Select(f => _folders.GetValueOrDefault(f.Folder.Key) is { } old && old.Name == f.Folder.Name && old.Inside.SequenceEqual(f.Inside) ? old : new LaunchpadApp(f.Folder, f.Inside)).ToList();
        _folders = folders.ToDictionary(f => f.Item.Path, StringComparer.OrdinalIgnoreCase);
        var kept = folders.SelectMany(f => f.Inside).ToHashSet();
        var used = _used.Select((item, i) => (item, i)).ToDictionary(p => p.item, p => p.i);
        var loose = IsPartial ? seen.Where(a => used.ContainsKey(a.Item)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase) : seen.OrderBy(a => _extras.Contains(a.Item));
        var all = folders.Concat(loose.Where(a => !kept.Contains(a))).ToList();
        int UseOf(LaunchpadApp app) => app.IsFolder ? app.Inside.Min(i => used.GetValueOrDefault(i.Item, int.MaxValue)) : used.GetValueOrDefault(app.Item, int.MaxValue);
        int KindAt(LaunchpadApp app) => (app.IsFolder ? KindOf(app.Inside[0].Item) : KindOf(app.Item)) is { Length: > 0 } kind ? AppCategories.All.ToList().IndexOf(kind) : int.MaxValue;
        if (SortBy == LauncherSettings.ByUse) return all.OrderBy(UseOf).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (SortBy == LauncherSettings.ByKind) return all.OrderBy(KindAt).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        // Las carpetas entran por su nombre entre las demás, y después manda el orden hecho a mano.
        var byName = all.OrderBy(a => !a.IsFolder && _extras.Contains(a.Item) && !IsPartial).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToDictionary(a => a.Item);
        return LauncherSettings.Sort(byName.Keys, IsPartial ? _settings.UsedOrder : _settings.Order).Select(i => byName[i]).ToList();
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
        if (!IsWhole) return;
        var shown = _found.Select(a => a.Item.Path).ToList();
        SortBy = LauncherSettings.ByHand; // al mover algo a mano, lo demás se queda donde se ve
        Save(s =>
        {
            s.SortBy = LauncherSettings.ByHand;
            if (IsPartial) s.UsedOrder = shown; else s.Order = LauncherSettings.Reorder(shown, s.Order);
        });
    }

    public void MoveFirst(LaunchpadApp app)
    {
        (Kind, Search) = ("", "");
        SaveOrder();
        Save(s =>
        {
            LauncherFolders.TakeOut(s, FolderOf(app) ?? "", app.Item.Path);
            var order = IsPartial ? s.UsedOrder : s.Order;
            order.RemoveAll(p => p.Equals(app.Item.Path, StringComparison.OrdinalIgnoreCase));
            order.Insert(0, app.Item.Path);
        });
        Page = 0;
        Filter();
    }

    /// <summary>Una añadida a mano se olvida; las demás se ocultan. Ninguna se desinstala.</summary>
    public void Hide(LaunchpadApp app)
    {
        var path = app.Item.Path;
        var wasAdded = _settings.Added.Contains(path, StringComparer.OrdinalIgnoreCase);
        Save(s => { if (s.Added.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase)) == 0) s.Hidden.Add(path); });
        if (wasAdded) _all = _all.Where(a => a != app).ToList();
        Filter();
    }

    /// <summary>Programas sin instalar. Salen al final, y se pueden mover o meter en una carpeta.</summary>
    public async Task AddAsync(IReadOnlyList<string> paths)
    {
        SaveOrder();
        Save(s =>
        {
            foreach (var path in paths)
            {
                if (!s.Added.Contains(path, StringComparer.OrdinalIgnoreCase)) s.Added.Add(path);
                s.Hidden.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
            }
        });
        await LoadAsync();
        if (_found.FindIndex(a => paths.Contains(a.Item.Path, StringComparer.OrdinalIgnoreCase)) is >= 0 and var at) Page = at / PageSize;
    }

    public void SetKind(LaunchpadApp app, string kind)
    {
        Save(s => s.Kinds[app.Item.Path] = kind);
        Filter();
    }

    // ---- Carpetas

    /// <summary>La que está abierta, por encima de la cuadrícula.</summary>
    [ObservableProperty] public partial LaunchpadApp? Opened { get; set; }
    public ObservableCollection<LaunchpadApp> Inside { get; } = [];
    [ObservableProperty] public partial string FolderName { get; set; } = "";
    /// <summary>Columnas de la carpeta abierta: las que hagan falta para que quede cuadrada.</summary>
    [ObservableProperty] public partial int InsideColumns { get; set; } = 3;

    public string? FolderOf(LaunchpadApp app) => _settings.Folders.FirstOrDefault(f => f.Items.Contains(app.Item.Path, StringComparer.OrdinalIgnoreCase))?.Key;

    public void Open(LaunchpadApp? folder)
    {
        if (folder?.IsFolder != true) { Opened = null; return; }
        FolderName = folder.Name;
        InsideColumns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(folder.Inside.Count)), 3, 5);
        if (!Inside.SequenceEqual(folder.Inside)) { Inside.Clear(); foreach (var app in folder.Inside) Inside.Add(app); }
        Opened = folder;
    }

    public void SaveFolderName()
    {
        if (Opened is not { } folder || FolderName.Trim() is not { Length: > 0 } name || name == folder.Name) return;
        Save(s => LauncherFolders.Rename(s, folder.Item.Path, name));
        Filter();
    }

    /// <summary>Junta las dos: hace una carpeta, o mete la app en la que ya hay.</summary>
    public void Join(LaunchpadApp dropped, LaunchpadApp onto)
    {
        if (dropped == onto || dropped.IsFolder) return;
        SaveOrder();
        var kind = KindOf(onto.Item);
        Save(s =>
        {
            if (onto.IsFolder) LauncherFolders.Add(s, onto.Item.Path, dropped.Item.Path);
            else LauncherFolders.Create(s, onto.Item.Path, dropped.Item.Path, kind.Length > 0 ? kind : "Carpeta");
        });
        Filter();
    }

    /// <summary>La app sale de su carpeta y queda al lado.</summary>
    public void TakeOut(LaunchpadApp app)
    {
        if (FolderOf(app) is not { } key) return;
        Opened = null;
        SaveOrder();
        Save(s => LauncherFolders.TakeOut(s, key, app.Item.Path));
        Filter();
    }

    public void Dissolve(LaunchpadApp folder)
    {
        Opened = null;
        SaveOrder();
        Save(s => LauncherFolders.Dissolve(s, folder.Item.Path));
        Filter();
    }

    /// <summary>Cambia de sitio una app dentro de la carpeta abierta.</summary>
    public void PlaceInside(LaunchpadApp app, int cell)
    {
        var (from, to) = (Inside.IndexOf(app), Math.Clamp(cell, 0, Inside.Count - 1));
        if (from >= 0 && from != to) Inside.Move(from, to);
    }

    public void SaveInside()
    {
        if (Opened is not { } folder) return;
        var order = Inside.Select(a => a.Item.Path).ToList();
        Save(s => { if (LauncherFolders.Find(s, folder.Item.Path) is { } saved) saved.Items = LauncherSettings.Reorder(order, saved.Items); });
        Filter();
    }

    // ---- Con el teclado

    private LaunchpadApp? _marked;
    public LaunchpadApp? Marked
    {
        get => _marked;
        set
        {
            if (_marked is not null) _marked.IsMarked = false;
            _marked = value;
            if (value is not null) value.IsMarked = true;
        }
    }

    /// <summary>Mueve la marca por la cuadrícula o por la carpeta abierta, y pasa de página al llegar al borde.</summary>
    public void Mark(int across, int down)
    {
        if (Opened is not null)
        {
            if (Inside.Count > 0) Marked = Inside[_marked is not null && Inside.IndexOf(_marked) is >= 0 and var now ? Math.Clamp(now + across + down * InsideColumns, 0, Inside.Count - 1) : 0];
            return;
        }
        if (_found.Count == 0) return;
        var at = _marked is null ? -1 : _found.IndexOf(_marked);
        var next = at < 0 || at / PageSize != Page ? Page * PageSize : at + across + down * Columns;
        if (next < 0 || next >= _found.Count && at / Columns == (_found.Count - 1) / Columns && down > 0) return;
        next = Math.Min(next, _found.Count - 1);
        Page = next / PageSize;
        Marked = _found[next];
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
        SortBy = LauncherSettings.ByHand;
        Save(s => { s.SortBy = LauncherSettings.ByHand; if (IsPartial) s.UsedOrder = []; else s.Order = []; });
        Filter();
    }
}
