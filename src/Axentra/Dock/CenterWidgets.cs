using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Una pieza del centro de notificaciones. Solo se pone al día mientras el panel está abierto.</summary>
public abstract class CenterWidget : Border
{
    protected StackPanel Inside { get; } = new() { Spacing = 6 };

    protected CenterWidget(string? title)
    {
        (CornerRadius, Padding, Child) = (new(BarPanel.CardCorner), new(12, 10), Inside);
        this.Bind(BackgroundProperty, this.GetResourceObservable("Pressable"));
        if (title is not null) Inside.Children.Add(BarPanel.Text(title, "strong"));
    }

    public virtual void Update() { }

    protected static FineText Fine(string text, double size, FontWeight weight = FontWeight.Normal) => new() { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };

    public static CenterWidget Make(string name, Weather weather, bool hours24, bool isEditing) => name switch
    {
        CenterParts.Calendar => new CalendarWidget(), CenterParts.Sky => new SkyWidget(weather), CenterParts.Battery => new BatteryWidget(), CenterParts.Music => new MusicWidget(),
        CenterParts.Pc => new PcWidget(), CenterParts.Clocks => new ClocksWidget(hours24, isEditing), _ => new RemindersWidget(hours24),
    };
}

public sealed class CalendarWidget : CenterWidget
{
    private readonly Avalonia.Controls.Calendar _month = new() { Classes = { "small" }, HorizontalAlignment = HorizontalAlignment.Center, DisplayDate = DateTime.Today, SelectedDate = DateTime.Today };
    private DateTime _day = DateTime.Today;

    public CalendarWidget() : base(null) => Inside.Children.Add(_month);

    public override void Update()
    {
        if (_day == DateTime.Today) return;
        _month.DisplayDate = _day = DateTime.Today;
        _month.SelectedDate = _day;
    }
}

public sealed class SkyWidget : CenterWidget
{
    private readonly Weather _weather;
    private readonly Avalonia.Controls.Shapes.Path _sky = BarPanel.Line(Icons.ForSky(Sky.Partly, true));
    private readonly FineText _degrees = Fine("", 24, FontWeight.SemiBold);
    private readonly TextBlock _detail = BarPanel.Text("", "muted"), _range = BarPanel.Text("", "muted");
    private (WeatherNow?, City?, bool)? _shown;

    public SkyWidget(Weather weather) : base(CenterParts.Sky)
    {
        _weather = weather;
        (_sky.Width, _sky.Height, _detail.FontSize, _range.FontSize) = (26, 26, 12, 12);
        Inside.Children.AddRange([new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _sky, _degrees } }, _detail, _range]);
    }

    public override void Update()
    {
        var state = (_weather.Now, _weather.City, _weather.HasFailed);
        if (state == _shown) return;
        _shown = state;
        var now = _weather.Now;
        _degrees.IsVisible = _range.IsVisible = now is not null;
        _detail.Text = now is not null ? $"{WeatherService.NameOf(now.Sky)}, {_weather.City?.Name}" : _weather.City is null ? "Elige tu ciudad en el icono del tiempo." : _weather.HasFailed ? "No se ha podido leer." : "Leyendo el tiempo…";
        if (now is null) return;
        _sky.Data = Geometry.Parse(Icons.ForSky(now.Sky, now.IsDay));
        _degrees.Text = $"{now.Degrees}°";
        if (now.Days is [var today, ..]) _range.Text = $"Máx. {today.Highest}° · Mín. {today.Lowest}°";
    }
}

public sealed class BatteryWidget : CenterWidget
{
    private readonly FineText _percent = Fine("", 24, FontWeight.SemiBold);
    private readonly ShareLine _line = new() { Height = 6 };
    private readonly TextBlock _detail = BarPanel.Text("", "muted");

    public BatteryWidget() : base(CenterParts.Battery)
    {
        _detail.FontSize = 12;
        Inside.Children.AddRange([_percent, _line, _detail]);
    }

    public override void Update()
    {
        var battery = Desktop.Battery();
        _percent.IsVisible = _line.IsVisible = battery is not null;
        _percent.Text = $"{battery?.Percent} %";
        _line.Percent = battery?.Percent ?? 0;
        _detail.Text = battery switch
        {
            null => "Este PC no tiene batería.", { Percent: 100, Charging: true } => "Cargada y enchufada.", { Charging: true } => "Enchufada.",
            _ => Desktop.BatteryLeft() is { } left ? $"Quedan unas {(int)left.TotalHours} h {left.Minutes} min." : "Con batería.",
        };
    }
}

public sealed class MusicWidget : CenterWidget
{
    private readonly MusicCard _card = new() { Background = null, Padding = new(0) };
    private readonly TextBlock _none = BarPanel.Text("No suena nada.", "muted");

    public MusicWidget() : base(null) => Inside.Children.AddRange([_card, _none]);

    public override void Update()
    {
        _card.Refresh();
        _none.IsVisible = !_card.IsVisible;
    }
}

public sealed class PcWidget : CenterWidget
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2);
    private readonly List<(ShareLine Line, FineText Text)> _rows = [];
    private readonly SystemMonitor _monitor = new();
    private int? _disk;
    private DateTime _read;
    private bool _isReading;

    public PcWidget() : base(CenterParts.Pc)
    {
        foreach (var name in new[] { "Procesador", "Memoria", "Disco" })
        {
            var (line, percent) = (new ShareLine { Height = 5 }, Fine("", 12));
            _rows.Add((line, percent));
            Inside.Children.Add(new StackPanel { Spacing = 3, Children = { BarPanel.Row(Fine(name, 12), percent), line } });
        }
    }

    public override async void Update()
    {
        if (_isReading || DateTime.UtcNow - _read < Pause) return;
        _isReading = true;
        var shares = await Task.Run(() =>
        {
            var memory = SystemMonitor.Memory();
            try { _disk ??= new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!) is var drive ? Share(drive.TotalSize - drive.TotalFreeSpace, drive.TotalSize) : 0; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { _disk = 0; }
            return new[] { (int)Math.Round(_monitor.CpuPercent()), Share(memory.UsedBytes, memory.TotalBytes), _disk.Value };
        });
        (_isReading, _read) = (false, DateTime.UtcNow);
        for (var i = 0; i < _rows.Count; i++) (_rows[i].Line.Percent, _rows[i].Text.Text) = (shares[i], $"{shares[i]} %");
    }

    private static int Share(long used, long all) => all <= 0 ? 0 : (int)Math.Round(100.0 * used / all);
}

public sealed class ClocksWidget : CenterWidget
{
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly bool _hours24, _isEditing;
    private string _shown = "";

    public ClocksWidget(bool hours24, bool isEditing) : base(isEditing ? null : CenterParts.Clocks)
    {
        (_hours24, _isEditing) = (hours24, isEditing);
        Inside.Children.Add(_rows);
    }

    public override void Update()
    {
        var minute = DateTime.Now.ToString("t", CultureInfo.InvariantCulture);
        if (minute == _shown) return;
        _shown = minute;
        Fill();
    }

    private void Fill()
    {
        _rows.Children.Clear();
        var chosen = WorldClocks.Chosen(DockSettings.Load(Services.DockFile).ClockCities);
        foreach (var (zone, name) in chosen)
        {
            if (WorldClocks.At(zone, DateTimeOffset.Now) is not { } there) continue;
            var day = there.Days == 0 ? "" : there.Days > 0 ? " mañana" : " ayer";
            var place = Fine(name, 11.5);
            ToolTip.SetTip(place, name);
            // La hora va debajo: al lado, en media fila, el nombre de la ciudad salía cortado.
            if (!_isEditing) { _rows.Children.Add(new StackPanel { Children = { place, Fine(Format.Time(there.Time, _hours24) + day, 12.5, FontWeight.SemiBold) } }); continue; }
            var remove = new Button();
            BarPanel.MakeCross(remove, $"Quitar {name}", "Quitar");
            remove.Click += (_, _) => Save(list => list.Remove(zone));
            _rows.Children.Add(BarPanel.Row(place, remove));
        }
        if (_isEditing && chosen.Count < WorldClocks.Most)
        {
            var free = WorldClocks.Cities.Where(c => chosen.All(o => o.Zone != c.Zone)).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var more = new UnfoldRow("Añadir ciudad") { Margin = new(-6, 0) };
            more.Show([.. free.Select(c => c.Name)], -1);
            more.Chosen += i => Save(list => list.Add(free[i].Zone));
            _rows.Children.Add(more);
        }
        if (chosen.Count == 0 && !_isEditing) _rows.Children.Add(BarPanel.Text("Añade ciudades con «Editar».", "muted"));
    }

    private void Save(Action<List<string>> change)
    {
        DockSettings.Change(Services.DockFile, s => change(s.ClockCities ??= [.. WorldClocks.Usual]));
        Fill();
    }
}

public sealed class RemindersWidget : CenterWidget
{
    public RemindersWidget(bool hours24) : base(CenterParts.Reminders) => Inside.Children.Add(new ReminderList(hours24));
}

/// <summary>Los widgets elegidos, en su orden. Con «Editar» se quitan, se mueven y se añaden.</summary>
public sealed class WidgetBoard : StackPanel
{
    private readonly Weather _weather;
    private readonly Button _edit = new() { MinWidth = 0, MinHeight = 0, Height = 28, Padding = new(12, 0) };
    private readonly StackPanel _place = new() { Spacing = 8 };
    private readonly List<CenterWidget> _shown = [];
    private IReadOnlyList<string> _order;
    private readonly bool _hours24;
    private bool _isEditing;

    public WidgetBoard(Weather weather)
    {
        var settings = DockSettings.Load(Services.DockFile);
        (_weather, _order, _hours24, Spacing) = (weather, CenterParts.Chosen(settings.CenterWidgets), settings.Hours24, 8);
        _edit.Click += (_, _) => { _isEditing = !_isEditing; Fill(); };
        Children.AddRange([BarPanel.Row(BarPanel.Text("Widgets", "h2"), _edit), _place]);
        Fill();
    }

    public void Update() { foreach (var widget in _shown) widget.Update(); }

    private void Fill()
    {
        _edit.Content = _isEditing ? "Listo" : "Editar";
        AutomationProperties.SetName(_edit, _isEditing ? "Terminar de editar los widgets" : "Editar los widgets");
        _place.Children.Clear();
        _shown.Clear();
        foreach (var names in _isEditing ? _order.Select(n => (IReadOnlyList<string>)[n]) : CenterParts.Rows(_order))
        {
            var row = new Grid { ColumnDefinitions = new(names.Count > 1 ? "*,*" : "*"), ColumnSpacing = 8 };
            foreach (var name in names)
            {
                Control part = _isEditing ? Handle(name) : Add(name);
                Grid.SetColumn(part, row.Children.Count);
                row.Children.Add(part);
            }
            _place.Children.Add(row);
        }
        if (_order.Count == 0 && !_isEditing) _place.Children.Add(BarPanel.Text("No hay ninguno puesto. Añádelos con «Editar».", "muted"));
        if (!_isEditing) return;
        foreach (var name in CenterParts.All.Except(_order))
        {
            var add = new Button { Content = $"Añadir {name}", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            add.Click += (_, _) => Save([.. _order, name]);
            _place.Children.Add(add);
        }
    }

    private CenterWidget Add(string name)
    {
        var widget = CenterWidget.Make(name, _weather, _hours24, isEditing: false);
        _shown.Add(widget);
        widget.Update();
        return widget;
    }

    // Al editar, una fila por widget con sus flechas y su cruz; las ciudades del reloj se cambian ahí mismo.
    private Control Handle(string name)
    {
        var (up, down, remove) = (new Button { IsEnabled = _order[0] != name }, new Button { IsEnabled = _order[^1] != name }, new Button());
        BarPanel.MakeSign(up, "M0,6 L4,2 L8,6", $"Subir {name}", "Subir");
        BarPanel.MakeSign(down, "M0,2 L4,6 L8,2", $"Bajar {name}", "Bajar");
        BarPanel.MakeCross(remove, $"Quitar {name}", "Quitar");
        up.Click += (_, _) => Save(CenterParts.Moved(_order, name, -1));
        down.Click += (_, _) => Save(CenterParts.Moved(_order, name, 1));
        remove.Click += (_, _) => Save([.. _order.Where(n => n != name)]);
        var card = new Border { CornerRadius = new(BarPanel.CardCorner), Padding = new(12, 6, 8, 6), Child = BarPanel.Row(BarPanel.Text(name), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { up, down, remove } }) };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("Pressable"));
        if (name != CenterParts.Clocks) return card;
        var clocks = CenterWidget.Make(name, _weather, _hours24, isEditing: true);
        clocks.Update();
        return new StackPanel { Spacing = 4, Children = { card, clocks } };
    }

    private void Save(IReadOnlyList<string> order)
    {
        _order = order;
        DockSettings.Change(Services.DockFile, s => s.CenterWidgets = [.. order]);
        Fill();
    }
}
