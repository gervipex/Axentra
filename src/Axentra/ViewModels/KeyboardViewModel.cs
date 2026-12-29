using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Core;
using Axentra.Dock;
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

public sealed partial class ActionTile(ActionInfo info) : ObservableObject
{
    public string Id { get; } = info.Id;
    public string Name { get; } = info.Name;
    public Geometry Icon { get; } = Geometry.Parse(Icons.ForAction(info.Id));
    [ObservableProperty] public partial bool IsActive { get; set; }
}

/// <summary>Una tecla del teclado de la pantalla. Se ilumina mientras se pulsa la de verdad.</summary>
public partial class Keycap : ObservableObject
{
    public const double Unit = 58, Gap = 5;
    public int Key { get; }
    public string Name { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; } = Unit - Gap;
    public bool CanChange { get; }
    [ObservableProperty] public partial bool IsDown { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
    /// <summary>Dibujo de lo que hace; null si hace lo de siempre.</summary>
    [ObservableProperty] public partial Geometry? Icon { get; set; }
    [ObservableProperty] public partial string Tip { get; set; } = "";

    /// <param name="under">Hueco bajo la fila de las teclas F.</param>
    public Keycap(BoardKey key, double under)
    {
        (Key, Name, X, Y, Width, CanChange) = (key.Key, key.Name, key.X * Unit, key.Row * Unit + (key.Row > 0 ? under : 0), key.Width * Unit - Gap, KeySettings.CanChange(key.Key));
        if (key.Height == KeyHeight.Tall) Height += Unit;
        if (key.Height is KeyHeight.Full or KeyHeight.Tall) return;
        const double half = (Unit - Gap - 2) / 2;
        if (key.Height == KeyHeight.Lower) Y += half + 2;
        Height = half;
    }

    /// <summary>Una tecla que no está en el dibujo, como las de música.</summary>
    public Keycap(int key, string name) => (Key, Name, CanChange) = (key, name, true);
}

public partial class KeyboardViewModel : PageViewModel
{
    public override string Title => "Teclado";
    public override string Subtitle => "Toca una tecla y elige qué quieres que haga.";

    private const string Invitation = "Pulsa la tecla que quieras cambiar, o tócala aquí";
    private readonly KeyMapService _map = new(Services.Registry);
    private Dictionary<int, Keycap> _byKey = [];
    private string _board = "";
    private readonly ComputerInfo _computer = ComputerInfo.Read(Services.Registry);
    private readonly HashSet<int> _held = [], _blocked = []; // del hilo del teclado
    private KeySettings _settings = new();
    private KeyHook? _hook;
    private DispatcherTimer? _watch;
    private string _mark = "";
    private IReadOnlyList<ConnectedKeyboard> _external = [];
    // Lo que Windows da como teclado y no lo es.
    private IReadOnlyList<ConnectedKeyboard> _others = [];

    public IReadOnlyList<KeyItem> Keys { get; }
    public IReadOnlyList<TweakItem> Items { get; }
    [ObservableProperty] public partial IReadOnlyList<Keycap> Caps { get; set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WidestBoard))] public partial double BoardWidth { get; set; }
    [ObservableProperty] public partial double BoardHeight { get; set; }
    /// <summary>Las teclas no crecen más en un teclado pequeño que en uno grande.</summary>
    public double WidestBoard => BoardWidth * 1.19;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSeveral))] public partial IReadOnlyList<ConnectedKeyboard> Keyboards { get; set; } = [];
    [ObservableProperty] public partial ConnectedKeyboard? Keyboard { get; set; }
    public bool HasSeveral => Keyboards.Count > 1;
    public IReadOnlyList<KeyboardShape> Shapes => Board.Shapes;
    [ObservableProperty] public partial KeyboardShape? Shape { get; set; }
    /// <summary>El del portátil ya se sabe cómo es.</summary>
    [ObservableProperty] public partial bool CanChooseShape { get; set; }
    [ObservableProperty] public partial string ShapeText { get; set; } = "";
    /// <summary>El que se ve es un aparato externo, y se puede decir que no es un teclado.</summary>
    [ObservableProperty] public partial bool CanDeny { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOthers))] public partial string OthersText { get; set; } = "";
    public bool HasOthers => OthersText.Length > 0;
    /// <summary>Las cambiadas que no salen en el dibujo.</summary>
    public ObservableCollection<Keycap> Extra { get; } = [];
    public IReadOnlyList<ActionTile> Actions { get; }
    /// <summary>Los dibujos de fábrica del teclado de este equipo; los de otros no se enseñan.</summary>
    public KeyTemplate? Template { get; }
    public string TemplateText => Template is null ? "Deja las teclas como venían."
        : _computer.IsAsusLaptop ? "Detectado: portátil ASUS. Pon lo que llevan dibujado sus teclas y después cambia la que quieras."
        : "Pon brillo, música y volumen en F1 a F12 y después cambia la que quieras.";

    [ObservableProperty] public partial string DeviceText { get; set; } = "Tu teclado";
    [ObservableProperty] public partial string Guide { get; set; } = Invitation;
    [ObservableProperty] public partial string GuideDetail { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection))] public partial Keycap? Selected { get; set; }
    public bool HasSelection => Selected is not null;
    [ObservableProperty] public partial bool HasExtra { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText), nameof(ToggleText))] public partial bool IsRemapping { get; set; }
    [ObservableProperty] public partial bool ActionsFirst { get; set; }
    public string StateText => IsRemapping ? "Activado: tus teclas hacen lo que ves en el dibujo, también con Axentra cerrado." : "Desactivado: las teclas hacen lo de siempre. Se activa al cambiar la primera.";
    public string ToggleText => IsRemapping ? "Desactivar" : "Activar";

    public KeyboardViewModel()
    {
        Template = KeyTemplates.For(_computer);
        Keys = KeyMapService.Keys.Select(k => new KeyItem(k, Change)).ToList();
        Items = TweakCatalog.Keyboard.Select(t => new TweakItem(t, s => Status = s)).ToList();
        // Primero lo que no depende de Windows; el resto sigue el orden de la lista de acciones.
        string[] first = [KeyAction.Original, KeyAction.None, KeyAction.OpenApp, KeyAction.Launcher];
        Actions = KeyActions.All.Where(a => a.Id != "myasus" || _computer.Brand == "ASUS").OrderBy(a => Array.IndexOf(first, a.Id) is var i and >= 0 ? i : first.Length).Select(a => new ActionTile(a)).ToList();
    }

    private void Draw(Board board)
    {
        if (board.Id == _board) return;
        double under = board.HasFunctions ? 10 : 0;
        (_board, BoardWidth, BoardHeight) = (board.Id, board.Columns * Keycap.Unit - Keycap.Gap + 2, board.Rows * Keycap.Unit - Keycap.Gap + under);
        var caps = board.Keys.Select(k => new Keycap(k, under)).ToList();
        _byKey = caps.Where(c => c.Key != 0).DistinctBy(c => c.Key).ToDictionary(c => c.Key);
        Caps = caps;
        if (Selected is { } now) Selected = _byKey.GetValueOrDefault(now.Key) ?? new(now.Key, now.Name);
    }

    private void LoadActions()
    {
        _settings = SharedFile.Load<KeySettings>(Services.KeysFile);
        (IsRemapping, ActionsFirst) = (_settings.Enabled, _settings.ActionsFirst);
        ShowKeyboard();
        if (_settings.Fit(_computer) && _settings.Enabled) SharedFile.Change<KeySettings>(Services.KeysFile, s => s.Fit(_computer));
        Extra.Clear();
        // En un teclado sin fila de teclas F, salen aparte.
        foreach (var key in Enumerable.Range(KeySettings.F1, 12).Concat(_settings.Others.Keys).Where(k => !_byKey.ContainsKey(k)))
            Extra.Add(Selected?.Key == key ? Selected : new(key, _settings.Names.GetValueOrDefault(key) ?? (KeySettings.IsFunction(key) ? $"F{key - KeySettings.F1 + 1}" : $"Tecla {key}")));
        if (Selected is { } now && !_byKey.ContainsKey(now.Key) && !Extra.Contains(now)) Extra.Add(now);
        HasExtra = Extra.Count > 0;
        foreach (var cap in Caps.Concat(Extra).Where(c => c.CanChange))
        {
            var action = _settings.ActionOf(cap.Key);
            cap.Icon = action == KeyAction.Keep ? null : Geometry.Parse(Icons.ForAction(action.Id));
            cap.Tip = $"{cap.Name}: {NameOf(action)}";
        }
        ShowSelection();
    }

    private bool _isShowing;

    private void ShowKeyboard()
    {
        var keyboard = Keyboard ?? new(_settings.Keyboard ?? "", "Teclado"); // mientras se leen, el último
        var id = _settings.ShapeOf(keyboard, _computer);
        _isShowing = true;
        CanChooseShape = keyboard.Id.Length > 0 || !_computer.IsLaptop;
        CanDeny = Keyboard is { Id.Length: > 0 };
        Shape = Shapes.FirstOrDefault(s => s.Id == id);
        var board = Board.Make(id);
        ShapeText = board.HasFunctions ? "Elige el que se parece al tuyo. Axentra lo recuerda para cuando lo vuelvas a conectar."
            : "Axentra lo recuerda. En los pequeños, F1 a F12 salen con Fn y los números.";
        Draw(board);
        _isShowing = false;
    }

    partial void OnShapeChanged(KeyboardShape? value)
    {
        if (_isShowing || value is null || Keyboard is not { } keyboard) return;
        SharedFile.Change<KeySettings>(Services.KeysFile, s => (s.Shapes[keyboard.Id], s.Keyboard) = (value.Id, keyboard.Id));
        LoadActions();
        Status = $"{keyboard.Name}: {value.Name}.";
    }

    partial void OnKeyboardChanged(ConnectedKeyboard? value)
    {
        if (_isShowing || value is null) return;
        SharedFile.Change<KeySettings>(Services.KeysFile, s => s.Keyboard = value.Id);
        LoadActions();
    }

    private static string NameOf(KeyAction action) => action switch
    {
        { Id: KeyAction.OpenApp, Path: { } path } => "abrir " + Launcher.FromPath(path).Name,
        { Id: KeyAction.Original } => "lo de siempre",
        _ => KeyActions.Find(action.Id).Name,
    };

    private void ShowSelection()
    {
        foreach (var cap in Caps.Concat(Extra)) cap.IsSelected = cap == Selected;
        if (Selected is null) { (Guide, GuideDetail) = (Invitation, "Se iluminará en el dibujo. Si no se ilumina, prueba con Fn: hay teclas que el teclado usa por dentro."); return; }
        var action = _settings.ActionOf(Selected.Key);
        (Guide, GuideDetail) = ($"¿Qué quieres que haga {Selected.Name}?", $"Ahora: {NameOf(action)}. Elige otra cosa abajo y ya está.");
        foreach (var tile in Actions) tile.IsActive = tile.Id == action.Id;
    }

    [RelayCommand]
    private void Select(Keycap cap)
    {
        Selected = cap;
        if (_byKey.ContainsKey(cap.Key) || Extra.Contains(cap)) ShowSelection(); else LoadActions();
    }

    [RelayCommand]
    private async Task Choose(ActionTile tile)
    {
        if (Selected is not { } cap) return;
        var action = new KeyAction(tile.Id);
        if (tile.Id == KeyAction.OpenApp)
        {
            var files = await LauncherViewModel.Storage.OpenFilePickerAsync(new() { Title = $"¿Qué abre la tecla {cap.Name}?" });
            if (files.Count == 0 || Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is not { } path) return;
            action = action with { Path = path };
        }
        // Elegir algo para una tecla F es querer que funcione.
        await Apply(s => { s.Set(cap.Key, action, cap.Name); if (KeySettings.IsFunction(cap.Key) && action != KeyAction.Keep) s.ActionsFirst = true; }, action != KeyAction.Keep, $"{cap.Name}: {NameOf(action)}. Pruébala fuera de esta pantalla.");
    }

    [RelayCommand] private Task UseTemplate() => Template is { } own ? Apply(s => s.Use(own), true, "F1 a F12 hacen lo que ves en el dibujo. Toca cualquier tecla para cambiarla.") : Task.CompletedTask;
    [RelayCommand] private Task ResetActions() => Apply(s => (s.Functions, s.Others, s.Names) = (Enumerable.Range(KeySettings.F1, 12).ToDictionary(k => k, _ => KeyAction.Keep), [], []), false, "Todas las teclas vuelven a hacer lo de siempre.");
    [RelayCommand] private Task SetMode(string mode) => Apply(s => s.ActionsFirst = mode == "acciones", false, mode == "acciones" ? "F1 a F12 hacen lo que ves en el dibujo." : "F1 a F12 son teclas F normales.");
    [RelayCommand] private Task Toggle() => Apply(s => s.Enabled = !s.Enabled, false, IsRemapping ? "Las teclas vuelven a hacer lo de siempre." : "Listo. Tus teclas ya hacen lo que ves en el dibujo.");

    private Task Apply(Action<KeySettings> change, bool turnOn, string done) => RunAsync("", async () =>
    {
        var before = IsRemapping;
        SharedFile.Change<KeySettings>(Services.KeysFile, s => { s.Fit(_computer); change(s); s.Enabled |= turnOn; });
        LoadActions();
        if (before != IsRemapping)
        {
            Services.Log.Write(IsRemapping ? "Teclas activadas" : "Teclas desactivadas");
            await DockControl.ApplyAsync();
            // Windows avisa primero al último que escucha, y tiene que ser esta pantalla.
            if (_hook is not null) { await Task.Delay(500); Listen(); }
        }
        else if (IsRemapping) await DockControl.ApplyAsync();
        Status = done;
    });

    private void Listen()
    {
        StopListening();
        try { _hook = new KeyHook(OnKey); }
        catch (InvalidOperationException e) { Status = e.Message; }
    }

    private void StopListening()
    {
        _hook?.Dispose();
        _hook = null;
        _held.Clear();
        _blocked.Clear();
        foreach (var cap in Caps) cap.IsDown = false;
    }

    // En el hilo del teclado. Solo mira las teclas con esta pantalla delante, y no guarda ninguna.
    private bool OnKey(int key, bool down, string name)
    {
        const int leftWin = 0x5B, rightWin = 0x5C, firstMedia = 0xA6, lastMedia = 0xB7;
        if (!down)
        {
            _held.Remove(key);
            Dispatcher.UIThread.Post(() => Light(key, false));
            return _blocked.Remove(key);
        }
        if (!KeyHook.OwnWindowIsActive) { _held.Clear(); return false; }
        var with = _held.Select(k => k switch { 0xA0 or 0xA1 => 0x10, 0xA2 or 0xA3 => 0x11, 0xA4 or 0xA5 => 0x12, rightWin => leftWin, _ => k }).Where(k => k is 0x10 or 0x11 or 0x12 or leftWin).ToHashSet();
        var first = _held.Add(key);
        Dispatcher.UIThread.Post(() =>
        {
            Light(key, true);
            if (!first) return;
            if (with.Count == 0 && KeySettings.CanChange(key))
                Select(_byKey.GetValueOrDefault(key) ?? Extra.FirstOrDefault(c => c.Key == key) ?? new(key, KeyActions.Identify(key, with) is { } own ? KeyActions.Find(own).Name : name.Length > 0 ? name : $"Tecla {key}"));
            else if (with.Contains(leftWin) && KeyActions.Identify(key, with) is { } action)
                (Guide, GuideDetail) = ($"Tu teclado ha mandado «{KeyActions.Find(action).Name}»", "Es una combinación, no una tecla suelta. Para cambiar esa tecla prueba a pulsarla con Fn.");
        });
        // Aquí se eligen, no se usan: si no, cambiaría el volumen o se abriría algo.
        if (with.Count > 0 || !KeySettings.IsFunction(key) && key is < firstMedia or > lastMedia) return false;
        _blocked.Add(key);
        return true;
    }

    private void Light(int key, bool on)
    {
        if (_byKey.GetValueOrDefault(key) is { } cap) cap.IsDown = on;
    }

    private async Task ReadDevices(bool tell = false)
    {
        var (computer, before) = (_computer, _external);
        (_mark, var found) = await Task.Run(() => (ConnectedKeyboards.Mark(), ConnectedKeyboards.External()));
        var said = SharedFile.Load<KeySettings>(Services.KeysFile);
        (_external, _others) = (found.Where(said.Counts).ToList(), found.Where(k => !said.Counts(k)).ToList());
        OthersText = _others.Count == 0 ? "" : $"No {(_others.Count == 1 ? "sale" : "salen")} como teclado: {string.Join(", ", ConnectedKeyboards.Grouped(_others.Select(k => k.Name)))}.";
        var parts = new List<string> { $"{(computer.IsLaptop ? "Portátil" : "PC de escritorio")} {computer.Brand}".Trim() };
        if (_external.Count > 0) parts.Add("conectado: " + string.Join(", ", ConnectedKeyboards.Grouped(_external.Select(k => k.Name))));
        else if (!computer.IsLaptop) parts.Add("sin teclado USB ni Bluetooth");
        DeviceText = string.Join("  ·  ", parts);
        var old = Keyboards;
        IReadOnlyList<ConnectedKeyboard> all = computer.IsLaptop ? [new("", "El del portátil"), .. _external] : _external.Count > 0 ? _external : [new("", "Teclado")];
        var shown = ConnectedKeyboards.Pick(all, tell ? old : [], _settings);
        // Al cambiar la lista, el desplegable suelta lo que tenía.
        _isShowing = true;
        (Keyboards, Keyboard) = (all, shown);
        _isShowing = false;
        LoadActions();
        if (!tell || ConnectedKeyboards.Change([.. before.Select(k => k.Name)], [.. _external.Select(k => k.Name)]) is not { Length: > 0 } change) return;
        var isNew = shown.Id.Length > 0 && before.All(k => k.Id != shown.Id);
        if (isNew) SharedFile.Change<KeySettings>(Services.KeysFile, s => s.Keyboard = shown.Id);
        Status = isNew && !_settings.Shapes.ContainsKey(shown.Id) && Board.Guess(shown.Name) is null ? change + ". Elige su forma y Axentra la recordará." : change;
    }

    /// <summary>Un ratón o su receptor: deja de salir, también la próxima vez que se conecte.</summary>
    [RelayCommand]
    private async Task Deny()
    {
        if (Keyboard is not { Id.Length: > 0 } wrong) return;
        SharedFile.Change<KeySettings>(Services.KeysFile, s =>
        {
            s.IsKeyboard[wrong.Id] = false;
            if (s.Keyboard == wrong.Id) s.Keyboard = null;
        });
        await ReadDevices();
        Status = $"{wrong.Name} ya no sale como teclado.";
    }

    /// <summary>Por si alguno de los quitados sí era un teclado.</summary>
    [RelayCommand]
    private async Task Restore()
    {
        var back = _others;
        SharedFile.Change<KeySettings>(Services.KeysFile, s => { foreach (var one in back) s.IsKeyboard[one.Id] = true; });
        await ReadDevices();
        Status = "Vuelven a salir como teclado.";
    }

    private void Watch()
    {
        _watch?.Stop();
        _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _watch.Tick += async (sender, _) =>
        {
            if (!IsSeen || sender is not DispatcherTimer timer || ConnectedKeyboards.Mark() == _mark) return;
            timer.Stop();
            // Recién enchufado, Windows todavía no sabe cómo se llama.
            await Task.Delay(700);
            if (timer != _watch) return;
            await ReadDevices(tell: true);
            if (timer == _watch) timer.Start();
        };
        _watch.Start();
    }

    public override void Hide()
    {
        _watch?.Stop();
        _watch = null;
        StopListening();
        Selected = null;
    }

    /// <summary>Los atajos de las pantallas de Axentra.</summary>
    [ObservableProperty] public partial IReadOnlyList<ShortcutItem> Shortcuts { get; set; } = [];

    public override async Task ShowAsync()
    {
        Shortcuts = ShortcutItem.All();
        LoadActions();
        LoadKeys();
        Listen();
        await ReadDevices();
        Watch();
        await Task.WhenAll(Items.Select(i => i.RefreshAsync()));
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
    private static Task GetPermissions() => Permissions.OfferAsync("Cambiar estas teclas");

    [RelayCommand]
    private async Task ResetKeys()
    {
        if (!IsAdmin) { await Permissions.OfferAsync("Restablecer las teclas"); return; }
        foreach (var key in Keys) _map.Set(key.Key.Code, null);
        LoadKeys();
        Services.Log.Write("Teclas restablecidas");
        Status = "Las teclas vuelven a ser las normales cuando reinicies el PC.";
    }
}
