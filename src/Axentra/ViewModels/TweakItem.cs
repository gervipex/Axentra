using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Axentra.ViewModels;

public partial class TweakItem : ObservableObject
{
    private readonly Tweak _tweak;
    private readonly Action<string> _report;
    private bool _loading;

    public TweakItem(Tweak tweak, Action<string> report)
    {
        (_tweak, _report) = (tweak, report);
        Refresh();
    }

    public string Title => _tweak.Title;
    public string Description => _tweak.Description;
    public bool CanChange => !_tweak.NeedsAdmin || Shell.IsAdmin;
    public bool ShowAdminTag => !CanChange;

    [ObservableProperty] public partial bool IsOn { get; set; }

    public void Refresh()
    {
        _loading = true;
        IsOn = Services.Tweaks.IsApplied(_tweak);
        _loading = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (_loading) return;
        try
        {
            if (value) Services.Tweaks.Apply(_tweak);
            else Services.Tweaks.Revert(_tweak);
            Services.Log.Write($"{(value ? "Activado" : "Desactivado")}: {Title}");
            _report(_tweak.NeedsSignOut ? "Guardado. Se notará cuando cierres sesión y vuelvas a entrar." : "Guardado.");
        }
        catch (Exception e)
        {
            Services.Log.Write($"Error en «{Title}»: {e.Message}");
            _report($"No se ha podido cambiar «{Title}»: {e.Message}");
            // El interruptor tiene que volver a mostrar lo que hay de verdad en Windows.
            Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);
        }
    }
}
