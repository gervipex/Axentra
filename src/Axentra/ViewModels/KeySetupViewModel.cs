using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

/// <summary>Una tecla F en la fila que se va rellenando.</summary>
public partial class KeyStep(int key) : ObservableObject
{
    public int Key { get; } = key;
    public string Name { get; } = $"F{key - KeySettings.F1 + 1}";
    [ObservableProperty] public partial bool IsNow { get; set; }
    [ObservableProperty] public partial Geometry? Icon { get; set; }
    [ObservableProperty] public partial string Text { get; set; } = "";
}

public sealed record IconOption(string Id, string Name)
{
    public Geometry Icon { get; } = Geometry.Parse(Icons.ForAction(Id));
}

/// <summary>Reconoce las teclas F una a una: Windows no sabe qué dibujo tienen, así que se pulsan y se mira qué llega.</summary>
public partial class KeySetupViewModel(Action<string> report, Action<IReadOnlyDictionary<int, KeyReading>, bool> save) : ObservableObject
{
    private enum Stage { Closed, Start, Plain, WithFn, Icon, Summary }

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly SortedDictionary<int, KeyReading> _readings = [];
    private KeyReader _reader = new();
    private KeyHook? _hook;
    private volatile int _wanted; // tecla que se espera; 0 si no se espera ninguna
    private int _turn, _index;
    private string _plain = "";
    private string? _withFn;
    private long _asked;
    private int? _brightness;
    private bool _checking, _hasTimer;

    public IReadOnlyList<KeyStep> Steps { get; } = Enumerable.Range(KeySettings.F1, 12).Select(k => new KeyStep(k)).ToList();
    public IReadOnlyList<KeyTemplate> Templates => KeyTemplates.All;
    public IReadOnlyList<IconOption> IconOptions { get; } =
    [
        new(KeyAction.Original, "No tiene dibujo"), new(KeyReading.Other, "Otra cosa: modo avión, luz del teclado, cámara…"),
        .. KeyActions.All.Where(a => a.Id is not (KeyAction.Original or KeyAction.None or KeyAction.OpenApp or KeyAction.Launcher or KeyAction.LockWindowsKey)).Select(a => new IconOption(a.Id, a.Name)),
    ];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsStart), nameof(IsListening), nameof(IsChoosing), nameof(IsSummary), nameof(HasKeys))]
    private partial Stage Now { get; set; }
    public bool IsOpen => Now != Stage.Closed;
    public bool IsStart => Now == Stage.Start;
    public bool IsListening => Now is Stage.Plain or Stage.WithFn;
    public bool IsChoosing => Now == Stage.Icon;
    public bool IsSummary => Now == Stage.Summary;
    public bool HasKeys => Now > Stage.Start;

    [ObservableProperty] public partial string Prompt { get; set; } = "";
    [ObservableProperty] public partial string Hint { get; set; } = "";
    [ObservableProperty] public partial bool HasFn { get; set; } = true;
    [ObservableProperty] public partial KeyTemplate Template { get; set; } = KeyTemplates.All[0];
    [ObservableProperty] public partial IconOption? ChosenIcon { get; set; }

    public void Open(ComputerInfo computer)
    {
        Template = KeyTemplates.For(computer);
        (Prompt, Hint) = ("Vamos a reconocer tus teclas F", "Usa el teclado que quieras reconocer. Son un par de minutos y mientras tanto las teclas no hacen nada más.");
        Now = Stage.Start;
    }

    [RelayCommand]
    private void Begin()
    {
        try { _hook ??= new KeyHook(OnKey); }
        catch (InvalidOperationException e) { report(e.Message); return; }
        if (!_hasTimer) { _timer.Tick += async (_, _) => await CheckBrightness(); _hasTimer = true; }
        _reader = new();
        _readings.Clear();
        foreach (var step in Steps) (step.Icon, step.Text) = (null, "");
        Go(0, "");
    }

    [RelayCommand]
    public void Close()
    {
        _wanted = 0;
        _turn++;
        _timer.Stop();
        _hook?.Dispose();
        _hook = null;
        foreach (var step in Steps) step.IsNow = false;
        Now = Stage.Closed;
    }

    [RelayCommand] private void Back() => Go(Math.Max(0, _index - 1), "");
    [RelayCommand] private void Nothing() => Receive(KeyReading.Silent);
    [RelayCommand] private void Next() { if (ChosenIcon is { } icon) Record(icon.Id); }
    [RelayCommand] private void SaveOnly() => Finish(false);
    [RelayCommand] private void SaveAndUse() => Finish(true);

    private void Finish(bool use)
    {
        var readings = new Dictionary<int, KeyReading>(_readings);
        Close();
        save(readings, use);
    }

    private void Go(int index, string hint)
    {
        _index = index;
        for (var i = 0; i < Steps.Count; i++) Steps[i].IsNow = i == index;
        if (index < Steps.Count) { Ask(Stage.Plain, hint); return; }
        _wanted = 0;
        _timer.Stop();
        var ready = _readings.Values.Count(r => r.Suggested.Id != KeyAction.Original);
        var own = _readings.Values.Count(r => r.Plain is not (KeyAction.Original or KeyReading.Silent));
        Prompt = "Ya conozco tu teclado";
        Hint = string.Join(" ", new[]
        {
            ready == 0 ? "" : ready == 1 ? "1 tecla hará lo de su dibujo sin pulsar Fn." : $"{ready} teclas harán lo de su dibujo sin pulsar Fn.",
            own == 0 ? "" : own == 1 ? "1 ya lo hace sola y se queda igual." : $"{own} ya lo hacen solas y se quedan igual.",
            "Después puedes cambiar cualquiera en la lista.",
        }.Where(t => t.Length > 0));
        Now = Stage.Summary;
    }

    private void Ask(Stage stage, string hint)
    {
        var step = Steps[_index];
        Prompt = stage == Stage.Plain ? $"Pulsa {step.Name}{(HasFn ? " sola, sin Fn" : "")}" : $"Ahora pulsa Fn + {step.Name}";
        Hint = hint;
        Now = stage;
        (_asked, _brightness) = (Environment.TickCount64, null);
        _turn++;
        _wanted = step.Key;
        _timer.Start();
    }

    // Se ejecuta en el hilo del teclado.
    private bool OnKey(int key, bool down, string name)
    {
        var (wanted, turn) = (_wanted, _turn);
        if (down && (wanted == 0 || !KeyHook.OwnWindowIsActive)) return false;
        var (block, kind, reading) = _reader.Handle(key, down, wanted, Environment.TickCount64);
        if (kind != PressKind.Ignored)
            Dispatcher.UIThread.Post(() =>
            {
                if (turn != _turn || !IsListening) return;
                if (kind == PressKind.Cancel) Close();
                else if (kind == PressKind.WrongKey) Hint = $"Esa es otra tecla{(name.Length > 0 ? $" ({name})" : "")}. {Prompt}.";
                else Receive(reading!);
            });
        return block;
    }

    // En muchos portátiles el brillo no pasa por el teclado: se nota porque cambia la pantalla.
    private async Task CheckBrightness()
    {
        // Al empezar se espera un poco: la pantalla puede seguir cambiando por la tecla anterior.
        if (_checking || !IsListening || Environment.TickCount64 - _asked < 800) return;
        _checking = true;
        var turn = _turn;
        try
        {
            var now = await Task.Run(Brightness.Read);
            if (turn != _turn || !IsListening || now is null) return;
            if (_brightness is { } before && Math.Abs(now.Value - before) >= 4) Receive(now > before ? "subir-brillo" : "bajar-brillo");
            else _brightness = now;
        }
        finally { _checking = false; }
    }

    private void Receive(string reading)
    {
        if (Now == Stage.Plain)
        {
            (_plain, _withFn) = (reading, null);
            if (HasFn) { Ask(Stage.WithFn, reading == KeyAction.Original ? "" : $"{Steps[_index].Name} sola: {NameOf(reading)}."); return; }
        }
        else _withFn = reading;

        // Si ha llegado una acción conocida, ese es el dibujo y no hace falta preguntar.
        if (new[] { _withFn, _plain }.FirstOrDefault(r => r is not (null or KeyAction.Original or KeyReading.Silent or KeyReading.Other)) is { } seen) { Record(seen); return; }
        (_wanted, _turn) = (0, _turn + 1);
        _timer.Stop();
        var known = Template.Icons.Length > _index ? Template.Icons[_index]
            : _plain == KeyAction.Original && _withFn is null or KeyAction.Original ? KeyAction.Original : KeyReading.Other;
        ChosenIcon = IconOptions.First(o => o.Id == known);
        Prompt = $"¿Qué dibujo tiene {Steps[_index].Name}?";
        Hint = (_plain == KeyAction.Original || _withFn == KeyAction.Original) ? "Windows no sabe qué hay dibujado en la tecla. Elígelo tú."
            : "Esta tecla no llega a Windows: la controla el propio teclado y no se puede cambiar. Elige su dibujo para recordarlo.";
        Now = Stage.Icon;
    }

    private void Record(string icon)
    {
        var step = Steps[_index];
        _readings[step.Key] = new(_plain, _withFn, icon);
        step.Icon = icon == KeyAction.Original ? null : Geometry.Parse(Icons.ForAction(icon));
        step.Text = NameOf(icon);
        Go(_index + 1, $"{step.Name}: {NameOf(icon)}.");
    }

    public static string NameOf(string reading) => reading switch
    {
        KeyReading.Silent => "no llega a Windows", KeyReading.Other => "otra función del teclado", KeyAction.Original => "sin dibujo",
        _ => KeyActions.Find(reading).Name,
    };
}
