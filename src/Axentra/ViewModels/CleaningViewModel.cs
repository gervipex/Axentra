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
        Icon = Avalonia.Media.Geometry.Parse(Icons.ForTarget(target.Id));
        IsSelected = target.SelectedByDefault && CanClean;
    }

    public CleanTarget Target { get; }
    public string Title => Target.Title;
    public string Description => Target.Description;
    public bool CanClean => !Target.NeedsAdmin || Shell.IsAdmin;
    public bool ShowAdminTag => !CanClean;
    public Avalonia.Media.Geometry Icon { get; }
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

public sealed record CleanGroup(string Label, IReadOnlyList<CleanItem> Items);

public partial class CleaningViewModel : PageViewModel
{
    public override string Title => "Limpieza";
    public override string Subtitle => "Restos que Windows y tus programas van dejando. Nunca toca Documentos, Descargas ni Escritorio.";

    public IReadOnlyList<CleanItem> Items { get; }
    public IReadOnlyList<CleanGroup> Groups { get; }
    [ObservableProperty] public partial string Headline { get; set; } = "Listo para analizar";
    [ObservableProperty] public partial string Detail { get; set; } = "Pulsa Analizar para ver cuánto espacio puedes recuperar.";
    /// <summary>Parte del anillo pintada, en grados.</summary>
    [ObservableProperty] public partial double Sweep { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanClean))] public partial long TotalBytes { get; set; }
    public bool CanClean => IsIdle && TotalBytes > 0;
    private bool _scanned;
    /// <summary>La última vez que se borró algo.</summary>
    public static DateTime Cleaned { get; private set; }

    public CleaningViewModel()
    {
        Items = CleanCatalog.All.Select(t => new CleanItem(t, UpdateTotal)).ToList();
        Groups = Items.GroupBy(i => i.Target.Group).Select(g => new CleanGroup(g.Key, g.ToList())).ToList();
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IsIdle)) OnPropertyChanged(nameof(CanClean)); };
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNever), nameof(IsWeekly), nameof(IsMonthly))] public partial string Every { get; set; } = CleanPlan.Never;
    public bool IsNever => Every == CleanPlan.Never;
    public bool IsWeekly => Every == CleanPlan.Weekly;
    public bool IsMonthly => Every == CleanPlan.Monthly;
    [ObservableProperty] public partial string PlanText { get; set; } = "";

    public override Task ShowAsync()
    {
        ShowPlan();
        return Task.CompletedTask;
    }

    private void ShowPlan()
    {
        var plan = AutoClean.Plan;
        Every = plan.Every;
        PlanText = "Solo lo recomendado, nunca la papelera. La caché de un navegador, si está cerrado."
            + (plan.Last is { } last ? $" La última, el {last:d 'de' MMMM}: {Format.Bytes(plan.Freed)}." : "");
    }

    [RelayCommand]
    private Task ChoosePlan(string every) => RunAsync("", async () =>
    {
        var done = await Task.Run(() => AutoClean.Set(every));
        ShowPlan();
        Status = !done ? "Windows no ha dejado programar la limpieza." : every switch
        {
            CleanPlan.Weekly => "Axentra limpiará sola cada semana y te dirá cuánto ha liberado.",
            CleanPlan.Monthly => "Axentra limpiará sola cada cuatro semanas y te dirá cuánto ha liberado.",
            _ => "La limpieza automática está apagada.",
        };
        if (done) Services.Log.Write($"Limpieza automática: {every}");
    });

    private void UpdateTotal()
    {
        if (!_scanned) return;
        TotalBytes = Items.Where(i => i.IsSelected).Sum(i => i.Bytes);
        Headline = Format.Bytes(TotalBytes);
        Detail = TotalBytes > 0 ? "Es lo que puedes recuperar con lo que has marcado."
            : Items.Any(i => i.Bytes > 0) ? "Marca algo de la lista para limpiarlo." : "No queda nada que limpiar.";
    }

    [RelayCommand]
    private void Select(string which)
    {
        foreach (var item in Items.Where(i => i.CanClean))
            item.IsSelected = which switch { "todo" => true, "nada" => false, _ => item.Target.SelectedByDefault };
    }

    [RelayCommand]
    private Task Scan() => RunAsync("", ScanItems);

    private async Task ScanItems()
    {
        var targets = Items.Where(i => i.CanClean).ToList();
        Sweep = 0;
        long found = 0;
        for (var i = 0; i < targets.Count; i++)
        {
            var item = targets[i];
            Headline = found == 0 ? "Analizando…" : Format.Bytes(found);
            Detail = $"Buscando en: {item.Title}";
            item.Size = "Buscando…";
            item.SetScan(await Task.Run(() => Cleaner.Scan(item.Target)));
            if (item.IsSelected) found += item.Bytes;
            Sweep = 360.0 * (i + 1) / targets.Count;
        }
        _scanned = true;
        UpdateTotal();
    }

    [RelayCommand]
    private async Task Clean()
    {
        if (IsBusy) return;
        var selected = Items.Where(i => i.IsSelected && i.CanClean && i.Bytes > 0).ToList();
        if (selected.Count == 0) { Status = "No hay nada que limpiar en lo que has marcado."; return; }
        var list = string.Join("\n", selected.Select(i => $"•  {i.Title}: {i.Size}"));
        if (!await Dialogs.Current.AskAsync($"¿Borrar {Headline}?", $"{list}\n\nEstos archivos no van a la papelera.", "Borrar", danger: true)) return;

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
            Cleaned = DateTime.UtcNow;
            await ScanItems();
            Headline = $"Has liberado {Format.Bytes(bytes)}";
            Status = "Limpieza terminada."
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
