using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Axentra.ViewModels;

public partial class TweakItem(Tweak tweak, Action<string> report) : ObservableObject
{
    private bool _loading;

    public Tweak Tweak => tweak;
    public string Title => tweak.Title;
    public string Description => tweak.Description;
    public bool ShowAdminTag => tweak.NeedsAdmin && !Shell.IsAdmin;
    public bool CanChange => !IsWorking;
    public string StateText => IsWorking ? "Cambiando…" : IsOn ? "Aplicado" : "Sin aplicar";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText))] public partial bool IsOn { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanChange), nameof(StateText))] public partial bool IsWorking { get; set; }
    /// <summary>false si este Windows no tiene lo que cambia el ajuste.</summary>
    [ObservableProperty] public partial bool IsAvailable { get; set; } = true;

    public async Task RefreshAsync()
    {
        var (available, on) = await Task.Run(async () =>
            (await Services.Runner.IsAvailableAsync(tweak), await Services.Runner.IsAppliedAsync(tweak)));
        IsAvailable = available;
        _loading = true;
        IsOn = on;
        _loading = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (!_loading) _ = SetAsync(value);
    }

    /// <summary>Devuelve false si Windows no ha aceptado el cambio.</summary>
    public async Task<bool> SetAsync(bool value)
    {
        if (ShowAdminTag)
        {
            await Permissions.OfferAsync(value ? $"Aplicar «{Title}»" : $"Quitar «{Title}»");
            await RefreshAsync();
            return false;
        }
        IsWorking = true;
        try
        {
            await Task.Run(() => value ? Services.Runner.ApplyAsync(tweak) : Services.Runner.RevertAsync(tweak));
            Services.Log.Write($"{(value ? "Activado" : "Desactivado")}: {Title}");
            await RefreshAsync();
            var done = IsOn == value;
            report(!done ? $"Windows ha vuelto a cambiar «{Title}» por su cuenta."
                : tweak.NeedsSignOut ? "Guardado. Se notará cuando cierres sesión y vuelvas a entrar." : "Guardado.");
            return done;
        }
        catch (Exception e)
        {
            Services.Log.Write($"Error en «{Title}»: {e.Message}");
            report($"No se ha podido cambiar «{Title}»: {e.Message}");
            return false;
        }
        finally
        {
            // El interruptor muestra siempre lo que hay de verdad en Windows.
            await RefreshAsync();
            IsWorking = false;
        }
    }

    /// <summary>Cambia varios y cuenta los que han quedado de verdad como se pedía. Los que necesitan permisos se dejan para el final, en una sola pregunta.</summary>
    public static async Task<string> SetAllAsync(IReadOnlyList<TweakItem> items, bool value)
    {
        var (open, locked) = (items.Where(i => !i.ShowAdminTag).ToList(), items.Count(i => i.ShowAdminTag));
        var done = 0;
        foreach (var item in open)
            if (await item.SetAsync(value)) done++;
        var text = $"{Format.Count(done, "ajuste", "ajustes")} {(value ? "activado" : "desactivado")}{(done == 1 ? "" : "s")} y comprobado{(done == 1 ? "" : "s")}.";
        if (done < open.Count) text += $" {open.Count - done} sin cambiar: el motivo está en Ajustes, en el registro de cambios.";
        if (locked == 0) return text;
        await Permissions.OfferAsync($"{(value ? "Activar" : "Desactivar")} {(locked == 1 ? "el ajuste que falta" : $"los {locked} ajustes que faltan")}");
        return $"{text} {Format.Count(locked, "necesita", "necesitan")} permisos de administrador.";
    }
}
