using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>El volumen, por dónde suena, con qué micrófono, la canción y lo de cada programa.</summary>
public sealed class VolumePanel : BarPanel
{
    private readonly SoundBar _level = new() { Margin = new(8, 0) };
    private readonly Border _none = Card(Text("No hay altavoces ni auriculares conectados.", "muted"), 12), _ways;
    private readonly OutputPicker _outputs = new();
    private readonly ChoiceRow _inputs = new();
    private readonly UnfoldRow _manyInputs = new("Entrada") { Margin = new(-6, 0) };
    private readonly StackPanel _out, _in;
    private readonly MusicCard _music = new();
    private readonly AppVolumeList _apps = new();
    private readonly Border _mixer;
    private readonly Func<bool>? _songIsInBar;
    private IReadOnlyList<AudioOutput> _microphones = [];
    private int _turn;

    /// <param name="songIsInBar">La canción ya está a la vista en la barra: aquí no se repite.</param>
    /// <param name="showsApps">Se abre con el volumen de cada programa desplegado.</param>
    public VolumePanel(Func<bool>? songIsInBar = null, bool showsApps = false) : base("Volumen", 330, TimeSpan.FromSeconds(1))
    {
        _songIsInBar = songIsInBar;
        _out = new() { Spacing = 6, Children = { Small("Salida"), _outputs } };
        _in = new() { Spacing = 6, Children = { Small("Entrada"), _inputs } };
        _ways = Card(new StackPanel { Spacing = 10, Children = { _out, _in, _manyInputs } }, 12);
        var quiet = Text("Ahora no suena ningún programa.", "muted");
        _apps.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) quiet.IsVisible = !_apps.IsVisible; };
        _mixer = Card(new Panel { Children = { quiet, _apps } }, 12);
        _mixer.IsVisible = showsApps;
        var open = LineButton(new FineText { Text = "Volumen de cada programa…", FontWeight = FontWeight.Medium }, "Volumen de cada programa");
        open.Click += (_, _) => { _mixer.IsVisible = !_mixer.IsVisible; Refresh(); };
        Body.Margin = new(Around);
        Body.Children.AddRange([Head("Sonido"), _level, _none, _ways, _music, new StackPanel { Spacing = 6, Children = { open, _mixer, SettingsLink("Ajustes de sonido", "ms-settings:sound") } }]);
        _level.Moved += Volume.Set;
        _level.MutePressed += () =>
        {
            if (Volume.Read() is { } now) Volume.Mute(!now.Muted);
            Refresh();
        };
        _inputs.Chosen += UseInput;
        _manyInputs.Chosen += UseInput;
    }

    private async void UseInput(int index)
    {
        var chosen = _microphones[index];
        if (!await Task.Run(() => Volume.Use(chosen))) Desktop.OpenSettings("ms-settings:sound");
        ReadInputs();
    }

    private async void ReadInputs()
    {
        _microphones = await Task.Run(Volume.Inputs);
        const int few = 2;
        var (names, current) = (AudioOutput.ShortNames([.. _microphones.Select(i => i.Name)]), _microphones.ToList().FindIndex(i => i.IsCurrent));
        _inputs.Show(names.Count <= few ? names : [], current, [.. _microphones.Select(i => i.Name)]);
        _in.IsVisible = _inputs.IsVisible;
        // Con uno solo se dice cuál es; con muchos se despliegan.
        _manyInputs.Show(names.Count is 1 or > few ? names : [], current);
        ShowWays();
    }

    private void ShowWays()
    {
        _out.IsVisible = _outputs.IsVisible;
        _ways.IsVisible = _out.IsVisible || _in.IsVisible || _manyInputs.IsVisible;
    }

    protected override void Refresh()
    {
        if (_turn++ % 4 == 0) ReadInputs();
        var now = Volume.Read();
        _outputs.Refresh();
        ShowWays();
        if (_songIsInBar?.Invoke() == true) _music.IsVisible = false;
        else _music.Refresh();
        if (_mixer.IsVisible) _apps.Refresh();
        (_level.IsVisible, _none.IsVisible) = (now is not null, now is null);
        if (now is { } read) _level.Show(read.Percent, read.Muted);
    }
}

public sealed class BatteryPanel : BarPanel
{
    private readonly TextBlock _percent = Text("", "strong"), _detail = Small("");
    private readonly ShareLine _bar = new() { Height = 6 };
    private readonly Border _bright, _saverCard;
    private readonly Slider _level = new() { Minimum = 0, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true };
    private readonly ToggleSwitch _saver = new();
    private bool _reading, _busy;

    public BatteryPanel() : base("Batería", 300, TimeSpan.FromSeconds(5))
    {
        AutomationProperties.SetName(_level, "Brillo");
        AutomationProperties.SetName(_saver, "Ahorro de energía");
        _bright = Card(new StackPanel { Spacing = 2, Children = { Small("Brillo de la pantalla"), _level } }, 12);
        _saverCard = Card(Row(Text("Ahorro de energía"), _saver), 12);
        Body.Margin = new(Around);
        Body.Children.AddRange([Head("Batería", _percent), Card(new StackPanel { Spacing = 8, Children = { _bar, _detail } }, 12), _saverCard, _bright, SettingsLink("Ajustes de energía", "ms-settings:powersleep")]);
        _level.ValueChanged += (_, e) => { if (!_reading) Brightness.Set((int)e.NewValue); };
        _saver.IsCheckedChanged += (_, _) => { if (!_reading) TurnSaver(_saver.IsChecked == true); };
    }

    private async void TurnSaver(bool on)
    {
        if (_busy) return;
        _busy = true;
        // Enchufado, Windows solo deja encenderlo desde su página.
        var done = Desktop.Battery() is { Charging: false } && await Task.Run(() => ControlPanel.SetSaver(on));
        _busy = false;
        if (!done) Desktop.OpenSettings("ms-settings:powersleep");
        Refresh();
    }

    protected override void Refresh()
    {
        var battery = Desktop.Battery();
        _bar.IsVisible = _saverCard.IsVisible = battery is not null;
        _bar.Percent = battery?.Percent ?? 0;
        _percent.Text = battery is { } b ? $"{b.Percent} %" : "";
        _detail.Text = battery switch
        {
            null => "Este PC no tiene batería.",
            { Percent: 100, Charging: true } => "Cargada y enchufada.",
            { Charging: true } => "Enchufada.",
            _ => Desktop.BatteryLeft() is { } left ? $"Con batería. Quedan unas {(int)left.TotalHours} h {left.Minutes} min." : "Con batería.",
        };
        var brightness = Brightness.Read();
        _bright.IsVisible = brightness is not null;
        _reading = true;
        if (brightness is { } level && Math.Abs(_level.Value - level) > 5) _level.Value = level;
        if (!_busy) _saver.IsChecked = EnergySaver.IsOn;
        _reading = false;
    }
}

public sealed class CalendarPanel : BarPanel
{
    private readonly TextBlock _time = Text("", "figure"), _date = Small("");
    private readonly MonthGrid _month = new(canMove: true);
    private readonly bool _hours24;

    public CalendarPanel(bool hours24) : base("Calendario", 320, TimeSpan.FromSeconds(1))
    {
        _hours24 = hours24;
        _date.TextAlignment = TextAlignment.Right;
        var head = Row(_time, _date);
        head.Margin = new(8, 0);
        var reminders = new StackPanel { Spacing = 6, Children = { Text("Recordatorios", "strong"), new ScrollViewer { MaxHeight = 220, Content = new ReminderList(hours24) } } };
        Body.Margin = new(Around);
        Body.Children.AddRange([head, Card(_month, 8), Card(reminders, 12)]);
    }

    protected override void Refresh()
    {
        // «p. m.» más pequeño: con una fecha larga al lado no cabría.
        var time = Format.Time(DateTime.Now, _hours24).Split('\u00a0', 2);
        _time.Inlines = [new Run(time[0])];
        if (time.Length > 1) _time.Inlines.Add(new Run('\u00a0' + time[1]) { FontSize = 15 });
        var date = DateTime.Now.ToString("dddd\nd 'de' MMMM");
        _date.Text = char.ToUpper(date[0]) + date[1..];
        _month.Update();
    }
}

/// <summary>El cable y las redes wifi que hay cerca.</summary>
public sealed class WifiPanel : BarPanel
{
    private readonly Wifi? _wifi = Wifi.Open();
    private readonly ToggleSwitch _on = new();
    private readonly TextBlock _message = Text("", "muted");
    private readonly Border _messageCard, _cable = Card(new Panel(), 4), _networks;
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly Button _location;
    private IReadOnlyList<WifiNetwork> _shown = [];
    private string? _asking;
    private (string Name, long Speed)? _plugged;
    private string _speed = "";
    private bool _reading, _busy;
    private DateTime _messageUntil;

    public WifiPanel() : base("Red", 320, TimeSpan.FromSeconds(3))
    {
        Avalonia.Automation.AutomationProperties.SetName(_on, "Wifi");
        _location = SettingsLink("Dar permiso de ubicación", "ms-settings:privacy-location");
        (_messageCard, _networks) = (Card(_message, 12), Card(new ScrollViewer { MaxHeight = 330, Content = _list }, 4));
        (_cable.IsVisible, _networks.IsVisible, _on.IsVisible) = (false, false, _wifi is not null);
        Body.Margin = new(Around);
        Body.Children.AddRange([Head(_wifi is null ? "Red" : "Wi-Fi", _on), _cable, _messageCard, _location, _networks, SettingsLink("Red e Internet", "ms-settings:network")]);
        _on.IsCheckedChanged += (_, _) =>
        {
            if (!_reading) Try(() => _wifi!.Turn(_on.IsChecked == true), _on.IsChecked == true ? "Encendiendo…" : "");
        };
        Try(() => _wifi?.Scan(), "");
    }

    protected override async void Refresh()
    {
        var cable = Wifi.Cable;
        if (cable != _plugged)
        {
            (_plugged, _cable.IsVisible) = (cable, cable is not null);
            if (cable is { } card)
            {
                var line = Item(Round(Icons.Cable, true), "Conectado por cable", card.Name, Small(Wifi.SpeedText(card.Speed)));
                line.Margin = new(8, 6);
                _cable.Child = line;
            }
        }
        if (_wifi is null)
        {
            _location.IsVisible = false;
            Tell(cable is null ? "El cable de red no está conectado y este PC no tiene wifi." : "");
            return;
        }
        if (_busy) return;
        _busy = true;
        // Windows puede tardar en contestar y no debe parar el dock.
        var (on, networks, speed) = await Task.Run(() => (_wifi.IsOn, _wifi.List(), Wifi.AirSpeed));
        _busy = false;
        _reading = true;
        _on.IsChecked = on;
        _reading = false;
        _location.IsVisible = on && networks is null;
        if (DateTime.UtcNow > _messageUntil)
            Tell(!on ? "El wifi está apagado." : networks is null ? "Windows no deja ver las redes sin permiso de ubicación. Axentra no usa tu ubicación."
                : networks.Count == 0 ? "Buscando redes…" : "");
        var now = on ? networks ?? [] : [];
        // Mientras se escribe la clave la lista no se mueve.
        if (_asking is not null || now.SequenceEqual(_shown) && speed == _speed) return;
        (_shown, _speed) = (now, speed);
        ShowList();
    }

    private void ShowList()
    {
        _networks.IsVisible = _shown.Count > 0;
        _list.Children.Clear();
        foreach (var network in _shown)
        {
            _list.Children.Add(NetworkLine(network));
            if (_asking == network.Name) _list.Children.Add(network.IsConnected ? LeaveBox() : PasswordBox(network));
        }
    }

    private Button NetworkLine(WifiNetwork network)
    {
        const string arcs = "M7.5,13.3 C9,12.2 11,12.2 12.5,13.3 M10,16 V16.3", frame = "M2.5,3.5 M17.5,16.5 "; // con las mismas medidas, tenga las rayas que tenga
        var signal = network.Signal > 66 ? Icons.Wifi : frame + (network.Signal > 33 ? "M5,10.5 C8,8 12,8 15,10.5 " + arcs : arcs);
        var safe = network.Security == WifiSecurity.Open ? "abierta" : "segura";
        var detail = network.IsConnected ? $"Conectada, {safe}" : network.IsKnown ? $"Guardada, {safe}" : char.ToUpper(safe[0]) + safe[1..];
        var button = LineButton(Item(Round(signal, network.IsConnected), network.Name, detail, Small(network.IsConnected ? _speed : "Conectar")), network.Name, 46);
        button.Click += (_, _) =>
        {
            if (network.IsConnected) Ask(network);
            else if (network.IsKnown || network.Security == WifiSecurity.Open) Try(() => _wifi!.Connect(network), $"Conectando con {network.Name}…");
            else if (network.Security == WifiSecurity.Password) Ask(network);
            else Say("Esta red pide usuario u otros datos. Conéctate desde «Ajustes de red».");
        };
        return button;
    }

    // Lo suyo sale debajo de su línea, y al volver a pulsarla se recoge.
    private void Ask(WifiNetwork network)
    {
        _asking = _asking == network.Name ? null : network.Name;
        ShowList();
    }

    private Button LeaveBox()
    {
        var leave = new Button { Content = "Desconectar", Margin = new(8, 2, 8, 8), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        leave.Click += (_, _) =>
        {
            _asking = null;
            Try(_wifi!.Disconnect, "Desconectando…");
            ShowList();
        };
        return leave;
    }

    private StackPanel PasswordBox(WifiNetwork network)
    {
        var box = new TextBox { PasswordChar = '•', PlaceholderText = "Clave de la red", MaxLength = 63 };
        var connect = new Button { Content = "Conectar", IsEnabled = false };
        connect.Classes.Add("primary");
        box.TextChanged += (_, _) => connect.IsEnabled = Wifi.IsValidPassword(box.Text ?? "");
        void Go()
        {
            if (!connect.IsEnabled) return;
            _asking = null;
            Try(() => _wifi!.Connect(network, box.Text), $"Conectando con {network.Name}… Si no conecta, revisa la clave.");
            ShowList();
        }
        connect.Click += (_, _) => Go();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
        box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => box.Focus());
        return new StackPanel { Margin = new(8, 0, 8, 8), Spacing = 8, Children = { box, connect } };
    }

    private void Tell(string text) => (_message.Text, _messageCard.IsVisible) = (text, text.Length > 0);

    private void Say(string text)
    {
        Tell(text);
        _messageUntil = text.Length > 0 ? DateTime.UtcNow.AddSeconds(8) : default;
    }

    private void Try(Action action, string text)
    {
        try
        {
            action();
            Say(text);
        }
        catch (Win32Exception e) { Say($"Windows no lo ha permitido: {e.Message}"); }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        // Puede haber una lectura en marcha: se cierra cuando termine.
        DispatcherTimer.RunOnce(() => _wifi?.Dispose(), TimeSpan.FromSeconds(10));
    }
}

/// <summary>Encender el Bluetooth y conectar lo que ya se conoce.</summary>
public sealed class BluetoothPanel : BarPanel
{
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly TextBlock _message = Text("Buscando…", "muted");
    private IReadOnlyList<BluetoothDevice>? _shown;
    private (ulong Address, bool Connects, DateTime Until)? _waiting;
    private bool _reading;
    private const string Nothing = "No hay nada conectado.";

    private readonly ToggleSwitch _on = new() { IsChecked = true };
    private readonly Border _devices, _messageCard, _confirm;
    private readonly TextBlock _question = Text("");
    private readonly Button _search;
    private bool _isTurning, _isShowing, _isOff;

    public BluetoothPanel() : base("Bluetooth", 320, TimeSpan.FromSeconds(1))
    {
        AutomationProperties.SetName(_on, "Bluetooth");
        (_devices, _messageCard) = (Card(new ScrollViewer { MaxHeight = 330, Content = _list }, 4), Card(_message, 12));
        _devices.IsVisible = false;
        var (yes, no) = (new Button { Content = "Apagar", HorizontalAlignment = HorizontalAlignment.Stretch }, new Button { Content = "Cancelar", HorizontalAlignment = HorizontalAlignment.Stretch });
        yes.Click += (_, _) => { _confirm!.IsVisible = false; Turn(false); };
        no.Click += (_, _) => _confirm!.IsVisible = false;
        Grid.SetColumn(no, 1);
        _confirm = Card(new StackPanel { Spacing = 10, Children = { _question, new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, Children = { yes, no } } } }, 12);
        _confirm.IsVisible = false;
        _search = Link("Buscar dispositivos nuevos", Search);
        Body.Margin = new(Around);
        Body.Children.AddRange([Head("Bluetooth", _on), _confirm, _devices, _messageCard, new StackPanel { Children = { _search, SettingsLink("Ajustes de Bluetooth", "ms-settings:bluetooth") } }]);
        _on.IsCheckedChanged += (_, _) =>
        {
            if (_isShowing) return;
            var on = _on.IsChecked == true;
            // Podría ser el teclado o el ratón con el que se está usando el PC.
            var losing = on ? [] : (_shown ?? []).Where(d => d.IsConnected).Select(d => d.Name).ToList();
            if (losing.Count == 0) { Turn(on); return; }
            Mark(true);
            (_question.Text, _confirm.IsVisible) = ($"Se desconectará: {string.Join(", ", losing)}.", true);
        };
    }

    private void Mark(bool on)
    {
        _isShowing = true;
        _on.IsChecked = on;
        _isShowing = false;
    }

    private async void Turn(bool on)
    {
        if (_isTurning) return;
        _isTurning = true;
        Mark(on);
        var done = await Bluetooth.TurnAsync(on);
        _isTurning = false;
        if (!done) { Desktop.OpenSettings("ms-settings:bluetooth"); Mark(!on); return; }
        (_isOff, _shown, _message.Text) = (!on, null, "Buscando…");
        Refresh();
    }

    // El asistente de Windows para emparejar algo.
    private static void Search()
    {
        try { Process.Start(new ProcessStartInfo("DevicePairingWizard.exe") { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { Desktop.OpenSettings("ms-settings:bluetooth"); }
    }

    protected override async void Refresh()
    {
        if (_reading || _isTurning) return;
        _search.IsVisible = !_isOff;
        if (_isOff)
        {
            (_message.Text, _messageCard.IsVisible, _devices.IsVisible) = ("El Bluetooth está apagado.", true, false);
            return;
        }
        _reading = true;
        var devices = await Task.Run(Bluetooth.Devices);
        _reading = false;
        if (_waiting is { } asked)
        {
            if (devices.Any(d => d.Address == asked.Address && d.IsConnected == asked.Connects)) (_waiting, _message.Text, _shown) = (null, "", null);
            else if (DateTime.UtcNow > asked.Until) (_waiting, _message.Text, _shown) = (null, asked.Connects ? "No contesta. Comprueba que está encendido y cerca." : "Sigue conectado. Prueba en los ajustes.", null);
        }
        else if (devices.Count == 0) _message.Text = Nothing;
        else if (_shown is null || _shown.Count == 0) { if (_message.Text is "Buscando…" or Nothing) _message.Text = ""; }
        _messageCard.IsVisible = _message.Text?.Length > 0;
        if (_shown is not null && devices.SequenceEqual(_shown)) return;
        _shown = devices;
        _list.Children.Clear();
        foreach (var device in devices) _list.Children.Add(DeviceLine(device));
        _devices.IsVisible = devices.Count > 0;
    }

    private Grid DeviceLine(BluetoothDevice device)
    {
        var busy = _waiting?.Address == device.Address;
        var state = busy ? device.IsConnected ? "Desconectando…" : "Conectando…" : device.IsConnected ? "Conectado" : "Sin conectar";
        var button = new Button { Content = device.IsConnected ? "Desconectar" : "Conectar", MinWidth = 0, MinHeight = 0, Height = 28, Padding = new(10, 0), FontSize = 12, IsEnabled = _waiting is null, IsVisible = device.CanConnect || device.IsConnected };
        AutomationProperties.SetName(button, $"{button.Content} {device.Name}");
        button.Click += (_, _) => Switch(device);
        var line = Item(Round(device.CanConnect ? Icons.Headphones : Icons.Bluetooth, device.IsConnected), device.Name, state, button);
        line.Margin = new(8, 6);
        return line;
    }

    private void Switch(BluetoothDevice device)
    {
        _waiting = (device.Address, !device.IsConnected, DateTime.UtcNow.AddSeconds(12));
        (_shown, _message.Text) = (null, "");
        Refresh();
        _ = Task.Run(() => device.IsConnected ? BluetoothLink.Disconnect(device) : BluetoothLink.Connect(device));
    }
}
