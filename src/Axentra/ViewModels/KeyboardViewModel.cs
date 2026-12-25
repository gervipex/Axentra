using System.Collections.ObjectModel;
using Avalonia.Media;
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

public sealed record ActionOption(string Name, KeyAction Action)
{
    public Geometry Icon { get; } = Geometry.Parse(Icons.ForAction(Action.Id));

    public static ActionOption For(KeyAction action, string original) => new(action switch
    {
        { Id: KeyAction.Original } => original,
        { Id: KeyAction.OpenApp, Path: { } path } => "Abrir " + Launcher.FromPath(path).Name,
        _ => KeyActions.Find(action.Id).Name,
    }, action);
}

/// <summary>Una tecla y la acción elegida para ella.</summary>
public partial class ActionKey : ObservableObject
{
    private readonly Func<ActionKey, KeyAction, Task> _changed;
    private readonly string _original;
    private bool _loading;
    public int Key { get; }
    public string Name { get; }
    public bool CanRemove { get; }
    public ObservableCollection<ActionOption> Options { get; } = [];
    /// <summary>Lo que se sabe de la tecla en este teclado; vacío si no se ha reconocido.</summary>
    public string Note { get; }
    public bool HasNote => Note.Length > 0;
    [ObservableProperty] public partial ActionOption? Selected { get; set; }

    public ActionKey(int key, string name, bool canRemove, KeyAction action, Func<ActionKey, KeyAction, Task> changed, KeyReading? reading = null)
    {
        var own = reading?.OwnKey;
        (Key, Name, CanRemove, _changed) = (key, name, canRemove, changed);
        _original = own is null ? $"Tecla original ({name})" : $"Lo de siempre ({KeySetupViewModel.NameOf(reading!.Plain)})";
        Note = reading switch
        {
            null => "",
            { Arrives: false } => $"No llegó a Windows como {name}. Elige qué quieres que haga; si no responde, pulsa «Repetir» arriba.",
            { Plain: KeyAction.Original, Icon: KeyAction.Original } => "",
            { OwnKey: not null } => "Si otra tecla o la rueda hacen lo mismo, también cambian.",
            { Plain: KeyAction.Original } => $"Dibujo: {KeySetupViewModel.NameOf(reading.Icon)}",
            { Plain: KeyReading.Silent } => $"Sola no llega a Windows. Esto es para Fn + {name}.",
            _ => $"Sola ya hace: {KeySetupViewModel.NameOf(reading.Plain)}. Esto es para Fn + {name}.",
        };
        foreach (var info in KeyActions.All) Options.Add(ActionOption.For(new(info.Id), _original));
        Show(action);
    }

    public void Show(KeyAction action)
    {
        _loading = true;
        for (var i = Options.Count - 1; i >= 0; i--) if (Options[i].Action.Path is not null) Options.RemoveAt(i);
        // La app elegida se enseña encima de «Abrir una app…», que sirve para cambiarla.
        if (action.Path is not null) Options.Insert(Options.Count - 1, ActionOption.For(action, _original));
        Selected = Options.FirstOrDefault(o => o.Action == action) ?? Options[0];
        _loading = false;
    }

    partial void OnSelectedChanged(ActionOption? value)
    {
        if (!_loading && value is not null) _ = _changed(this, value.Action);
    }
}

public partial class KeyboardViewModel : PageViewModel
{
    public override string Title => "Teclado";
    public override string Subtitle => "Decide qué hace cada tecla de función y abre apps con las teclas que no uses.";

    private readonly KeyMapService _map = new(Services.Registry);
    public IReadOnlyList<KeyItem> Keys { get; }
    public IReadOnlyList<TweakItem> Items { get; }

    public KeyboardViewModel()
    {
        Keys = KeyMapService.Keys.Select(k => new KeyItem(k, Change)).ToList();
        Items = TweakCatalog.Keyboard.Select(t => new TweakItem(t, s => Status = s)).ToList();
        Setup = new(s => Status = s, Learn);
    }

    private bool _loading;
    private ComputerInfo _computer = new(false, "");
    public KeySetupViewModel Setup { get; }
    [ObservableProperty] public partial string DeviceText { get; set; } = "Tu teclado";
    [ObservableProperty] public partial string SetupText { get; set; } = "";
    [ObservableProperty] public partial string SetupAction { get; set; } = "";
    public ObservableCollection<ActionKey> Functions { get; } = [];
    public ObservableCollection<ActionKey> Others { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RemapText))] public partial bool IsRemapping { get; set; }
    [ObservableProperty] public partial bool ActionsFirst { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AddText))] public partial bool IsWaitingForKey { get; set; }
    [ObservableProperty] public partial bool HasNoOthers { get; set; }
    public string RemapText => IsRemapping ? "Activado. Sigue funcionando al cerrar Axentra." : "Desactivado: las teclas hacen lo de siempre. Puedes preparar tus cambios antes de activarlo.";
    public string AddText => IsWaitingForKey ? "Pulsa la tecla… (Esc cancela)" : "Añadir tecla…";
    private CancellationTokenSource? _capture;

    private void LoadActions()
    {
        var settings = SharedFile.Load<KeySettings>(Services.KeysFile);
        // Si no llegó ninguna, el reconocimiento no salió: es como no haberlo hecho.
        if (settings.Readings.Values.All(r => r is { Plain: KeyReading.Silent, WithFn: null or KeyReading.Silent })) settings.Readings.Clear();
        _loading = true;
        (IsRemapping, ActionsFirst) = (settings.Enabled, settings.ActionsFirst);
        _loading = false;
        Functions.Clear();
        for (var key = KeySettings.F1; key <= KeySettings.F12; key++)
        {
            Functions.Add(new(key, $"F{key - KeySettings.F1 + 1}", false, settings.FunctionOf(key), SetActionAsync, settings.Readings.GetValueOrDefault(key)));
        }
        var inFunctions = settings.Readings.Values.Select(r => r.OwnKey).ToHashSet();
        Others.Clear();
        foreach (var (key, action) in settings.Others.Where(o => !inFunctions.Contains(o.Key)))
            Others.Add(new(key, settings.Names.GetValueOrDefault(key) ?? $"Tecla {key}", true, action, SetActionAsync));
        HasNoOthers = Others.Count == 0;
        var known = settings.Readings.Count > 0;
        // La mitad o más: no son teclas sueltas, es el modo en el que está el teclado.
        var wrongMode = settings.Readings.Values.Count(r => r.Plain is not (KeyAction.Original or KeyReading.Silent) && r.WithFn != KeyAction.Original) >= 6;
        SetupText = wrongMode ? "Casi ninguna tecla F llega a Windows como F1 a F12. Si tu teclado tiene modo Windows (en algunos, mantener Fn + W), ponlo y pulsa Repetir."
            : known ? "Axentra ya conoce sus teclas F. Repítelo si cambias de teclado." : "Pulsa tus teclas F una vez y Axentra aprende cuáles son y qué dibujo tienen.";
        SetupAction = known ? "Repetir" : "Reconocer teclas";
    }

    [RelayCommand] private void StartSetup() => Setup.Open(_computer);

    private void Learn(IReadOnlyDictionary<int, KeyReading> readings, bool use)
    {
        Save(s => s.Learn(readings));
        Services.Log.Write("Teclas F del teclado reconocidas");
        LoadActions();
        if (use && !IsRemapping) IsRemapping = true;
        else Status = use ? "Guardado. Ya puedes probar las teclas." : "Guardado. Activa el interruptor cuando quieras usarlo.";
    }

    private async Task ReadDevices()
    {
        IReadOnlyList<string> keyboards;
        (_computer, keyboards) = await Task.Run(() => (ComputerInfo.Read(Services.Registry), ConnectedKeyboards.External()));
        var parts = new List<string> { $"{(_computer.IsLaptop ? "Portátil" : "PC de escritorio")} {_computer.Brand}".Trim() };
        if (keyboards.Count > 0) parts.Add("conectado: " + string.Join(", ", keyboards));
        DeviceText = string.Join("  ·  ", parts);
    }

    private static KeySettings Save(Action<KeySettings> change) => SharedFile.Change(Services.KeysFile, change);

    private async Task SetActionAsync(ActionKey key, KeyAction action)
    {
        if (action is { Id: KeyAction.OpenApp, Path: null })
        {
            var files = await LauncherViewModel.Storage.OpenFilePickerAsync(new() { Title = $"¿Qué abre la tecla {key.Name}?" });
            if (files.Count == 0 || Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is not { } path)
            {
                var saved = SharedFile.Load<KeySettings>(Services.KeysFile);
                key.Show(key.CanRemove ? saved.Others.GetValueOrDefault(key.Key) ?? KeyAction.Keep : saved.FunctionOf(key.Key));
                return;
            }
            action = action with { Path = path };
            // El desplegable no admite cambiar de opción mientras avisa de la anterior.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => key.Show(action));
        }
        try
        {
            var saved = Save(s => { if (key.CanRemove) s.Others[key.Key] = action; else s.SetFunction(key.Key, action); });
            // Dos teclas F pueden mandar lo mismo.
            foreach (var other in Functions.Where(f => f != key)) other.Show(saved.FunctionOf(other.Key));
            Status = IsRemapping ? $"{key.Name} ya funciona así." : $"{key.Name} guardada. Activa el interruptor de arriba para usarla.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = $"No se ha podido guardar: {e.Message}"; }
    }

    partial void OnIsRemappingChanged(bool value)
    {
        if (_loading) return;
        _ = RunAsync(value ? "Activando…" : "Desactivando…", async () =>
        {
            Save(s => s.Enabled = value);
            try { await DockControl.ApplyAsync(); }
            finally { LoadActions(); }
            Services.Log.Write(value ? "Teclas de función activadas" : "Teclas de función desactivadas");
            Status = value ? "Listo. Ya puedes probar las teclas." : "Las teclas vuelven a hacer lo de siempre.";
        });
    }

    [RelayCommand]
    private void SetMode(string mode)
    {
        ActionsFirst = mode == "acciones";
        Save(s => s.ActionsFirst = ActionsFirst);
    }

    [RelayCommand]
    private async Task AddKey()
    {
        if (IsWaitingForKey) { _capture?.Cancel(); return; }
        IsWaitingForKey = true;
        try
        {
            using (var capture = _capture = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            {
                if (await KeyHook.CaptureAsync(capture.Token) is not { } pressed) { Status = "No se ha recibido ninguna tecla. Algunas teclas de marca no llegan a Windows y no se pueden cambiar."; return; }
                var name = pressed.Name.Length > 0 ? pressed.Name : $"Tecla {pressed.Key}";
                if (!KeySettings.CanAdd(pressed.Key)) { Status = $"«{name}» no se puede cambiar aquí: hace falta para escribir o moverse, o ya está en la lista de arriba."; return; }
                Save(s => { s.Names[pressed.Key] = name; s.Others.TryAdd(pressed.Key, KeyAction.Keep); });
                LoadActions();
                Status = $"«{name}» añadida. Elige qué quieres que haga.";
            }
        }
        catch (InvalidOperationException e) { Status = e.Message; }
        finally { (_capture, IsWaitingForKey) = (null, false); }
    }

    [RelayCommand]
    private void RemoveKey(ActionKey key)
    {
        Save(s => { s.Others.Remove(key.Key); s.Names.Remove(key.Key); });
        LoadActions();
    }

    [RelayCommand]
    private void ResetFunctions()
    {
        Save(s => s.ResetFunctions());
        LoadActions();
        Status = "F1 a F12 vuelven a su acción de partida.";
    }

    public IReadOnlyList<KeyTemplate> Templates { get; } = KeyTemplates.All.Where(t => t.Icons.Length > 0).ToList();

    [RelayCommand]
    private void UseTemplate(KeyTemplate template)
    {
        Save(s => s.Use(template));
        LoadActions();
        Status = IsRemapping ? $"Puestos los dibujos de «{template.Name}»." : $"Puestos los dibujos de «{template.Name}». Activa el interruptor de arriba para usarlos.";
    }

    public override void Hide()
    {
        _capture?.Cancel();
        Setup.Close();
    }

    public override async Task ShowAsync()
    {
        LoadActions();
        LoadKeys();
        await ReadDevices();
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
    private void ResetKeys()
    {
        if (!IsAdmin) { Status = "Reinicia Axentra con permisos para cambiar teclas."; return; }
        foreach (var key in Keys) _map.Set(key.Key.Code, null);
        LoadKeys();
        Services.Log.Write("Teclas restablecidas");
        Status = "Las teclas vuelven a ser las normales cuando reinicies el PC.";
    }
}
