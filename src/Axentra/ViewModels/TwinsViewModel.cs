using System.Collections.ObjectModel;
using Avalonia.Threading;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class TwinCopyItem(TwinItem owner, TwinCopy copy, bool isChosen) : ObservableObject
{
    public TwinCopy Copy { get; } = copy;
    public string Place { get; } = SpaceItem.Folder(copy.Place) + (copy.Name == owner.Name ? "" : $" › {copy.Name}");
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Fate))] public partial bool IsChosen { get; set; } = isChosen;
    public string Fate => IsChosen ? "A la papelera" : "Se queda";
    partial void OnIsChosenChanged(bool value) => owner.Changed(this);
}

public sealed class TwinItem
{
    private readonly Action _changed;
    public TwinGroup Group { get; }
    public string Name { get; }
    public string Count { get; }
    public string Size { get; }
    public string Letter { get; }
    public string Color { get; }
    public IReadOnlyList<TwinCopyItem> Copies { get; }

    public TwinItem(TwinGroup group, Action changed)
    {
        (Group, _changed) = (group, changed);
        Name = group.Copies[0].Name;
        Count = $"{group.Copies.Count} copias iguales";
        Size = Format.Bytes(group.Bytes);
        Letter = DiskUse.KindOf(Name) switch { SpaceKind.Videos => "V", SpaceKind.Pictures => "F", _ => Path.GetExtension(Name) is { Length: > 1 } kind ? kind[1..2].ToUpperInvariant() : "?" };
        Color = "Part" + DiskUse.KindOf(Name);
        Copies = group.Copies.Select(c => new TwinCopyItem(this, c, Twins.IsSpare(group, c))).ToList();
    }

    public IReadOnlyList<TwinCopy> Chosen => Copies.Where(c => c.IsChosen).Select(c => c.Copy).ToList();

    /// <summary>Siempre se queda una: al marcar la última, se queda otra en su lugar.</summary>
    internal void Changed(TwinCopyItem item)
    {
        if (Copies.All(c => c.IsChosen)) { Copies.First(c => c != item).IsChosen = false; return; }
        _changed();
    }
}

/// <summary>Los archivos repetidos, dentro de Espacio en disco. Tampoco mira nada hasta que se pide.</summary>
public partial class TwinsViewModel : ObservableObject
{
    private const int Most = 60;
    private CancellationTokenSource? _reading;
    private int _hidden;

    public ObservableCollection<TwinItem> Items { get; } = [];
    [ObservableProperty] public partial string Headline { get; set; } = "¿Tienes algo guardado dos veces?";
    [ObservableProperty] public partial string Detail { get; set; } = "Mira en tu Escritorio, Documentos, Descargas, Imágenes, Música y Videos.";
    [ObservableProperty] public partial string RemoveText { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LookText))] public partial bool IsReading { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LookText))] public partial bool HasLooked { get; set; }
    [ObservableProperty] public partial bool CanRemove { get; set; }
    [ObservableProperty] public partial bool HasItems { get; set; }
    public string LookText => IsReading ? "Parar" : HasLooked ? "Buscar otra vez" : "Buscar repetidos";

    private void Count()
    {
        var chosen = Items.Sum(i => i.Chosen.Count);
        HasItems = Items.Count > 0;
        CanRemove = chosen > 0 && !IsReading;
        RemoveText = $"Mandar {Format.Count(chosen, "copia", "copias")} a la papelera";
        if (IsReading || !HasLooked) return;
        if (Items.Count == 0) { (Headline, Detail) = ("No hay nada repetido", "No hay archivos iguales de más de 1 MB en tus carpetas."); return; }
        Headline = chosen > 0 ? $"Puedes recuperar {Format.Bytes(Items.Sum(i => i.Group.Bytes * i.Chosen.Count))}" : "Elige las copias que sobran";
        Detail = $"{(Items.Count == 1 ? "1 archivo está repetido" : $"{Items.Count} archivos están repetidos")}{(_hidden > 0 ? $", y {_hidden} más que ocupan menos" : "")}. Marcadas: {Format.Count(chosen, "copia", "copias")}.";
    }

    [RelayCommand]
    private async Task Look()
    {
        if (IsReading) { _reading?.Cancel(); return; }
        var reading = _reading = new();
        IsReading = true;
        Items.Clear();
        Count();
        (Headline, Detail) = ("Buscando repetidos…", "Puedes seguir usando el PC mientras tanto.");
        try
        {
            var done = new TaskCompletionSource<IReadOnlyList<TwinGroup>>();
            new Thread(() =>
            {
                try
                {
                    done.SetResult(Twins.Find(FileFinder.Folders(), (read, all) => Dispatcher.UIThread.Post(() => { if (IsReading) Detail = $"Comparando… {Format.Bytes(read)} de {Format.Bytes(all)}"; }), reading.Token));
                }
                catch (Exception e) { done.SetException(e); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Repetidos" }.Start();
            var groups = await done.Task;
            _hidden = Math.Max(0, groups.Count - Most);
            foreach (var group in groups.Take(Most)) Items.Add(new(group, Count));
            HasLooked = true;
        }
        catch (OperationCanceledException) { (Headline, Detail, HasLooked) = ("Se ha parado la búsqueda", "Puedes volver a buscar cuando quieras.", false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (Headline, Detail, HasLooked) = ("No se ha podido buscar", "Windows no ha dejado leer tus carpetas.", false);
            Services.Log.Write($"Error al buscar repetidos: {e.Message}");
        }
        finally
        {
            IsReading = false;
            Count();
        }
    }

    [RelayCommand]
    private async Task Remove()
    {
        if (!CanRemove) return;
        CanRemove = false;
        var chosen = Items.Select(i => (Item: i, i.Chosen)).Where(i => i.Chosen.Count > 0).ToList();
        var (gone, bytes, asked) = await Task.Run(() =>
        {
            // Justo antes se vuelve a mirar cada una: si algo ha cambiado desde que se comparó, no se toca.
            var ready = chosen.SelectMany(c => Twins.Removable(c.Item.Group, c.Chosen).Select(copy => (Copy: copy, c.Item.Group.Bytes))).ToList();
            if (ready.Count > 0) RecycleBin.Move(ready.Select(r => r.Copy.Path).ToList());
            var moved = ready.Where(r => !Path.Exists(r.Copy.Path)).ToList();
            return (moved.Select(m => m.Copy).ToHashSet(), moved.Sum(m => m.Bytes), chosen.Sum(c => c.Chosen.Count));
        });
        foreach (var (item, _) in chosen)
        {
            var left = item.Group.Copies.Where(c => !gone.Contains(c)).ToList();
            if (left.Count == item.Group.Copies.Count) continue;
            if (left.Count < 2) Items.Remove(item);
            else Items[Items.IndexOf(item)] = new(item.Group with { Copies = left }, Count);
        }
        Services.Log.Write($"Repetidos a la papelera: {gone.Count} de {asked}, {Format.Bytes(bytes)}");
        Count();
        if (gone.Count > 0) (Headline, Detail) = ($"{Format.Bytes(bytes)} en la papelera", "Vacíala para recuperar el espacio, o ábrela si quieres devolver algo a su sitio.");
        if (gone.Count < asked) Detail = $"{Format.Count(asked - gone.Count, "copia sigue", "copias siguen")} en su sitio: puede que se hayan abierto o cambiado.";
    }

    [RelayCommand] private static void Reveal(TwinCopyItem item) => Task.Run(() => Shell.ShowInExplorer(item.Copy.Path));
}
