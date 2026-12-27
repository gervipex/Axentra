using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Lo que dibuja la fecha y la hora, en el escritorio y en su página. Solo se vuelve a dibujar cuando cambia algo.</summary>
public sealed class DateDrawing : Control
{
    private const double Air = 14;
    private static readonly FontFamily Round = new("avares://Axentra/Assets/Letras#Axentra Redonda"), Mac = new("fonts:Inter#Inter");
    private static GlyphTypeface? _cut;
    public static readonly StyledProperty<WidgetSettings?> SettingsProperty = AvaloniaProperty.Register<DateDrawing, WidgetSettings?>(nameof(Settings));
    /// <summary>Para la muestra de su página, con el clima y el procesador de mentira.</summary>
    public WidgetSettings? Settings { get => GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SettingsProperty || Settings is not { } wanted) return;
        (SkyText, Processor) = ("24° DESPEJADO", 12);
        Show(wanted, DateTime.Now);
    }

    private WidgetSettings _settings = new();
    private readonly List<(Geometry Shape, Matrix At)> _shapes = [];
    private Size _size;
    private string _shown = "";

    public string? SkyText { get; set; }
    public int? Processor { get; set; }

    /// <summary>Carga la copia de Anurati. Devuelve false si no la hay o no es una letra.</summary>
    public static bool LoadCut(string file, bool again = false)
    {
        if (_cut is not null && !again) return true;
        try
        {
            if (!File.Exists(file)) return false;
            using var stream = new MemoryStream(File.ReadAllBytes(file));
            if (!Read(stream, out var face)) return false;
            _cut = face;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { Services.Log.Write($"No se ha podido leer la letra: {e.Message}"); return false; }
    }

    private static int _loaded;

    private static bool Read(Stream stream, out GlyphTypeface? face)
    {
        var letters = new EmbeddedFontCollection(new Uri($"fonts:AxentraPropia{_loaded++}"), new Uri("avares://Axentra/Assets/Letras"));
        return letters.TryAddGlyphTypeface(stream, out face) && face is not null;
    }

    /// <summary>Pone al día lo que se ve. Si nada ha cambiado no hace nada.</summary>
    /// <returns>Si ha cambiado de tamaño.</returns>
    public bool Show(WidgetSettings settings, DateTime now)
    {
        List<(string Text, bool IsDay)> lines = [];
        if (settings.Day) lines.Add((settings.DayText(now), true));
        if (settings.Date) lines.Add((WidgetSettings.DateText(now), false));
        if (settings.Time) lines.Add((settings.TimeText(now), false));
        if (settings.Sky && SkyText is { } sky) lines.Add((sky, false));
        if (settings.Processor && Processor is { } used) lines.Add(($"CPU {used} %", false));
        var shown = $"{string.Join('|', lines)} {settings.Letters} {settings.Size} {settings.Color} {settings.Clear} {_loaded}";
        if (shown == _shown) return false;
        (_shown, _settings) = (shown, settings);
        var before = _size;
        Arrange(lines, settings);
        InvalidateVisual();
        if (_size == before) return false;
        InvalidateMeasure();
        return true;
    }

    private void Arrange(List<(string Text, bool IsDay)> lines, WidgetSettings settings)
    {
        _shapes.Clear();
        var tall = 64 * settings.Size / 100.0;
        var rows = new List<(List<(Geometry, Matrix)> Shapes, double Width, double Height)>();
        foreach (var (text, isDay) in lines) rows.Add(isDay ? Day(text, tall, settings.Letters) : Line(text, tall * 0.432, settings.Letters));
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Width);
        var y = Air;
        // Las medidas son las del adorno de Rainmeter que se tomó de modelo.
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (i > 0) y += tall * (lines[i - 1].IsDay ? 0.61 : 0.75);
            foreach (var (shape, at) in row.Shapes) _shapes.Add((shape, at * Matrix.CreateTranslation(Air + (width - row.Width) / 2, y)));
            y += row.Height;
        }
        _size = new(Math.Ceiling(width + 2 * Air), Math.Ceiling(y + Air));
    }

    // Con Anurati cada letra lleva el hueco que trae de fábrica más uno fijo, como en Rainmeter. Con las demás, el hueco es el que se ve.
    private static (List<(Geometry, Matrix)>, double, double) Day(string text, double tall, string letters)
    {
        var (shapes, x, gap) = (new List<(Geometry, Matrix)>(), 0.0, tall * (letters != WidgetSettings.Cut ? 0.3 : _cut is null ? 0.62 : 0.493));
        foreach (var letter in text)
        {
            var (shape, left, wide, scale, top) = Letter(letter, letters);
            shapes.Add((shape, Matrix.CreateTranslation(-left, -top) * Matrix.CreateScale(tall * scale, tall * scale) * Matrix.CreateTranslation(x, 0)));
            x += wide * tall * scale + gap;
        }
        return (shapes, Math.Max(0, x - gap), tall);
    }

    private static (Geometry Shape, double Left, double Width, double Scale, double Top) Letter(char letter, string letters)
    {
        if (letters == WidgetSettings.Cut && _cut is not { } cut)
        {
            var (own, width) = OwnLetters.Of(letter);
            return (own, 0, width, 0.01, 0);
        }
        const double size = 100;
        Geometry? Shape(char which)
        {
            if (letters != WidgetSettings.Cut) return Written(which.ToString(), size, letters, true).BuildGeometry(default);
            return _cut!.CharacterToGlyphMap.TryGetGlyph(which, out var glyph) ? new GlyphRun(_cut, size, which.ToString().AsMemory(), new ushort[] { glyph }, new Point(0, size)).BuildGeometry() : null;
        }
        // La altura es la de la E, que no sobresale: así la O y la S redondas no bailan.
        var (capital, shape) = (Shape('E')?.Bounds ?? new(0, 0, size, size), Shape(letter));
        if (shape is null) return (new StreamGeometry(), 0, size / 2, 1 / size, 0);
        if (letters == WidgetSettings.Cut && _cut!.CharacterToGlyphMap.TryGetGlyph(letter, out var known) && _cut.TryGetHorizontalGlyphAdvance(known, out var advance))
            return (shape, 0, advance * size / _cut.Metrics.DesignEmHeight, 1 / capital.Height, capital.Top);
        return (shape, shape.Bounds.Left, shape.Bounds.Width, 1 / capital.Height, capital.Top);
    }

    private static FormattedText Written(string text, double size, string letters, bool isDay) => new(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(letters == WidgetSettings.Mac ? Mac : Round, weight: letters == WidgetSettings.Mac && !isDay ? FontWeight.SemiBold : FontWeight.Bold), size, Brushes.White);

    private static (List<(Geometry, Matrix)>, double, double) Line(string text, double size, string letters)
    {
        var (shapes, x) = (new List<(Geometry, Matrix)>(), 0.0);
        var (letterGap, wordGap) = (size * (letters == WidgetSettings.Mac ? 0.08 : 0), Written(" ", size, letters, false).WidthIncludingTrailingWhitespace);
        var height = Written("E", size, letters, false).BuildGeometry(default)?.Bounds ?? new(0, 0, size, size);
        foreach (var word in text.Split(' '))
        {
            foreach (var letter in word)
            {
                var one = Written(letter.ToString(), size, letters, false);
                if (one.BuildGeometry(default) is { } shape) shapes.Add((shape, Matrix.CreateTranslation(x, -height.Top)));
                x += one.WidthIncludingTrailingWhitespace + letterGap;
            }
            x += wordGap;
        }
        return (shapes, x - wordGap - letterGap, height.Height);
    }

    protected override Size MeasureOverride(Size available) => _size;

    public override void Render(DrawingContext context)
    {
        var color = Color.TryParse(_settings.Color, out var chosen) ? chosen : Color.Parse(WidgetSettings.DefaultColor);
        var brush = new SolidColorBrush(color, 1 - Math.Clamp(_settings.Clear, 0, 90) / 100.0);
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        foreach (var (shape, at) in _shapes) using (context.PushTransform(at)) context.DrawGeometry(brush, null, shape);
    }
}
