using System.Diagnostics;
using Axentra.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Core;
using Axentra.ViewModels;

namespace Axentra.Dock;

/// <summary>Botón con un círculo. Encendido se rellena; los que abren una página de Windows llevan una flecha.</summary>
public sealed class ControlTile : Button
{
    private readonly Border _circle;
    private readonly Avalonia.Controls.Shapes.Path _icon;
    private readonly FineText _detail = new() { FontSize = 12, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };

    /// <param name="compact">Texto debajo del círculo en vez de al lado.</param>
    public ControlTile(string icon, string name, bool opensSettings, bool compact = false)
    {
        Classes.Add("flat");
        CornerRadius = new(BarPanel.ItemCorner);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Avalonia.Automation.AutomationProperties.SetName(this, name);
        _icon = new() { Data = Geometry.Parse(icon), Width = 20, Height = 20, StrokeThickness = 1.5, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        _circle = new Border { Width = 34, Height = 34, CornerRadius = new(17), Child = _icon };
        _detail.Classes.Add("muted");
        var title = new FineText { Text = name, FontWeight = compact ? FontWeight.Normal : FontWeight.SemiBold, FontSize = 13, TextWrapping = TextWrapping.NoWrap };
        if (compact)
        {
            (title.TextAlignment, title.FontSize, title.Margin) = (TextAlignment.Center, 10, new(0));
            title.Text = string.Join('\n', name.Split(' ', 2)); // en una línea no cabría
            (Height, Padding, BorderThickness, VerticalContentAlignment) = (74, new(0, 6), new(0), VerticalAlignment.Top);
            Content = new StackPanel { Spacing = 6, Children = { _circle, title } };
        }
        else
        {
            (Height, Padding) = (46, new(6, 0));
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, _detail } };
            var arrow = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L4,4 L0,8"), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center, IsVisible = opensSettings };
            arrow.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, arrow.GetResourceObservable("Muted"));
            Grid.SetColumn(texts, 1);
            Grid.SetColumn(arrow, 2);
            Content = opensSettings ? new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 9, Children = { _circle, texts, arrow } } : new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 9, Children = { _circle, texts } };
        }
        if (opensSettings) ToolTip.SetTip(this, "Abre los ajustes de Windows");
        Show(false);
    }

    /// <summary>Se ha pulsado el círculo, que enciende y apaga; el resto del botón abre su panel.</summary>
    public event Action? Toggled;

    public ControlTile WithSwitch(string tip)
    {
        ToolTip.SetTip(this, null);
        ToolTip.SetTip(_circle, tip);
        _circle.PointerPressed += (_, e) => { e.Handled = true; Toggled?.Invoke(); };
        return this;
    }

    public bool IsOn { get; private set; }
    protected override Type StyleKeyOverride => typeof(Button);

    public void Show(bool on, string? detail = null)
    {
        IsOn = on;
        _circle.Bind(Border.BackgroundProperty, _circle.GetResourceObservable(on ? "Accent" : "Groove"));
        _icon.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, _icon.GetResourceObservable(on ? "PrimaryInk" : "Ink"));
        (_detail.Text, _detail.IsVisible) = (detail, detail?.Length > 0);
        Avalonia.Automation.AutomationProperties.SetHelpText(this, detail ?? (on ? "Encendido" : ""));
        Avalonia.Automation.AutomationProperties.SetItemStatus(this, on ? "Encendido" : "Apagado");
    }

}

/// <summary>
/// Los ajustes rápidos de Windows por módulos: conexiones, energía y concentración, pantalla, sonido, lo que suena y accesos.
/// Solo se lee el PC mientras está abierto.
/// </summary>
public sealed class ControlPanel : BarPanel
{
    private const double Wide = 372;
    private readonly ControlTile _network = new(Icons.Cable, "Red", false), _bluetooth = new(Icons.Bluetooth, "Bluetooth", false), _plane = new(Icons.Plane, "Modo avión", false);
    private readonly ControlTile _quiet = new(Icons.Quiet, "No molestar", false), _saver = new(Icons.Leaf, "Ahorro", false), _share = new(Icons.Share, "Compartir", false);
    private readonly ControlTile _captions = new(Icons.Captions, "Subtítulos en vivo", false, compact: true);
    private readonly ToggleSwitch _dark = new();
    private readonly Slider _light = new() { Minimum = 0, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true };
    private readonly ChoiceRow _screens = new();
    private readonly UnfoldRow _sizes = new("Resolución"), _rates = new("Frecuencia"), _microphones = new("Entrada");
    private readonly SoundBar _sound = new();
    private readonly OutputPicker _outputs = new();
    private readonly MusicCard _music = new();
    private readonly TextBlock _question = Text(""), _noSound = Text("No hay altavoces ni auriculares conectados.", "muted"), _quietNote = Text("Los de Windows siguen saliendo. Se callan en su propio panel.", "muted");
    private readonly Border _confirm, _quietCard;
    private readonly Control _lightRow;
    private readonly string _device;
    private readonly Func<bool>? _songIsInBar;
    private bool? _hasBluetooth, _wifiIsOn;
    private bool _reading, _switching, _busy, _isAsking;
    private Action? _sure;
    private int _turn;
    private IReadOnlyList<ScreenMode> _sizesShown = [], _ratesShown = [];
    private IReadOnlyList<AudioOutput> _inputs = [];
    private (ScreenMode Now, IReadOnlyList<ScreenMode> All)? _screen;
    private Projection? _projection;

    private static readonly (Projection How, string Name)[] Ways = [(Projection.OnlyFirst, "Solo una"), (Projection.Extend, "Extender"), (Projection.Duplicate, "Duplicar")];

    /// <param name="device">La pantalla en la que está la barra.</param>
    /// <param name="tallest">Lo más alto que cabe.</param>
    /// <param name="show">Abre otro panel de la barra: «Red», «Bluetooth» o «Volumen».</param>
    /// <param name="songIsInBar">La canción ya está a la vista en la barra: aquí no se repite.</param>
    public ControlPanel(string device, double tallest, Action<string> show, Func<bool> songIsInBar) : base("Centro de control", Wide, TimeSpan.FromSeconds(1.5))
    {
        (_device, _songIsInBar) = (device, songIsInBar);
        void Go(string panel) { Close(); Dispatcher.UIThread.Post(() => show(panel)); }
        _network.WithSwitch("Encender o apagar el wifi").Click += (_, _) => Go("Red");
        _network.Toggled += () => { if (_wifiIsOn is { } on) TurnWifi(!on); else Go("Red"); };
        _bluetooth.WithSwitch("Encender o apagar el Bluetooth").Click += (_, _) => { if (_bluetooth.IsOn) Go("Bluetooth"); else TurnBluetooth(true); };
        _bluetooth.Toggled += () => AskThen(_bluetooth.IsOn, "Apagar Bluetooth", () => TurnBluetooth(!_bluetooth.IsOn));
        _plane.Click += (_, _) => AskThen(!_plane.IsOn && _hasBluetooth == true, "Encender el modo avión", () => TurnPlane(!_plane.IsOn));
        _quiet.Click += (_, _) => TurnQuiet(!_quiet.IsOn);
        _saver.Click += (_, _) => TurnSaver();
        Link(_share, "ms-settings:crossdevice");
        _share.Show(false, "Cerca de ti");
        _captions.Click += (_, _) => { Desktop.ToggleLiveCaptions(); Close(); };

        _quietNote.FontSize = 12;
        var windows = new Button { Content = "Abrir No molestar de Windows", HorizontalAlignment = HorizontalAlignment.Stretch };
        windows.Click += (_, _) => { Desktop.OpenSettings("ms-settings:notifications"); Close(); };
        _quietCard = Card(new StackPanel { Spacing = 8, Margin = new(6), Children = { _quietNote, windows } });
        _quietCard.IsVisible = false;

        // Conexiones a la izquierda y concentración y energía a la derecha.
        var pair = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 10 };
        var (first, second) = (Card(new StackPanel { Children = { _network, _bluetooth, _plane } }), Card(new StackPanel { Children = { _quiet, _saver, _share } }));
        Grid.SetColumn(second, 1);
        pair.Children.AddRange([first, second]);

        Avalonia.Automation.AutomationProperties.SetName(_light, "Brillo");
        Avalonia.Automation.AutomationProperties.SetName(_dark, "Modo oscuro");
        _light.ValueChanged += (_, e) => { if (!_reading) Brightness.Set((int)e.NewValue); };
        _dark.IsCheckedChanged += (_, _) => { if (!_reading) TurnDark(_dark.IsChecked == true); };
        _lightRow = SliderRow(new Border { Width = 28, Child = Line(Icons.ForAction("subir-brillo")) }, _light);
        _screens.Chosen += Project;
        _sizes.Chosen += i => Change(_sizesShown[i]);
        _rates.Chosen += i => Change(_ratesShown[i]);
        var darkRow = Row(Text("Modo oscuro"), _dark);
        (darkRow.Margin, _screens.Margin, _lightRow.Margin) = (new(6, 4, 6, 4), new(6, 2), new(6, 0));
        var display = Card(new StackPanel { Spacing = 2, Children = { Title("Pantalla"), _lightRow, _screens, _sizes, _rates, darkRow } });

        _sound.Moved += Volume.Set;
        _sound.MutePressed += () => { if (Volume.Read() is { } now) Volume.Mute(!now.Muted); Refresh(); };
        _microphones.Chosen += async i =>
        {
            var chosen = _inputs[i];
            if (!await Task.Run(() => Volume.Use(chosen))) Desktop.OpenSettings("ms-settings:sound");
            ReadSound();
        };
        var mixer = new Button { Classes = { "flat" }, Content = Row(Text("Volumen de cada programa"), Arrow()), Height = 32, MinHeight = 0, Padding = new(6, 0), CornerRadius = new(ItemCorner), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(mixer, "Volumen de cada programa");
        mixer.Click += (_, _) => Go("Volumen");
        (_sound.Margin, _outputs.Margin, _noSound.Margin) = (new(6, 2, 6, 4), new(6, 2, 6, 2), new(6, 2));
        var sound = Card(new StackPanel { Spacing = 2, Children = { Title("Sonido"), _sound, _noSound, _outputs, _microphones, mixer } });

        // «Tareas» es el Administrador de tareas y «Ventanas», todas las abiertas.
        var small = new UniformGrid { Columns = 5 };
        void Shortcut(string icon, string name, Action open)
        {
            var tile = new ControlTile(icon, name, false, compact: true);
            tile.Click += (_, _) => { Close(); open(); };
            small.Children.Add(tile);
        }
        Shortcut(Icons.Gear, "Ajustes", () => Desktop.OpenSettings("ms-settings:"));
        Shortcut(Icons.Pulse, "Tareas", () => Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true })?.Dispose());
        Shortcut(Icons.Picture, "Personalizar", () => Desktop.OpenSettings("ms-settings:personalization"));
        Shortcut(Icons.Globe, "Red", () => Desktop.OpenSettings("ms-settings:network"));
        Shortcut(Icons.Windows, "Ventanas", Desktop.ShowTasks);
        Shortcut(Icons.Access, "Acceso fácil", () => Desktop.OpenSettings("ms-settings:easeofaccess"));
        Shortcut(Icons.Key, "VPN", () => Desktop.OpenSettings("ms-settings:network-vpn"));
        Shortcut(Icons.Night, "Luz nocturna", () => Desktop.OpenSettings("ms-settings:nightlight"));
        small.Children.Add(_captions);

        var yes = new Button { HorizontalAlignment = HorizontalAlignment.Stretch };
        var no = new Button { Content = "Cancelar", HorizontalAlignment = HorizontalAlignment.Stretch };
        yes.Click += (_, _) => { _confirm!.IsVisible = false; _sure?.Invoke(); };
        no.Click += (_, _) => _confirm!.IsVisible = false;
        Grid.SetColumn(no, 1);
        _confirm = Card(new StackPanel { Spacing = 10, Margin = new(6), Children = { _question, new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, Children = { yes, no } } } });
        (_confirm.IsVisible, _yes) = (false, yes);

        var icons = Card(small);
        icons.Padding = new(2, 6);
        // El margen va dentro de lo que se desplaza: así la barra de desplazamiento no pisa las tarjetas.
        var all = new StackPanel { Spacing = 10, Margin = new(12), Children = { pair, _confirm, _quietCard, display, sound, _music, icons } };
        Body.Margin = new(0);
        Body.Children.Add(new ScrollViewer { MaxHeight = tallest, Content = all });
        _bluetooth.IsVisible = _plane.IsVisible = _saver.IsVisible = false;
        ReadBluetooth();
    }

    private readonly Button _yes;

    private static Border Card(Control content)
    {
        var card = new Border { CornerRadius = new(CardCorner), Padding = new(6), Child = content };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("Pressable"));
        return card;
    }

    private static TextBlock Title(string text)
    {
        var title = Text(text, "strong");
        title.Margin = new(6, 4, 6, 4);
        return title;
    }

    private static Avalonia.Controls.Shapes.Path Arrow()
    {
        var arrow = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L4,4 L0,8"), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 4, 0) };
        arrow.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, arrow.GetResourceObservable("Muted"));
        return arrow;
    }

    private static Grid SliderRow(Control icon, Slider slider)
    {
        slider.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(slider, 1);
        return new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Children = { icon, slider } };
    }

    private void Link(ControlTile tile, string page) => tile.Click += (_, _) => { Desktop.OpenSettings(page); Close(); };

    // Podría ser el teclado o el ratón con el que se está usando el PC.
    private async void AskThen(bool turnsOff, string yes, Action act)
    {
        if (_isAsking) return;
        _isAsking = true;
        var devices = turnsOff ? await Task.Run(Bluetooth.Connected) : [];
        _isAsking = false;
        if (devices.Count == 0) { act(); return; }
        (_question.Text, _yes.Content, _sure, _confirm.IsVisible) = ($"Se desconectará: {string.Join(", ", devices)}.", yes, act, true);
    }

    private static bool SetWifi(bool on)
    {
        try
        {
            using var wifi = Wifi.Open();
            wifi?.Turn(on);
            return wifi is not null;
        }
        catch (System.ComponentModel.Win32Exception e) { Services.Log.Write($"No se ha podido cambiar el wifi: {e.Message}"); return false; }
    }

    private async void TurnWifi(bool on)
    {
        if (_busy) return;
        _busy = true;
        _network.Show(on, on ? "Encendiendo…" : "Apagando…");
        var done = await Task.Run(() => SetWifi(on));
        _busy = false;
        if (!done) Desktop.OpenSettings("ms-settings:network-wifi");
        else _wifiIsOn = on;
        Refresh();
    }

    private async void ReadBluetooth()
    {
        _hasBluetooth = await Bluetooth.ReadAsync();
        if (_hasBluetooth is not { } on) return;
        _bluetooth.IsVisible = true;
        ShowBluetooth(on);
        ShowPlane();
    }

    private void ShowBluetooth(bool on) => _bluetooth.Show(on, on ? "Encendido" : "Apagado");

    private async void TurnBluetooth(bool on)
    {
        if (_busy) return;
        _busy = true;
        _bluetooth.Show(on, on ? "Encendiendo…" : "Apagando…");
        var done = await Bluetooth.TurnAsync(on);
        _busy = false;
        if (done) _hasBluetooth = on;
        ShowBluetooth(done ? on : !on);
        ShowPlane();
        if (!done) Desktop.OpenSettings("ms-settings:bluetooth"); // Windows no deja cambiarlo desde aquí
    }

    // Windows no tiene una función publicada para su modo avión: apaga las dos antenas, y al quitarlo enciende las que estaban.
    private async void TurnPlane(bool on)
    {
        if (_busy) return;
        _busy = true;
        _plane.Show(on, on ? "Encendiendo…" : "Apagando…");
        var before = DockSettings.Load(Services.DockFile).PlaneTurnedOff;
        bool Had(string radio) => before.Count == 0 || before.Contains(radio);
        var (wifi, bluetooth) = on ? (_wifiIsOn == true, _hasBluetooth == true) : (_wifiIsOn == false && Had("wifi"), _hasBluetooth == false && Had("bluetooth"));
        var done = true;
        if (wifi) { if (await Task.Run(() => SetWifi(!on))) _wifiIsOn = !on; else done = false; }
        if (bluetooth) { if (await Bluetooth.TurnAsync(!on)) _hasBluetooth = !on; else done = false; }
        List<string> off = !on ? [] : [.. new[] { (wifi, "wifi"), (bluetooth, "bluetooth") }.Where(r => r.Item1).Select(r => r.Item2)];
        await Task.Run(() => DockSettings.Change(Services.DockFile, s => s.PlaneTurnedOff = off));
        _busy = false;
        if (_hasBluetooth is { } now) ShowBluetooth(now);
        ShowPlane();
        Refresh();
        if (!done) Desktop.OpenSettings("ms-settings:network-airplanemode");
    }

    // Sin wifi ni Bluetooth no hace nada.
    private void ShowPlane()
    {
        _plane.IsVisible = _wifiIsOn is not null || _hasBluetooth is not null;
        var on = _wifiIsOn != true && _hasBluetooth != true;
        if (!_busy) _plane.Show(on, on ? "Todo apagado" : "Apagado");
    }

    private async void TurnQuiet(bool on)
    {
        ShowQuiet(on);
        await Task.Run(() => DockSettings.Change(Services.DockFile, s => s.Silent = on));
        _ = DockControl.ApplyAsync();
    }

    private void ShowQuiet(bool on)
    {
        _quiet.Show(on, on ? "Encendido" : "Apagado");
        _quietCard.IsVisible = on;
    }

    private async void TurnSaver()
    {
        if (_busy) return;
        const string page = "ms-settings:powersleep";
        if (Desktop.Battery() is not { Charging: false }) { Desktop.OpenSettings(page); Close(); return; } // enchufado solo se enciende desde Windows
        _busy = true;
        var on = !_saver.IsOn;
        _saver.Show(on, on ? "Encendiendo…" : "Apagando…");
        var done = await Task.Run(() => SetSaver(on));
        _busy = false;
        ShowSaver();
        if (!done) Desktop.OpenSettings(page);
    }

    private static bool SetSaver(bool on)
    {
        var before = DockSettings.Load(Services.DockFile).SaverStart;
        if (on)
        {
            if (EnergySaver.StartsAt() is not { } starts || !EnergySaver.StartAt(EnergySaver.Always)) return false;
            DockSettings.Change(Services.DockFile, s => s.SaverStart = starts < EnergySaver.Always ? starts : null);
        }
        else
        {
            if (before is not { } starts || !EnergySaver.StartAt(starts)) return false; // lo encendió Windows
            DockSettings.Change(Services.DockFile, s => s.SaverStart = null);
        }
        for (var i = 0; i < 30 && EnergySaver.IsOn != on; i++) Thread.Sleep(100);
        if (EnergySaver.IsOn == on) return true;
        if (on && DockSettings.Load(Services.DockFile).SaverStart is { } old)
        {
            EnergySaver.StartAt(old);
            DockSettings.Change(Services.DockFile, s => s.SaverStart = null);
        }
        return false;
    }

    private void ShowSaver()
    {
        var battery = Desktop.Battery();
        _saver.IsVisible = battery is not null;
        if (battery is { } now && !_busy) _saver.Show(EnergySaver.IsOn, $"Batería {now.Percent} %");
    }

    private async void TurnDark(bool dark)
    {
        _switching = true;
        try
        {
            await Task.Run(() =>
            {
                AppearanceViewModel.Colors.SetSystemDark(dark);
                AppearanceViewModel.Colors.SetAppsDark(dark);
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Services.Log.Write($"No se ha podido cambiar el modo oscuro: {e.Message}"); }
        _switching = false;
    }

    private void Change(ScreenMode wanted)
    {
        if (_screen is not { } before) return;
        var device = _device;
        Close();
        _ = ScreenTrial.TryAsync(() => Displays.Set(device, wanted), () => Displays.Set(device, before.Now));
    }

    private void Project(int index)
    {
        var (wanted, before) = (Ways[index].How, _projection ?? Projection.Extend);
        Close();
        _ = ScreenTrial.TryAsync(() => Displays.Use(wanted), () => Displays.Use(before));
    }

    private async void ReadScreen()
    {
        var (screen, count, projection) = await Task.Run(() => (Displays.Read(_device), Displays.Connected, Displays.Now));
        (_screen, _projection) = (screen, projection);
        _screens.Show(count > 1 ? [.. Ways.Select(w => w.Name)] : [], Array.FindIndex(Ways, w => w.How == projection || w.How == Projection.OnlyFirst && projection == Projection.OnlySecond));
        if (screen is not { } read) return;
        (_sizesShown, _ratesShown) = (Displays.Sizes(read.Now, read.All), Displays.Rates(read.Now, read.All));
        _sizes.Show([.. _sizesShown.Select(m => m.Size)], _sizesShown.ToList().FindIndex(m => m.Width == read.Now.Width && m.Height == read.Now.Height));
        _rates.Show([.. _ratesShown.Select(m => m.Speed)], _ratesShown.ToList().FindIndex(m => Math.Abs(m.Rate - read.Now.Rate) <= 1));
    }

    private async void ReadSound()
    {
        _inputs = await Task.Run(Volume.Inputs);
        _microphones.Show(AudioOutput.ShortNames([.. _inputs.Select(i => i.Name)]), _inputs.ToList().FindIndex(i => i.IsCurrent));
    }

    protected override void Refresh()
    {
        // Lo que casi no cambia se mira al abrir y luego de tarde en tarde.
        if (_turn++ % 4 == 0) { ReadScreen(); ReadSound(); ReadWifi(); }
        ShowSaver();
        var settings = DockSettings.Load(Services.DockFile);
        if (_quiet.IsOn != settings.Silent || _turn == 1) ShowQuiet(settings.Silent);
        var captions = Desktop.LiveCaptions;
        _captions.IsVisible = captions is not null;
        _captions.Show(captions == true);
        _reading = true;
        if (!_switching) _dark.IsChecked = AppearanceViewModel.Colors.SystemIsDark;
        var light = Brightness.Read();
        _lightRow.IsVisible = light is not null;
        if (light is { } level && Math.Abs(_light.Value - level) > 5) _light.Value = level;
        _reading = false;
        var sound = Volume.Read();
        (_sound.IsVisible, _noSound.IsVisible) = (sound is not null, sound is null);
        if (sound is { } heard) _sound.Show(heard.Percent, heard.Muted);
        _outputs.Refresh();
        if (_songIsInBar?.Invoke() == true) _music.IsVisible = false;
        else _music.Refresh();
    }

    private async void ReadWifi()
    {
        var (on, cable) = await Task.Run(() =>
        {
            using var wifi = Wifi.Open();
            return ((bool?)wifi?.IsOn, Wifi.HasCable);
        });
        if (_busy) return;
        _wifiIsOn = on;
        var online = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
        _network.Show(on ?? online, cable ? "Por cable" : on == false ? "Wifi apagado" : online ? "Wifi" : on is null ? "Sin red" : "Sin conectar");
        ShowPlane();
    }
}
