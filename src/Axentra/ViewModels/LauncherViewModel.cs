using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Axentra.Core;
using Axentra.Dock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class LaunchTile(LaunchItem item, bool pinned) : ObservableObject
{
    public LaunchItem Item { get; } = item;
    public string Name => Item.Name;
    public string Path => Item.Path;
    public string Initial => Name[..1].ToUpperInvariant();
    public LazyIcon Icon { get; } = new(() => IconReader.ForPath(item.Path));
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PinLabel))] public partial bool IsPinned { get; set; } = pinned;
    public string PinLabel => IsPinned ? "Quitar de favoritos" : "Añadir a favoritos";
}

public partial class LauncherViewModel : PageViewModel
{
    public override string Title => "Lanzador";
    public override string Subtitle => "Todas tus apps en una pantalla, y tus favoritos a mano.";

    private IReadOnlyList<LaunchTile> _all = [];
    public ObservableCollection<LaunchTile> Pinned { get; } = [];
    public ObservableCollection<LaunchTile> Programs { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool HasNoPins { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText), nameof(StateDetail), nameof(ActionText))] public partial bool IsOn { get; set; }
    public string StateText => IsOn ? "Activado" : "Pantalla de apps";
    public string StateDetail => IsOn ? "La tecla Windows abre todas tus apps. Sigue funcionando al cerrar Axentra."
        : "Al activarlo, la tecla Windows abre todas tus apps a pantalla completa en lugar del menú Inicio.";
    public string ActionText => IsOn ? "Desactivar" : "Activar";

    /// <summary>Qué apps salen al abrirlo.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsText), nameof(IsPicking))] public partial string Shows { get; set; } = LauncherSettings.Automatic;
    public bool IsPicking => Shows == LauncherSettings.Picked;
    public string ShowsText => Shows switch
    {
        LauncherSettings.Installed => "Todo lo que has instalado, juegos incluidos. No salen las apps que vienen con Windows.",
        LauncherSettings.Picked => "Solo las que marques. Pulsa «Elegir apps» para cambiarlas.",
        LauncherSettings.Everything => "Todas, también las del sistema.",
        _ => "Axentra elige las que más usas y tus juegos. No salen las apps que vienen con Windows.",
    };

    [RelayCommand]
    private async Task Show(string mode)
    {
        if (mode == LauncherSettings.Picked && SharedFile.Load<LauncherSettings>(Services.LauncherFile).Chosen.Count == 0 && !await PickAsync()) return;
        SharedFile.Change<LauncherSettings>(Services.LauncherFile, s => s.Shows = mode);
        Shows = mode;
        Status = "Guardado. Ábrelo para verlo.";
    }

    [RelayCommand] private Task Pick() => PickAsync();

    private async Task<bool> PickAsync()
    {
        var settings = SharedFile.Load<LauncherSettings>(Services.LauncherFile);
        // La primera vez vienen marcadas las que elegiría Axentra.
        var (all, marked) = await Task.Run(() =>
        {
            var apps = Launcher.AllApps();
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

    private void LoadState()
    {
        var settings = SharedFile.Load<LauncherSettings>(Services.LauncherFile);
        IsOn = settings.Enabled || DockSettings.Load(Services.DockFile) is { Enabled: true, WindowsKey: true };
        Shows = settings.Mode;
    }

    [RelayCommand]
    private Task Toggle() => RunAsync(IsOn ? "Desactivando…" : "Activando…", async () =>
    {
        var on = !IsOn;
        SharedFile.Change<LauncherSettings>(Services.LauncherFile, s => s.Enabled = on);
        DockSettings.Change(Services.DockFile, s => s.WindowsKey = on);
        try { await DockControl.ApplyAsync(); }
        finally { LoadState(); }
        Services.Log.Write(on ? "Lanzador activado" : "Lanzador desactivado");
        Status = on ? "Listo. Pulsa la tecla Windows para probarlo." : "La tecla Windows vuelve a abrir el menú Inicio.";
    });

    [RelayCommand]
    private static void OpenNow() => new LaunchpadWindow().Show();

    partial void OnSearchChanged(string value) => Filter();

    public override Task ShowAsync() => RunAsync("", async () =>
    {
        LoadState();
        ShowPins();
        if (_all.Count > 0) return;
        var items = await Task.Run(() => Launcher.StartMenu().Where(i => !Apps.IsGone(i.Path)).ToList());
        _all = items.Select(i => new LaunchTile(i, IsPinned(i.Path))).ToList();
        Filter();
    });

    private static bool IsPinned(string path) => Services.Settings.Pinned.Contains(path, StringComparer.OrdinalIgnoreCase);

    private void ShowPins()
    {
        Pinned.Clear();
        foreach (var path in Services.Settings.Pinned.Where(p => !Apps.IsGone(p))) Pinned.Add(new(Launcher.FromPath(path), true));
        HasNoPins = Pinned.Count == 0;
        foreach (var tile in _all) tile.IsPinned = IsPinned(tile.Path);
    }

    private int _filter;

    // Las filas entran por tandas: entre una y otra la ventana sigue atendiendo los clics.
    private async void Filter()
    {
        var turn = ++_filter;
        Programs.Clear();
        foreach (var batch in _all.Where(t => t.Name.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase)).Chunk(20))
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
