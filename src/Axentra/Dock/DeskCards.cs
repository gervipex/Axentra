using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Una tarjeta de cristal sobre el fondo de pantalla.</summary>
public abstract class DeskCardWindow : DeskWindow
{
    protected const double Wide = 290;
    private readonly LiquidGlass _glass;

    protected DeskCardWindow(string title, Control content, WidgetSettings settings, Func<WidgetSettings, IDeskPlace> part) : this(title, MakeGlass(), content, settings, part) { }

    private DeskCardWindow(string title, LiquidGlass glass, Control content, WidgetSettings settings, Func<WidgetSettings, IDeskPlace> part)
        : base(title, new Panel { Width = Wide, Background = Brushes.Transparent, Children = { glass, new Border { Padding = new(18, 15), Child = content } } }, settings, part)
    {
        _glass = glass;
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));
        Backdrop.Changed += Match;
        Closed += (_, _) => Backdrop.Changed -= Match;
    }

    private static LiquidGlass MakeGlass()
    {
        var glass = new LiquidGlass { FollowsWallpaper = true, SeesThrough = true, Adapts = true, Radius = 16, Strength = BarPanel.Cover, Surface = Surface.Panel };
        glass.Bind(LiquidGlass.PlainProperty, glass.GetResourceObservable("Card"));
        glass.Bind(LiquidGlass.TintProperty, glass.GetResourceObservable("GlassTint"));
        return glass;
    }

    // Letras claras u oscuras según el trozo de fondo que le toca.
    private void Match() => Avalonia.Threading.Dispatcher.UIThread.Post(OnPlaced);

    protected override void OnPlaced()
    {
        if (Materials.Variant(Surface.Panel) is { } chosen) RequestedThemeVariant = chosen;
        else if (Screens.ScreenFromPoint(Position) is { } screen) RequestedThemeVariant = Backdrop.VariantFor(new(Position, PixelSize.FromSize(new Size(Width, Height), screen.Scaling)), screen.Bounds);
        _glass.InvalidateVisual(); // enseña lo que tiene detrás en su sitio nuevo
    }

    /// <summary>A la izquierda, una debajo de otra.</summary>
    protected static (int X, int Y) AtLeft(Core.Monitor screen, double down) =>
        (screen.Area.Left + (int)((40 + Wide / 2) * screen.Scale), screen.Area.Top + (int)(((screen.Area.Bottom - screen.Area.Top) / 6 / screen.Scale + down) * screen.Scale));

    protected static FineText Text(string text, double size, FontWeight weight, double opacity = 1) =>
        new() { Text = text, FontSize = size, FontWeight = weight, Opacity = opacity, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
}

/// <summary>Una raya que se llena.</summary>
public sealed class ShareLine : Control
{
    private int _percent;

    public int Percent { get => _percent; set { if (value == _percent) return; _percent = value; InvalidateVisual(); } }

    public override void Render(DrawingContext context)
    {
        if (!this.TryFindResource("Ink", ActualThemeVariant, out var found) || found is not IBrush ink) return;
        var (wide, tall) = (Bounds.Width, Bounds.Height);
        using (context.PushOpacity(0.25)) context.DrawRectangle(ink, null, new Rect(0, 0, wide, tall), tall / 2, tall / 2);
        if (_percent > 0) context.DrawRectangle(ink, null, new Rect(0, 0, Math.Max(tall, wide * _percent / 100), tall), tall / 2, tall / 2);
    }
}

/// <summary>El procesador, la memoria y el disco de Windows.</summary>
public sealed class PcCard : DeskCardWindow
{
    private static readonly string[] Names = ["Procesador", "Memoria", "Disco"];
    private readonly List<(ShareLine Line, FineText Text)> _rows = [];

    public PcCard(WidgetSettings settings) : this(settings, new() { Spacing = 9 }) { }

    private PcCard(WidgetSettings settings, StackPanel body) : base("Estado del PC de Axentra", body, settings, s => s.Pc)
    {
        body.Children.Add(Text("Tu PC", 15, FontWeight.Bold));
        foreach (var name in Names)
        {
            var (line, percent) = (new ShareLine { Height = 6, VerticalAlignment = VerticalAlignment.Center }, Text("", 13, FontWeight.SemiBold));
            percent.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(line, 1);
            Grid.SetColumn(percent, 2);
            body.Children.Add(new Grid { ColumnDefinitions = new("78,*,40"), ColumnSpacing = 8, Children = { Text(name, 13, FontWeight.SemiBold), line, percent } });
            _rows.Add((line, percent));
        }
    }

    protected override (int X, int Y) FirstPlace(Core.Monitor screen) => AtLeft(screen, 0);

    public void Update(WidgetSettings settings, IReadOnlyList<int>? percents)
    {
        Settings = settings;
        for (var i = 0; percents is not null && i < _rows.Count; i++) (_rows[i].Line.Percent, _rows[i].Text.Text) = (percents[i], $"{percents[i]} %");
        Settle(false);
    }
}

/// <summary>El tiempo de ahora y de los próximos días.</summary>
public sealed class WeatherCard : DeskCardWindow
{
    private readonly Avalonia.Controls.Shapes.Path _sky = Sign(44);
    private readonly FineText _degrees = Text("", 34, FontWeight.Bold), _detail = Text("", 13, FontWeight.SemiBold, 0.9);
    private readonly Avalonia.Controls.Primitives.UniformGrid _days = new() { Rows = 1, Margin = new(0, 12, 0, 0) };
    private (WeatherNow?, City?, bool)? _shown;

    public WeatherCard(WidgetSettings settings) : this(settings, new()) { }

    private WeatherCard(WidgetSettings settings, StackPanel body) : base("El tiempo en el escritorio de Axentra", body, settings, s => s.Weather)
    {
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _degrees, _detail } };
        Grid.SetColumn(texts, 1);
        body.Children.AddRange([new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14, Children = { _sky, texts } }, _days]);
    }

    private static Avalonia.Controls.Shapes.Path Sign(double side)
    {
        var sign = new Avalonia.Controls.Shapes.Path { Width = side, Height = side, Stretch = Stretch.Uniform, StrokeThickness = side > 30 ? 2 : 1.5, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        sign.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, sign.GetResourceObservable("Ink"));
        return sign;
    }

    protected override (int X, int Y) FirstPlace(Core.Monitor screen) => AtLeft(screen, 160);

    public void Update(WidgetSettings settings, Weather weather)
    {
        Settings = settings;
        var state = (weather.Now, weather.City, weather.HasFailed);
        var isOther = state != _shown;
        if (isOther) Write(weather);
        _shown = state;
        Settle(isOther);
    }

    private void Write(Weather weather)
    {
        _sky.Data = Geometry.Parse(Icons.ForSky(weather.Now?.Sky ?? Sky.Partly, weather.Now?.IsDay ?? true));
        _degrees.IsVisible = _days.IsVisible = weather.Now is not null;
        _days.Children.Clear();
        if (weather.Now is not { } now)
        {
            _detail.Text = weather.City is null ? "Elige tu ciudad en la barra" : weather.HasFailed ? "No se ha podido leer" : "Leyendo el tiempo…";
            return;
        }
        _degrees.Text = $"{now.Degrees}°";
        _detail.Text = $"{WeatherService.NameOf(now.Sky)}, {weather.City?.Name}";
        foreach (var day in now.Days)
        {
            var name = day == now.Days[0] ? "Hoy" : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(day.Date.ToString("ddd", CultureInfo.CurrentCulture).TrimEnd('.'));
            var sign = Sign(20);
            sign.Data = Geometry.Parse(Icons.ForSky(day.Sky, true));
            var column = new StackPanel { Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, Children = { Text(name, 12.5, FontWeight.SemiBold), sign, Text($"{day.Highest}°", 13, FontWeight.SemiBold) } };
            foreach (var part in column.Children) part.HorizontalAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetName(column, $"{name}: {WeatherService.NameOf(day.Sky)}, {day.Highest}°");
            _days.Children.Add(column);
        }
    }
}

/// <summary>Pone y quita las tarjetas. Solo lee el PC si la suya se ve y no se está jugando.</summary>
public sealed class DeskCards
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(3), DiskPause = TimeSpan.FromMinutes(2);
    private WidgetSettings _settings = new();
    private Weather? _weather;
    private PcCard? _pc;
    private WeatherCard? _sky;
    private SystemMonitor? _monitor;
    private DateTime _read, _diskRead;
    private int _disk;

    public bool ShowsWeather => _settings.Weather.Enabled;

    public void Apply(WidgetSettings settings, Weather weather)
    {
        bool Goes(DeskCard now, DeskCard before) => !now.Enabled || now.Locked != before.Locked;
        if (Goes(settings.Pc, _settings.Pc)) { _pc?.Close(); (_pc, _monitor) = (null, null); }
        if (Goes(settings.Weather, _settings.Weather)) { _sky?.Close(); _sky = null; }
        (_settings, _weather) = (settings, weather);
        if (settings.Pc.Enabled)
        {
            var isNew = _pc is null;
            _pc ??= new(settings);
            _pc.Update(settings, isNew ? Read() : null);
            _pc.Place();
            _pc.Show();
        }
        if (settings.Weather.Enabled)
        {
            _sky ??= new(settings);
            _sky.Update(settings, weather);
            _sky.Place();
            _sky.Show();
        }
    }

    public void Tick()
    {
        if (_pc is not null)
        {
            IReadOnlyList<int>? percents = null;
            if (DateTime.UtcNow - _read > Pause && !DockHost.IsPlaying)
            {
                _read = DateTime.UtcNow;
                if (_pc.IsSeen) percents = Read();
            }
            _pc.Update(_settings, percents);
        }
        if (_sky is not null && _weather is not null) _sky.Update(_settings, _weather);
    }

    private int[] Read()
    {
        if (DateTime.UtcNow - _diskRead > DiskPause)
        {
            _diskRead = DateTime.UtcNow;
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
                _disk = Share(drive.TotalSize - drive.TotalFreeSpace, drive.TotalSize);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        var memory = SystemMonitor.Memory();
        return [(int)Math.Round((_monitor ??= new()).CpuPercent()), Share(memory.UsedBytes, memory.TotalBytes), _disk];
    }

    private static int Share(long used, long all) => all <= 0 ? 0 : (int)Math.Round(100.0 * used / all);
}
