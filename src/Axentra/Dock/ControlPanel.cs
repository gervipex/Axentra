using Axentra.Controls;
using Avalonia;
using Avalonia.Controls;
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
        var title = new FineText { Text = name, FontWeight = compact ? FontWeight.Normal : FontWeight.SemiBold, FontSize = compact ? 11.5 : 13, TextWrapping = TextWrapping.Wrap };
        if (compact)
        {
            (title.TextAlignment, title.FontSize) = (TextAlignment.Center, 11);
            (Height, Padding, VerticalContentAlignment) = (78, new(0, 6), VerticalAlignment.Top);
            Content = new StackPanel { Spacing = 6, Children = { _circle, title } };
        }
        else
        {
            (Height, Padding) = (46, new(8, 0));
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, _detail } };
            var arrow = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L4,4 L0,8"), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center, IsVisible = opensSettings };
            arrow.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, arrow.GetResourceObservable("Muted"));
            Grid.SetColumn(texts, 1);
            Grid.SetColumn(arrow, 2);
            Content = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Children = { _circle, texts, arrow } };
        }
        if (opensSettings) ToolTip.SetTip(this, "Abre los ajustes de Windows");
        Show(false);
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

/// <summary>Por dónde sale el sonido. Solo se enseña si se puede elegir.</summary>
public sealed class OutputList : StackPanel
{
    private IReadOnlyList<AudioOutput> _shown = [];
    private bool _reading, _isOpen;

    public OutputList() => (Spacing, IsVisible) = (2, false);

    public async void Refresh()
    {
        if (_reading) return;
        _reading = true;
        var outputs = await Task.Run(Volume.Outputs);
        _reading = false;
        if (outputs.SequenceEqual(_shown)) return;
        _shown = outputs;
        Fill();
    }

    // Cerrada enseña solo la que suena; al pulsarla salen las demás.
    private void Fill()
    {
        IsVisible = _shown.Count > 1;
        Children.Clear();
        foreach (var output in _shown.Where(o => _isOpen || o.IsCurrent || !_shown.Any(s => s.IsCurrent)))
        {
            var name = new FineText { Text = output.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = output.IsCurrent ? FontWeight.SemiBold : FontWeight.Normal };
            var mark = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M1,5 L4.5,8.5 L11,1"), Width = 12, Height = 10, StrokeThickness = 1.8, VerticalAlignment = VerticalAlignment.Center, Opacity = output.IsCurrent ? 1 : 0 };
            mark.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, mark.GetResourceObservable("Accent"));
            Grid.SetColumn(name, 1);
            var arrow = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(_isOpen ? "M0,4 L4,0 L8,4" : "M0,0 L4,4 L8,0"), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center, IsVisible = output.IsCurrent };
            arrow.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, arrow.GetResourceObservable("Muted"));
            Grid.SetColumn(arrow, 2);
            var button = new Button
            {
                Classes = { "flat" }, Height = 32, Padding = new(8, 0), CornerRadius = new(BarPanel.ItemCorner), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Children = { mark, name, arrow } },
            };
            Avalonia.Automation.AutomationProperties.SetName(button, output.Name);
            ToolTip.SetTip(button, output.IsCurrent && !_isOpen ? $"{output.Name}. Pulsa para elegir otra salida." : output.Name);
            button.Click += async (_, _) =>
            {
                _isOpen = !_isOpen;
                if (output.IsCurrent) { Fill(); return; }
                // Si Windows no deja cambiarlo desde aquí, se elige en su página.
                if (!await Task.Run(() => Volume.Use(output))) Desktop.OpenSettings("ms-settings:sound");
                _shown = [];
                Refresh();
            };
            Children.Add(button);
        }
    }
}

/// <summary>Los ajustes rápidos de Windows, colocados como en el Centro de control del Mac.</summary>
public sealed class ControlPanel : BarPanel
{
    private readonly ControlTile _network = new(Icons.Cable, "Red", true), _bluetooth = new(Icons.Bluetooth, "Bluetooth", false), _plane = new(Icons.Plane, "Modo avión", true);
    private readonly ControlTile _dark = new(Icons.Moon, "Modo oscuro", false), _captions = new(Icons.Captions, "Subtítulos en vivo", false), _quiet = new(Icons.Quiet, "No molestar", true);
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100 }, _light = new() { Minimum = 0, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true };
    private readonly Button _mute;
    private readonly Avalonia.Controls.Shapes.Path _speaker = Line(Icons.ForAction("subir-volumen"));
    private readonly TextBlock _percent = Text("", "muted"), _question = Text("");
    private readonly OutputList _outputs = new();
    private readonly MusicCard _music = new();
    private readonly Border _sound, _screen, _confirm;
    private readonly bool _hasWifi;
    private bool? _hasBluetooth;
    private bool _reading, _muted, _switching, _busy;

    /// <param name="showNetwork">Abre el panel de red de la barra.</param>
    public ControlPanel(Action showNetwork) : base("Centro de control", 344, TimeSpan.FromSeconds(1.5))
    {
        using (var wifi = Wifi.Open()) _hasWifi = wifi is not null;
        _network.Click += (_, _) => { Close(); Dispatcher.UIThread.Post(showNetwork); };
        _bluetooth.Click += async (_, _) =>
        {
            var devices = _bluetooth.IsOn ? await Task.Run(Bluetooth.Connected) : [];
            if (devices.Count == 0) { TurnBluetooth(!_bluetooth.IsOn); return; }
            // Podría ser el teclado o el ratón con el que se está usando el PC.
            _question.Text = $"Se desconectará: {string.Join(", ", devices)}.";
            _confirm!.IsVisible = true;
        };
        _dark.Click += async (_, _) =>
        {
            var dark = !_dark.IsOn;
            _dark.Show(dark);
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
        };
        _captions.Click += (_, _) => { Desktop.ToggleLiveCaptions(); Close(); };
        Link(_plane, "ms-settings:network-airplanemode");
        Link(_quiet, "ms-settings:notifications");

        var pair = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 10 };
        var right = new Grid { RowDefinitions = new("*,*,*"), Children = { _dark, _captions, _quiet } };
        Grid.SetRow(_captions, 1);
        Grid.SetRow(_quiet, 2);
        var (first, second) = (Card(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _network, _bluetooth, _plane } }), Card(right));
        Grid.SetColumn(second, 1);
        pair.Children.AddRange([first, second]);

        var small = new Grid { ColumnDefinitions = new("5*,3*,5*,4*") }; // según lo largo de cada nombre
        foreach (var (icon, name, page) in new[] { (Icons.Access, "Accesibilidad", "ms-settings:easeofaccess"), (Icons.Key, "VPN", "ms-settings:network-vpn"), (Icons.Leaf, "Ahorro de energía", "ms-settings:powersleep"), (Icons.Night, "Luz nocturna", "ms-settings:nightlight") })
        {
            var tile = new ControlTile(icon, name, true, compact: true);
            Link(tile, page);
            Grid.SetColumn(tile, small.Children.Count);
            small.Children.Add(tile);
        }

        Avalonia.Automation.AutomationProperties.SetName(_volume, "Volumen");
        Avalonia.Automation.AutomationProperties.SetName(_light, "Brillo");
        _mute = new Button { Classes = { "flat" }, Content = _speaker, Width = 34, Height = 34, Padding = new(0), CornerRadius = new(17), HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(_mute, "Silenciar");
        Avalonia.Automation.AutomationProperties.SetName(_mute, "Silenciar");
        _mute.Click += (_, _) => { Volume.Mute(!_muted); Refresh(); };
        _volume.ValueChanged += (_, e) =>
        {
            if (_reading) return;
            Volume.Set((int)e.NewValue);
            _percent.Text = $"{e.NewValue:0} %";
        };
        _light.ValueChanged += (_, e) => { if (!_reading) Brightness.Set((int)e.NewValue); };
        _sound = Card(new StackPanel { Spacing = 2, Margin = new(6, 4), Children = { Row(Text("Sonido", "strong"), _percent), SliderRow(_mute, _volume), _outputs } });
        _screen = Card(new StackPanel { Spacing = 2, Margin = new(6, 4), Children = { Text("Pantalla", "strong"), SliderRow(new Border { Width = 34, Child = Line(Icons.ForAction("subir-brillo")) }, _light) } });

        var yes = new Button { Content = "Apagar Bluetooth", HorizontalAlignment = HorizontalAlignment.Stretch };
        var no = new Button { Content = "Cancelar", HorizontalAlignment = HorizontalAlignment.Stretch };
        yes.Click += (_, _) => { _confirm!.IsVisible = false; TurnBluetooth(false); };
        no.Click += (_, _) => _confirm!.IsVisible = false;
        Grid.SetColumn(no, 1);
        _confirm = Card(new StackPanel { Spacing = 10, Margin = new(6), Children = { _question, new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, Children = { yes, no } } } });
        _confirm.IsVisible = false;

        Body.Margin = new(12);
        Body.Children.AddRange([pair, _confirm, _music, _sound, _screen, Card(small), SettingsLink("Todos los ajustes de Windows", "ms-settings:")]);
        ReadBluetooth();
    }

    private static Border Card(Control content)
    {
        var card = new Border { CornerRadius = new(BarPanel.CardCorner), Padding = new(6), Child = content };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("Pressable"));
        return card;
    }

    private static Grid SliderRow(Control icon, Slider slider)
    {
        slider.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(slider, 1);
        return new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Children = { icon, slider } };
    }

    private void Link(ControlTile tile, string page) => tile.Click += (_, _) => { Desktop.OpenSettings(page); Close(); };

    private async void ReadBluetooth()
    {
        _bluetooth.IsVisible = false;
        _hasBluetooth = await Bluetooth.ReadAsync();
        if (_hasBluetooth is not { } on) return;
        _bluetooth.IsVisible = true;
        _bluetooth.Show(on, on ? "Encendido" : "Apagado");
        ShowPlane();
    }

    private async void TurnBluetooth(bool on)
    {
        if (_busy) return;
        _busy = true;
        _bluetooth.Show(on, on ? "Encendiendo…" : "Apagando…");
        var done = await Bluetooth.TurnAsync(on);
        _busy = false;
        if (done) _bluetooth.Show(on, on ? "Encendido" : "Apagado");
        else
        {
            _bluetooth.Show(!on, !on ? "Encendido" : "Apagado");
            Desktop.OpenSettings("ms-settings:bluetooth"); // Windows no deja cambiarlo desde aquí
        }
    }

    // Sin wifi ni Bluetooth el modo avión no hace nada.
    private void ShowPlane() => _plane.IsVisible = _hasWifi || _hasBluetooth is not null;

    protected override void Refresh()
    {
        _music.Refresh();
        var cable = Wifi.HasCable;
        var online = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
        _network.Show(online, cable ? "Por cable" : online ? "Wifi" : "Sin red");
        ShowPlane();
        if (!_switching) _dark.Show(AppearanceViewModel.Colors.SystemIsDark);
        var captions = Desktop.LiveCaptions;
        _captions.IsVisible = captions is not null;
        _captions.Show(captions == true);
        var volume = Volume.Read();
        var light = Brightness.Read();
        _reading = true;
        (_sound.IsVisible, _screen.IsVisible) = (volume is not null, light is not null);
        if (volume is { } now)
        {
            _muted = now.Muted;
            if (Math.Abs(_volume.Value - now.Percent) >= 1) _volume.Value = now.Percent;
            _percent.Text = now.Muted ? "Silenciado" : $"{now.Percent} %";
            _speaker.Data = Geometry.Parse(Icons.ForAction(now.Muted || now.Percent == 0 ? "silenciar" : now.Percent < 50 ? "bajar-volumen" : "subir-volumen"));
            _outputs.Refresh();
        }
        if (light is { } level && Math.Abs(_light.Value - level) > 5) _light.Value = level;
        _reading = false;
    }
}
