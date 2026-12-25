using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Axentra.Core;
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
    public string PinLabel => IsPinned ? "Quitar" : "Añadir";
}

public partial class LauncherViewModel : PageViewModel
{
    public override string Title => "Lanzador";
    public override string Subtitle => "Ten a mano los programas y carpetas que más usas.";

    private IReadOnlyList<LaunchTile> _all = [];
    public ObservableCollection<LaunchTile> Pinned { get; } = [];
    public ObservableCollection<LaunchTile> Programs { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool HasNoPins { get; set; }

    partial void OnSearchChanged(string value) => Filter();

    public override Task ShowAsync() => RunAsync("", async () =>
    {
        ShowPins();
        if (_all.Count > 0) return;
        var items = await Task.Run(Launcher.StartMenu);
        _all = items.Select(i => new LaunchTile(i, IsPinned(i.Path))).ToList();
        Filter();
    });

    private static bool IsPinned(string path) => Services.Settings.Pinned.Contains(path, StringComparer.OrdinalIgnoreCase);

    private void ShowPins()
    {
        Pinned.Clear();
        foreach (var path in Services.Settings.Pinned) Pinned.Add(new(Launcher.FromPath(path), true));
        HasNoPins = Pinned.Count == 0;
        foreach (var tile in _all) tile.IsPinned = IsPinned(tile.Path);
    }

    private void Filter()
    {
        Programs.Clear();
        foreach (var tile in _all.Where(t => t.Name.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase))) Programs.Add(tile);
    }

    [RelayCommand]
    private Task Open(LaunchTile tile) => RunAsync("", () => Task.Run(() => Launcher.Open(tile.Item)));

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

    private static IStorageProvider Storage =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }
            ? window.StorageProvider : throw new InvalidOperationException("La ventana no está abierta.");

    private void Add(IEnumerable<IStorageItem> items)
    {
        foreach (var item in items)
            if (item.TryGetLocalPath() is { } path && !IsPinned(path)) Services.Settings.Pinned.Add(path);
        Save();
    }
}
