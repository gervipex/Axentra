using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public sealed record KeyChoice(string Name, ushort? Target);

public partial class KeyItem(KeyInfo key, Action<KeyItem, KeyChoice> changed) : ObservableObject
{
    private bool _loading;
    public KeyInfo Key { get; } = key;
    public string Name => Key.Name;
    public bool CanChange => Shell.IsAdmin;

    // Una tecla no se ofrece como destino de sí misma ni se cruza con otra de la lista.
    public IReadOnlyList<KeyChoice> Choices { get; } =
        [new("Normal", null), .. KeyMapService.Targets.Select(t => new KeyChoice(t.Name, t.Code))];

    [ObservableProperty] public partial KeyChoice? Choice { get; set; }

    public void Load(IReadOnlyDictionary<ushort, ushort> map)
    {
        _loading = true;
        ushort? target = map.TryGetValue(Key.Code, out var value) ? value : null;
        // Queda vacío si otro programa ha puesto un destino que aquí no se ofrece.
        Choice = Choices.FirstOrDefault(c => c.Target == target);
        _loading = false;
    }

    partial void OnChoiceChanged(KeyChoice? value)
    {
        if (!_loading && value is not null) changed(this, value);
    }
}

public partial class KeyboardViewModel : PageViewModel
{
    public override string Title => "Teclado";
    public override string Subtitle => "Cambia o desactiva teclas y quita avisos molestos.";

    private readonly KeyMapService _map = new(Services.Registry);
    public IReadOnlyList<KeyItem> Keys { get; }
    public IReadOnlyList<TweakItem> Items { get; }

    public KeyboardViewModel()
    {
        Keys = KeyMapService.Keys.Select(k => new KeyItem(k, Change)).ToList();
        Items = TweakCatalog.Keyboard.Select(t => new TweakItem(t, s => Status = s)).ToList();
    }

    public override Task ShowAsync()
    {
        foreach (var item in Items) item.Refresh();
        LoadKeys();
        return Task.CompletedTask;
    }

    private void LoadKeys()
    {
        var map = _map.Read();
        foreach (var key in Keys) key.Load(map);
    }

    private void Change(KeyItem item, KeyChoice choice)
    {
        try
        {
            _map.Set(item.Key.Code, choice.Target);
            Services.Log.Write($"Tecla {item.Name}: {choice.Name}");
            Status = $"{item.Name}: {choice.Name}. Reinicia el PC para que se note.";
        }
        catch (Exception e)
        {
            Status = $"No se ha podido cambiar {item.Name}: {e.Message}";
            Avalonia.Threading.Dispatcher.UIThread.Post(LoadKeys);
        }
    }

    [RelayCommand]
    private void ResetKeys()
    {
        if (!IsAdmin) { Status = "Reinicia Axentra con permisos para cambiar teclas."; return; }
        foreach (var key in Keys) _map.Set(key.Key.Code, null);
        LoadKeys();
        Services.Log.Write("Teclas restablecidas");
        Status = "Las teclas vuelven a ser las normales cuando reinicies el PC.";
    }
}
