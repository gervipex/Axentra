using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class CleanItem : ObservableObject
{
    private readonly Action _changed;

    public CleanItem(CleanTarget target, Action changed)
    {
        (Target, _changed) = (target, changed);
        IsSelected = target.SelectedByDefault && CanClean;
    }

    public CleanTarget Target { get; }
    public string Title => Target.Title;
    public string Description => Target.Description;
    public bool CanClean => !Target.NeedsAdmin || Shell.IsAdmin;
    public bool ShowAdminTag => !CanClean;
    public long Bytes { get; private set; }

    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial string Size { get; set; } = "";

    partial void OnIsSelectedChanged(bool value) => _changed();

    public void SetScan(CleanResult? result)
    {
        Bytes = result?.Bytes ?? 0;
        Size = result is null ? "" : result.Files == 0 ? "Nada" : Format.Bytes(result.Bytes);
    }
}

public partial class CleaningViewModel : PageViewModel
{
    public override string Title => "Limpieza";
    public override string Subtitle => "Borra archivos que ya no hacen falta. Nunca toca Documentos, Descargas ni Escritorio.";

    public IReadOnlyList<CleanItem> Items { get; }
    [ObservableProperty] public partial string Total { get; set; } = "";
    private bool _scanned;

    public CleaningViewModel() => Items = CleanCatalog.All.Select(t => new CleanItem(t, UpdateTotal)).ToList();

    public override Task ShowAsync() => _scanned ? Task.CompletedTask : Scan();

    private void UpdateTotal()
    {
        if (Items is null) return; // aún se están creando las filas
        Total = Format.Bytes(Items.Where(i => i.IsSelected).Sum(i => i.Bytes));
    }

    [RelayCommand]
    private Task Scan() => RunAsync("Buscando qué se puede limpiar…", ScanItems);

    private async Task ScanItems()
    {
        foreach (var item in Items.Where(i => i.CanClean))
        {
            item.SetScan(await Task.Run(() => Cleaner.Scan(item.Target)));
            UpdateTotal();
        }
        _scanned = true;
    }

    [RelayCommand]
    private async Task Clean()
    {
        if (IsBusy) return;
        var selected = Items.Where(i => i.IsSelected && i.CanClean && i.Bytes > 0).ToList();
        if (selected.Count == 0) { Status = "No hay nada que limpiar en lo que has marcado."; return; }
        var list = string.Join("\n", selected.Select(i => $"•  {i.Title}: {i.Size}"));
        if (!await Dialogs.Current.AskAsync($"¿Borrar {Total}?", $"{list}\n\nEstos archivos no van a la papelera.", "Borrar", danger: true)) return;

        await RunAsync("Limpiando…", async () =>
        {
            long bytes = 0;
            var skipped = 0;
            var blocked = new List<string>();
            foreach (var item in selected)
            {
                if (await Task.Run(() => Cleaner.RunningBlocker(item.Target)) is not null) { blocked.Add(item.Title); continue; }
                var result = await CleanOne(item.Target);
                bytes += result.Bytes;
                skipped += result.Skipped;
                Services.Log.Write($"Limpieza de {item.Title}: {Format.Bytes(result.Bytes)}, {Format.Count(result.Files, "archivo", "archivos")}, {result.Skipped} en uso");
            }
            await ScanItems();
            Status = $"Has liberado {Format.Bytes(bytes)}."
                + (skipped > 0 ? $" {Format.Count(skipped, "archivo estaba en uso y sigue", "archivos estaban en uso y siguen")} ahí." : "")
                + (blocked.Count > 0 ? $" Cierra el navegador para limpiar: {string.Join(", ", blocked)}." : "");
        });
    }

    private static async Task<CleanResult> CleanOne(CleanTarget target)
    {
        if (target.Service is null) return await Task.Run(() => Cleaner.Clean(target));
        // "net stop" espera a que pare del todo; falla si ya estaba parado y entonces no hay que volver a iniciarlo.
        var stopped = (await Shell.RunAsync(Shell.System32("net.exe"), ["stop", target.Service, "/y"])).ExitCode == 0;
        try { return await Task.Run(() => Cleaner.Clean(target)); }
        finally { if (stopped) await Shell.RunAsync(Shell.System32("net.exe"), ["start", target.Service]); }
    }
}
