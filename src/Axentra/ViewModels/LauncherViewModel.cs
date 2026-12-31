using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Axentra.Core;
using Axentra.Dock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class LaunchTile(LaunchItem item, bool pinned, bool likeMac) : ObservableObject
{
    public LaunchItem Item { get; } = item;
    public string Name => Item.Name;
    public string Path => Item.Path;
    public string Initial => Name[..1].ToUpperInvariant();
    public LazyIcon Icon { get; } = LazyIcon.ForLauncher(item.Path, likeMac, 64); // el mismo que en el lanzador
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PinLabel))] public partial bool IsPinned { get; set; } = pinned;
    public string PinLabel => IsPinned ? "Quitar de favoritos" : "Añadir a favoritos";
}

public partial class LauncherViewModel : PageViewModel
{
    public override string Title => "Lanzador";
    public override string Subtitle => "Todas tus apps en una pantalla, un buscador para encontrar lo que sea y una vista con todas las ventanas y escritorios.";

    public SpotlightOptions Spotlight { get; } = new();
    [ObservableProperty] public partial bool MissionShowsMinimized { get; set; } = true;
    [ObservableProperty] public partial string MissionText { get; set; } = "";
    partial void OnMissionShowsMinimizedChanged(bool value) { if (SharedFile.Load<MissionSettings>(Services.MissionFile).ShowsMinimized != value) SharedFile.Change<MissionSettings>(Services.MissionFile, s => s.ShowsMinimized = value); }

    private void LoadMission()
    {
        MissionShowsMinimized = SharedFile.Load<MissionSettings>(Services.MissionFile).ShowsMinimized;
        var saved = SharedFile.Load<ShortcutSettings>(Services.ShortcutsFile);
        var keys = ShortcutSettings.All.Where(i => i.Id is ShortcutSettings.Mission or ShortcutSettings.MissionToo && saved.IsOn(i)).Select(i => saved.KeysOf(i).Name).ToList();
        MissionText = $"Todas las ventanas a la vez y tus escritorios. Se abre {(keys.Count > 0 ? $"con {string.Join(" o ", keys)}, o " : "")}con su botón. Los nombres que pongas a los escritorios solo se ven aquí.";
    }

    private LauncherApps? _apps;
    private bool _likeMac = true;
    private Dictionary<LaunchItem, LaunchTile> _tiles = [];
    private IReadOnlyList<LaunchTile> _all = [];
    public ObservableCollection<LaunchTile> Pinned { get; } = [];
    public ObservableCollection<LaunchTile> Programs { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool HasNoPins { get; set; }
    /// <summary>Cuántas salen en el lanzador con el filtro puesto.</summary>
    [ObservableProperty] public partial string ListText { get; set; } = "En el lanzador";
    [ObservableProperty] public partial string EmptyText { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText), nameof(StateDetail), nameof(ActionText))] public partial bool IsOn { get; set; }
    public string StateText => IsOn ? "Activado" : "Pantalla de apps";
    public string StateDetail => IsOn ? "La tecla Windows abre todas tus apps. Sigue funcionando al cerrar Axentra."
        : "Al activarlo, la tecla Windows abre todas tus apps a pantalla completa en lugar del menú Inicio, y también los botones del dock y de la barra.";
    public string ActionText => IsOn ? "Desactivar" : "Activar";

    /// <summary>Qué apps salen al abrirlo.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsText), nameof(IsPicking))] public partial string Shows { get; set; } = LauncherSettings.Automatic;
    public bool IsPicking => Shows == LauncherSettings.Picked;
    public string ShowsText => Shows switch
    {
        LauncherSettings.Installed => "Todo lo que has instalado, juegos incluidos. De las que vienen con Windows solo sale Configuración.",
        LauncherSettings.Picked => "Solo las que marques. Pulsa «Elegir apps» para cambiarlas.",
        LauncherSettings.Everything => "Todas, también las del sistema.",
        _ => "Axentra elige las que más usas y tus juegos. De las que vienen con Windows solo sale Configuración.",
    };

    [RelayCommand]
    private async Task Show(string mode)
    {
        if (mode == LauncherSettings.Picked && SharedFile.Load<LauncherSettings>(Services.LauncherFile).Chosen.Count == 0 && !await PickAsync()) return;
        SharedFile.Change<LauncherSettings>(Services.LauncherFile, s => s.Shows = mode);
        Shows = mode;
        Status = "";
        await ShowListAsync();
    }

    [RelayCommand] private async Task Pick() { if (await PickAsync()) await ShowListAsync(); }

    private async Task<bool> PickAsync()
    {
        var settings = SharedFile.Load<LauncherSettings>(Services.LauncherFile);
        // La primera vez vienen marcadas las que elegiría Axentra.
        var (all, marked) = await Task.Run(() =>
        {
            var apps = Launcher.AllApps(settings.Added);
            var ranking = new AppRanking(Services.Registry, SharedFile.Load<AppUse>(Services.UseFile), DateTime.UtcNow);
            var chosen = settings.Chosen.Count > 0 ? LauncherSettings.Picked : LauncherSettings.Automatic;
            var now = LauncherSettings.Select(chosen, apps, settings.Chosen, ranking.Of, i => IsPinned(i.Path), _ => false).ToHashSet();
            return (apps.OrderByDescending(now.Contains).ToList(), now);
        });
        var items = all.Select(i => new DialogItem(i.Name) { IsSelected = marked.Contains(i) }).ToList();
        if (!await Dialogs.Current.AskAsync("Elige las apps del lanzador", "Marca las que quieres ver. Las demás no se borran, y el buscador del lanzador las encuentra.", "Guardar", items: items)) return false;
        var paths = all.Where((_, i) => items[i].IsSelected).Select(i => i.Path).ToList();
        if (paths.Count == 0) { Status = "No has marcado ninguna app."; return false; }
        SharedFile.Change<LauncherSettings>(Services.LauncherFile, s => s.Chosen = paths);
        Status = $"{Format.Count(paths.Count, "app elegida", "apps elegidas")}.";
        return true;
    }

    /// <summary>Lo que se añade al lanzador y al Explorador.</summary>
    [ObservableProperty] public partial bool FindsMore { get; set; } = true;
    [ObservableProperty] public partial bool ShowsFiles { get; set; } = true;
    private bool _isLoading;

    partial void OnFindsMoreChanged(bool value) => Keep(s => s.FindsMore = value);
    partial void OnShowsFilesChanged(bool value) => Keep(s => s.ShowsFiles = value);

    private async void Keep(Action<LauncherSettings> change)
    {
        if (_isLoading) return;
        try
        {
            SharedFile.Change(Services.LauncherFile, change);
            if (DockControl.IsRunning) await DockControl.ApplyAsync();
            else if (ShowsFiles && !DockControl.IsNeeded) Status = "Para la barra espaciadora tiene que estar puesto el dock, el lanzador, el teclado o un widget.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Status = $"No se ha podido guardar: {e.Message}"; }
    }

    private void LoadState()
    {
        var settings = SharedFile.Load<LauncherSettings>(Services.LauncherFile);
        IsOn = DockControl.HasLauncher;
        _isLoading = true;
        (FindsMore, ShowsFiles) = (settings.FindsMore, settings.ShowsFiles);
        _isLoading = false;
        Shows = settings.Mode;
    }

    [RelayCommand]
    private Task Toggle() => RunAsync(IsOn ? "Desactivando…" : "Activando…", async () =>
    {
        var on = !IsOn;
        DockControl.Save(DockSettings.Load(Services.DockFile).Enabled, on);
        try { await DockControl.ApplyAsync(); }
        finally { LoadState(); }
        Services.Log.Write(on ? "Lanzador activado" : "Lanzador desactivado");
        Status = on ? "Listo. Pulsa la tecla Windows para probarlo." : "La tecla Windows y los botones del dock y de la barra vuelven a abrir el menú Inicio.";
    });

    [RelayCommand]
    private static void OpenNow() => new LaunchpadWindow().Show();

    partial void OnSearchChanged(string value) => Filter();

    public override Task ShowAsync() => RunAsync("", async () =>
    {
        LoadState();
        Spotlight.Load();
        LoadMission();
        if (DockSettings.Load(Services.DockFile).MacIcons is var likeMac && likeMac != _likeMac) (_likeMac, _tiles, _all) = (likeMac, [], []);
        ShowPins();
        if (_apps is not null) await ShowListAsync(); // sale al momento, y después se mira si hay apps nuevas
        _apps = await Task.Run(() => new LauncherApps());
        await ShowListAsync();
    });

    // La lista es la del lanzador: cambia con el filtro, con los favoritos y con lo que se oculta en él.
    private async Task ShowListAsync()
    {
        if (_apps is not { } apps) return;
        var shown = await Task.Run(apps.Shown);
        if (_apps != apps) return;
        ListText = $"En el lanzador: {Format.Count(shown.Count, "app", "apps")}";
        if (_all.Select(t => t.Item).SequenceEqual(shown)) return;
        foreach (var item in shown) if (!_tiles.ContainsKey(item)) _tiles[item] = new(item, false, _likeMac);
        _all = shown.Select(i => _tiles[i]).ToList();
        foreach (var tile in _all) tile.IsPinned = IsPinned(tile.Path);
        Filter();
    }

    private static bool IsPinned(string path) => Services.Settings.Pinned.Contains(path, StringComparer.OrdinalIgnoreCase);

    private void ShowPins()
    {
        Pinned.Clear();
        foreach (var path in Services.Settings.Pinned.Where(p => !Apps.IsGone(p))) Pinned.Add(new(Launcher.FromPath(path), true, _likeMac));
        HasNoPins = Pinned.Count == 0;
        foreach (var tile in _all) tile.IsPinned = IsPinned(tile.Path);
    }

    private int _filter;

    // Las filas entran por tandas: entre una y otra la ventana sigue atendiendo los clics.
    private async void Filter()
    {
        var turn = ++_filter;
        Programs.Clear();
        var found = _all.Where(t => WindowsNames.Matches(t.Item, Search.Trim())).ToList();
        EmptyText = found.Count > 0 ? "" : Shows == LauncherSettings.Everything ? "No hay ninguna app con ese nombre." : "No está entre las que salen con este filtro. Pulsa «Todas» para verlas todas.";
        foreach (var batch in found.Chunk(20))
        {
            foreach (var tile in batch) Programs.Add(tile);
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
            if (turn != _filter) return;
        }
    }

    [RelayCommand]
    private Task Open(LaunchTile tile) => RunAsync("", () => Task.Run(() => Services.Open(tile.Item)));

    [RelayCommand]
    private void TogglePin(LaunchTile tile)
    {
        if (tile.IsPinned) Services.Settings.Pinned.RemoveAll(p => p.Equals(tile.Path, StringComparison.OrdinalIgnoreCase));
        else Services.Settings.Pinned.Add(tile.Path);
        Save();
    }

    private void Save()
    {
        Status = Services.SaveSettings() ?? "";
        ShowPins();
        _ = ShowListAsync();
    }

    [RelayCommand]
    private async Task AddFile()
    {
        var files = await Storage.OpenFilePickerAsync(new() { Title = "Elige un programa o archivo", AllowMultiple = true });
        Add(files);
    }

    [RelayCommand]
    private async Task AddFolder()
    {
        var folders = await Storage.OpenFolderPickerAsync(new() { Title = "Elige una carpeta", AllowMultiple = true });
        Add(folders);
    }

    internal static IStorageProvider Storage =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }
            ? window.StorageProvider : throw new InvalidOperationException("La ventana no está abierta.");

    private void Add(IEnumerable<IStorageItem> items)
    {
        foreach (var item in items)
            if (item.TryGetLocalPath() is { } path && !IsPinned(path)) Services.Settings.Pinned.Add(path);
        Save();
    }
}
