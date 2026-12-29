using Avalonia.Input;
using Axentra.Core;
using Axentra.Dock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

/// <summary>Un atajo de las pantallas de Axentra. Al pulsar su botón espera las teclas nuevas.</summary>
public sealed partial class ShortcutItem : ObservableObject
{
    private readonly ShortcutInfo _info;
    private readonly bool _loaded;
    private Chord _keys;

    public ShortcutItem(ShortcutInfo info, ShortcutSettings saved)
    {
        (_info, _keys, IsOn) = (info, saved.KeysOf(info), saved.IsOn(info));
        _loaded = true;
    }

    public static IReadOnlyList<ShortcutItem> All()
    {
        var saved = SharedFile.Load<ShortcutSettings>(Services.ShortcutsFile);
        return ShortcutSettings.All.Select(i => new ShortcutItem(i, saved)).ToList();
    }

    public string Name => _info.Name;
    public string Label => $"Cambiar las teclas de {_info.Name}";
    [ObservableProperty] public partial bool IsOn { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(KeysText))] public partial bool IsWaiting { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Detail))] public partial string Problem { get; set; } = "";
    public string Detail => Problem.Length > 0 ? Problem : _info.Detail;
    public string KeysText => IsWaiting ? "Pulsa las teclas…" : _keys.Name;

    [RelayCommand] private void Change() => (IsWaiting, Problem) = (!IsWaiting, "");
    partial void OnIsOnChanged(bool value) { if (_loaded) Save(_keys); }

    /// <summary>Las teclas que se pulsan mientras espera. Escape lo deja como estaba.</summary>
    public void Press(KeyEventArgs e)
    {
        if (!IsWaiting) return;
        e.Handled = true;
        if (e.Key == Key.Escape) { IsWaiting = false; return; }
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.None) return;
        var with = e.KeyModifiers;
        IsWaiting = false;
        Save(new(CodeOf(e.Key), with.HasFlag(KeyModifiers.Control), with.HasFlag(KeyModifiers.Alt), with.HasFlag(KeyModifiers.Shift), with.HasFlag(KeyModifiers.Meta)));
    }

    // El código que usa Windows para cada tecla.
    private static int CodeOf(Key key) => key switch
    {
        >= Key.A and <= Key.Z => 'A' + (key - Key.A),
        >= Key.D0 and <= Key.D9 => '0' + (key - Key.D0),
        >= Key.F1 and <= Key.F24 => 0x70 + (key - Key.F1),
        Key.Space => 0x20, Key.Left => 0x25, Key.Up => 0x26, Key.Right => 0x27, Key.Down => 0x28, Key.PageUp => 0x21, Key.PageDown => 0x22, Key.End => 0x23, Key.Home => 0x24, Key.Insert => 0x2D, Key.Tab => 0x09, Key.Enter => 0x0D,
        _ => 0,
    };

    private async void Save(Chord keys)
    {
        try
        {
            string? problem = null;
            SharedFile.Change<ShortcutSettings>(Services.ShortcutsFile, s => problem = s.Set(_info, keys, IsOn));
            Problem = problem ?? "";
            if (problem is not null) return;
            _keys = keys;
            OnPropertyChanged(nameof(KeysText));
            if (DockControl.IsRunning) await DockControl.ApplyAsync();
            else if (IsOn) Problem = "Para usarlo tiene que estar puesto uno de los dos estilos o el lanzador.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Problem = $"No se ha podido guardar: {e.Message}"; }
    }
}
