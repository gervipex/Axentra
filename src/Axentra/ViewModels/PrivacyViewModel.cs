using System.ComponentModel;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public sealed record TweakGroup(string Label, IReadOnlyList<TweakItem> Items);

public partial class PrivacyViewModel : PageViewModel
{
    public override string Title => "Privacidad";
    public override string Subtitle => "Apaga la telemetría, la publicidad y lo que envía datos a Microsoft. Cada interruptor se puede deshacer.";

    public IReadOnlyList<TweakItem> Items { get; }
    public IReadOnlyList<TweakGroup> Groups { get; }
    [ObservableProperty] public partial string Headline { get; set; } = "Comprobando…";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial double Sweep { get; set; }

    public PrivacyViewModel()
    {
        Items = TweakCatalog.Privacy.Select(t => new TweakItem(t, s => Status = s)).ToList();
        Groups = Items.GroupBy(i => i.Tweak.Group).Select(g => new TweakGroup(g.Key, g.ToList())).ToList();
        foreach (var item in Items) item.PropertyChanged += OnItemChanged;
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TweakItem.IsOn)) Summarize();
    }

    public override async Task ShowAsync()
    {
        await Task.WhenAll(Items.Select(i => i.RefreshAsync()));
        Summarize();
    }

    private IEnumerable<TweakItem> Missing => Items.Where(i => i.IsAvailable && !i.IsOn && i.Tweak.Recommended);

    private void Summarize()
    {
        var available = Items.Where(i => i.IsAvailable).ToList();
        var on = available.Count(i => i.IsOn);
        Headline = $"{on} de {available.Count} activas";
        Sweep = available.Count == 0 ? 0 : 360.0 * on / available.Count;
        var missing = Missing.ToList();
        var locked = missing.Count(i => i.ShowAdminTag);
        Detail = missing.Count == 0 ? "Tienes activas todas las recomendadas."
            : (missing.Count == 1 ? "Falta 1 de las recomendadas." : $"Faltan {missing.Count} de las recomendadas.")
              + (locked > 0 ? $" {Format.Count(locked, "necesita", "necesitan")} permisos de administrador." : "");
    }

    [RelayCommand]
    private Task RestorePoint() => RunAsync("Creando un punto de restauración…", async () => Status = await RestorePoints.CreateAsync());

    [RelayCommand]
    private Task Check() => RunAsync("Comprobando en Windows…", async () =>
    {
        await ShowAsync();
        var missing = Missing.Select(i => i.Title).ToList();
        var (now, hours24) = (DateTime.Now, DockSettings.Load(Services.DockFile).Hours24);
        Status = $"Comprobado en Windows a la{(now.Hour % 12 == 1 && (!hours24 || now.Hour == 1) ? "" : "s")} {Format.Time(now, hours24)}{(hours24 ? "." : "")} " + (missing.Count switch
        {
            0 => "Todas las recomendadas están activas.",
            <= 3 => $"Sin activar: {string.Join(", ", missing)}.",
            _ => $"{missing.Count} recomendadas están sin activar.",
        });
    });

    [RelayCommand]
    private Task ApplyRecommended() => ChangeAsync(Missing.ToList(), true, "Ya tienes activas todas las recomendadas.",
        "¿Activar las protecciones recomendadas?", "Puedes quitarlas después con «Desactivar recomendadas».", "Activar");

    [RelayCommand]
    private Task RemoveRecommended() => ChangeAsync(Items.Where(i => i.IsAvailable && i.IsOn && i.Tweak.Recommended).ToList(), false, "No hay ninguna recomendada activa.",
        "¿Desactivar las protecciones recomendadas?", "Windows vuelve a estar como antes de activarlas y podrá enviar datos y mostrar sugerencias.", "Desactivar");

    private async Task ChangeAsync(IReadOnlyList<TweakItem> pending, bool value, string nothing, string question, string detail, string accept)
    {
        if (IsBusy) return;
        if (pending.Count == 0) { Status = nothing; return; }
        if (!await Dialogs.Current.AskAsync(question, $"Se cambiará lo siguiente: {Format.Count(pending.Count, "ajuste", "ajustes")}. {detail}", accept)) return;
        await RunAsync(value ? "Activando…" : "Desactivando…", async () => Status = await TweakItem.SetAllAsync(pending, value));
    }
}
