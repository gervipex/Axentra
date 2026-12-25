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
        Groups = Items.GroupBy(i => i.Tweak.Group).Select(g => new TweakGroup(g.Key.ToUpperInvariant(), g.ToList())).ToList();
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
        Headline = $"{on} de {available.Count} protecciones activas";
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
    private async Task ApplyRecommended()
    {
        if (IsBusy) return;
        var pending = Missing.Where(i => i.CanChange).ToList();
        if (pending.Count == 0)
        {
            Status = Missing.Any() ? "Las que faltan necesitan permisos. Reinicia Axentra con permisos." : "Ya tienes todas las recomendadas.";
            return;
        }
        if (!await Dialogs.Current.AskAsync("¿Aplicar las protecciones recomendadas?",
                $"Se cambiará lo siguiente: {Format.Count(pending.Count, "ajuste", "ajustes")}. Puedes apagar cualquiera más tarde.", "Aplicar")) return;
        await RunAsync("Aplicando…", async () =>
        {
            var done = 0;
            foreach (var item in pending)
                if (await item.SetAsync(true)) done++;
            Status = done == pending.Count ? $"{Format.Count(done, "protección activada", "protecciones activadas")}."
                : $"{done} activadas y {pending.Count - done} sin cambiar. Tienes el motivo en Ajustes, en el registro de cambios.";
        });
    }
}
