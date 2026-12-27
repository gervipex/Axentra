using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Axentra.Core;

namespace Axentra.Dock;

/// <param name="Missing">Por qué no hay FPS, si Windows no deja leerlos.</param>
public sealed record GameData(FrameReading? Frames, int? Graphics, int? Degrees, int Processor, double MemoryGb, string? Missing = null)
{
    public static GameData Sample { get; } = new(new(144, 6.9, [.. Enumerable.Range(0, 90).Select(i => i == 38 ? 13 : i == 39 ? 9 : 6.9 + Math.Sin(i * 1.7) * 0.5)], 0), 71, 64, 38, 9.4);
}

/// <summary>Los cuatro diseños de los números del juego. Las letras llevan un borde oscuro para leerse sobre cualquier imagen.</summary>
public sealed class GameNumbers : Control
{
    public static readonly StyledProperty<int> DesignProperty = AvaloniaProperty.Register<GameNumbers, int>(nameof(Design), 2);
    public static readonly StyledProperty<double> ZoomProperty = AvaloniaProperty.Register<GameNumbers, double>(nameof(Zoom), 1);
    public static readonly StyledProperty<GameData> DataProperty = AvaloniaProperty.Register<GameNumbers, GameData>(nameof(Data), GameData.Sample);

    static GameNumbers()
    {
        AffectsMeasure<GameNumbers>(DesignProperty, ZoomProperty);
        AffectsRender<GameNumbers>(DesignProperty, ZoomProperty, DataProperty);
    }

    public int Design { get => GetValue(DesignProperty); set => SetValue(DesignProperty, value); }
    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public GameData Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }

    private static readonly IImmutableBrush Green = new ImmutableSolidColorBrush(0xFF5FE0C8), Soft = new ImmutableSolidColorBrush(0xFFD5DAE0), Back = new ImmutableSolidColorBrush(0xB80C1118);
    private static readonly ImmutablePen Outline = new(new ImmutableSolidColorBrush(0xC8000000), 2.4, lineJoin: PenLineJoin.Round), Edge = new(new ImmutableSolidColorBrush(0x2EFFFFFF)),
        Graph = new(Green, 2, lineJoin: PenLineJoin.Round), GraphOutline = new(new ImmutableSolidColorBrush(0x90000000), 4, lineJoin: PenLineJoin.Round);
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    /// <summary>El tamaño no depende de los números, para que no baile al cambiar.</summary>
    private Size Natural => Design switch { 1 => new(98, 36), 3 => new(392, 36), 4 => new(168, 134), _ => new(158, 94) };

    protected override Size MeasureOverride(Size availableSize) => Natural * Zoom;

    // Las letras empiezan en un píxel entero: a medias salen borrosas.
    private double Snap(double at) => Zoom * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) is var dots ? Math.Round(at * dots) / dots : at;

    private double Text(DrawingContext context, string text, double size, double x, double baseline, IBrush brush, bool right = false, bool bold = true, bool outline = true)
    {
        var shaped = new FormattedText(text, Spanish, FlowDirection.LeftToRight, new Typeface(TextElement.GetFontFamily(this), weight: bold ? FontWeight.Bold : FontWeight.SemiBold), size, brush);
        var start = right ? x - shaped.WidthIncludingTrailingWhitespace : x;
        var origin = new Point(Snap(start), Snap(baseline) - shaped.Baseline);
        // El borde y el relleno salen del mismo dibujo: así casan, y la letra no se ve hueca ni con dientes.
        if (outline && shaped.BuildGeometry(origin) is { } shape)
        {
            context.DrawGeometry(null, Outline, shape);
            context.DrawGeometry(brush, null, shape);
        }
        else context.DrawText(shaped, origin);
        return start + shaped.WidthIncludingTrailingWhitespace;
    }

    public override void Render(DrawingContext context)
    {
        using var scale = context.PushTransform(Matrix.CreateScale(Zoom, Zoom));
        var data = Data;
        var fps = data.Frames is { } frames ? $"{frames.Fps}" : "—";
        var graphics = data.Graphics is { } used ? $"{used}" : "—";
        switch (Design)
        {
            case 1:
                Text(context, "FPS", 13, Text(context, fps, 26, 4, 27, Brushes.White) + 6, 27, Soft);
                break;
            case 3:
                context.DrawRectangle(Back, Edge, new Rect(0.5, 0.5, 391, 35), 17.5, 17.5);
                Text(context, "FPS", 13, 62, 23, Soft, outline: false, bold: false);
                Text(context, fps, 15, 56, 23, Brushes.White, right: true, outline: false);
                Pair(context, "GPU", $"{graphics} %", 106, 182);
                Pair(context, "CPU", $"{data.Processor} %", 200, 276);
                Pair(context, "RAM", $"{data.MemoryGb.ToString("0.0", Spanish)} GB", 294, 378);
                break;
            case 4:
                Text(context, fps, 46, 164, 42, Brushes.White, right: true);
                Text(context, "FPS", 14, 164, 60, Soft, right: true);
                if (data.Missing is { } reason) Text(context, reason, 13, 164, 88, Soft, right: true, bold: false);
                DrawHistory(context, new Rect(8, 68, 156, 34), data.Frames?.History ?? []);
                Text(context, $"GPU {graphics} %   CPU {data.Processor} %", 14, 164, 124, Brushes.White, right: true, bold: false);
                break;
            default:
                Row(context, 0, "FPS", fps, "", data.Frames is { } now ? now.Milliseconds.ToString("0.0", Spanish) : null, "ms");
                if (data.Missing is { } why) Text(context, why, 11, 77, 17, Soft, bold: false);
                Row(context, 1, "GPU", graphics, "%", data.Degrees?.ToString(), "°C");
                Row(context, 2, "CPU", $"{data.Processor}", "%", null, "");
                Row(context, 3, "RAM", data.MemoryGb.ToString("0.0", Spanish), "GB", null, "");
                break;
        }
    }

    private void Pair(DrawingContext context, string name, string value, double left, double right)
    {
        Text(context, name, 13, left, 23, Soft, outline: false, bold: false);
        Text(context, value, 14, right, 23, Brushes.White, right: true, outline: false);
    }

    private void Row(DrawingContext context, int row, string name, string value, string unit, string? second, string secondUnit)
    {
        var baseline = 17 + row * 23;
        Text(context, name, 14, 4, baseline, Green);
        Text(context, value, 16, 74, baseline, Brushes.White, right: true);
        Text(context, unit, 11, 77, baseline, Soft);
        if (second is null) return;
        Text(context, second, 16, 131, baseline, Brushes.White, right: true);
        Text(context, secondUnit, 11, 134, baseline, Soft);
    }

    // Cada pico hacia abajo es un tirón.
    private void DrawHistory(DrawingContext context, Rect area, IReadOnlyList<double> times)
    {
        if (times.Count < 2) return;
        var usual = times.Order().ElementAt(times.Count / 2);
        var line = new StreamGeometry();
        using (var draw = line.Open())
            for (var i = 0; i < times.Count; i++)
            {
                var point = new Point(area.X + area.Width * i / (times.Count - 1), area.Y + area.Height * Math.Clamp(0.3 * times[i] / Math.Max(usual, 0.1), 0, 1));
                if (i == 0) draw.BeginFigure(point, false); else draw.LineTo(point);
            }
        context.DrawGeometry(null, GraphOutline, line);
        context.DrawGeometry(null, Graph, line);
    }
}
