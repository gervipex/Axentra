using Axentra.Core;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class PrivacyViewModel : PageViewModel
{
    public override string Title => "Privacidad";
    public override string Subtitle => "Decide qué comparte Windows. Al apagar un ajuste vuelve el valor que tenías antes.";

    public IReadOnlyList<TweakItem> Items { get; }

    public PrivacyViewModel() => Items = TweakCatalog.Privacy.Select(t => new TweakItem(t, s => Status = s)).ToList();

    public override Task ShowAsync()
    {
        foreach (var item in Items) item.Refresh();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task EnableAll()
    {
        var pending = Items.Where(i => i.CanChange && !i.IsOn).ToList();
        if (pending.Count == 0) { Status = "Ya está activado todo lo que se puede cambiar ahora."; return; }
        if (!await Dialogs.Current.AskAsync("¿Activar todas las protecciones?",
                $"Se cambiará lo siguiente: {Format.Count(pending.Count, "ajuste", "ajustes")}. Puedes apagar cualquiera más tarde.", "Activar todas")) return;
        foreach (var item in pending) item.IsOn = true;
        var failed = pending.Count(i => !Services.Tweaks.IsApplied(TweakCatalog.Privacy.First(t => t.Title == i.Title)));
        Status = failed == 0 ? $"{Format.Count(pending.Count, "protección activada", "protecciones activadas")}." : $"{pending.Count - failed} activadas y {failed} sin cambiar.";
    }
}
