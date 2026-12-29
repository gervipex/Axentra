using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public sealed record SpotlightPlace(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path) is { Length: > 0 } name ? Folders.NameOf(name) : Path;
    public string RemoveText => $"No buscar en {Name}";
}

/// <summary>Qué encuentra Spotlight, dónde y qué recuerda.</summary>
public sealed partial class SpotlightOptions : ObservableObject
{
    private bool _isLoading;
    [ObservableProperty] public partial bool FindsFiles { get; set; } = true;
    [ObservableProperty] public partial bool FindsWindows { get; set; } = true;
    [ObservableProperty] public partial bool FindsPages { get; set; } = true;
    [ObservableProperty] public partial bool FindsWeb { get; set; } = true;
    [ObservableProperty] public partial bool KeepsHistory { get; set; } = true;
    [ObservableProperty] public partial string Engine { get; set; } = SpotlightSettings.Google;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHistory))] public partial string HistoryText { get; set; } = "";
    [ObservableProperty] public partial string ShortcutText { get; set; } = "";
    public bool HasHistory { get; private set; }
    public ObservableCollection<SpotlightPlace> Places { get; } = [];

    public void Load()
    {
        var saved = SharedFile.Load<SpotlightSettings>(Services.SpotlightFile);
        _isLoading = true;
        (FindsFiles, FindsWindows, FindsPages, FindsWeb, KeepsHistory, Engine) = (saved.FindsFiles, saved.FindsWindows, saved.FindsPages, saved.FindsWeb, saved.KeepsHistory, saved.Engine);
        _isLoading = false;
        Places.Clear();
        foreach (var place in saved.Places ?? FileFinder.Folders()) Places.Add(new(place));
        ShowHistory(saved);
        var shortcuts = SharedFile.Load<ShortcutSettings>(Services.ShortcutsFile);
        var info = ShortcutSettings.All.First(i => i.Id == ShortcutSettings.Spotlight);
        ShortcutText = shortcuts.IsOn(info) ? $"Se abre con {shortcuts.KeysOf(info).Name} o con la lupa de la barra. Las teclas se cambian en Teclado." : "Se abre con la lupa de la barra. En Teclado puedes ponerle un atajo.";
    }

    private void ShowHistory(SpotlightSettings saved)
    {
        HasHistory = saved.History.Count > 0;
        HistoryText = saved.History.Count switch { 0 => "Lo último que abras saldrá al principio. No sale de este PC.", 1 => "Hay una cosa guardada, solo en este PC.", var n => $"Hay {n} cosas guardadas, solo en este PC." };
    }

    partial void OnFindsFilesChanged(bool value) => Keep(s => s.FindsFiles = value);
    partial void OnFindsWindowsChanged(bool value) => Keep(s => s.FindsWindows = value);
    partial void OnFindsPagesChanged(bool value) => Keep(s => s.FindsPages = value);
    partial void OnFindsWebChanged(bool value) => Keep(s => s.FindsWeb = value);
    partial void OnKeepsHistoryChanged(bool value) => Keep(s => { s.KeepsHistory = value; if (!value) s.History = []; });

    [RelayCommand] private void UseEngine(string engine) { Engine = engine; Keep(s => s.Engine = engine); }
    [RelayCommand] private void ClearHistory() => Keep(s => s.History = []);

    [RelayCommand]
    private async Task AddPlace()
    {
        var picked = await LauncherViewModel.Storage.OpenFolderPickerAsync(new() { Title = "Elige una carpeta", AllowMultiple = true });
        foreach (var path in picked.Select(p => p.TryGetLocalPath()).OfType<string>())
            if (!Places.Any(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) Places.Add(new(path));
        KeepPlaces();
    }

    [RelayCommand] private void RemovePlace(SpotlightPlace place) { Places.Remove(place); KeepPlaces(); }
    private void KeepPlaces() { var all = Places.Select(p => p.Path).ToList(); Keep(s => s.Places = all); }

    // Spotlight lo lee cada vez que se abre: no hay que avisarle.
    private void Keep(Action<SpotlightSettings> change)
    {
        if (_isLoading) return;
        try { ShowHistory(SharedFile.Change(Services.SpotlightFile, change)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { HistoryText = $"No se ha podido guardar: {e.Message}"; }
    }
}
