using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Axentra.Controls;

/// <summary>Línea del último minuto con el valor bajo el cursor. Mide un porcentaje o, con IsRate, una velocidad.</summary>
public class LineChart : Control
{
    public const int Capacity = 60;

    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<LineChart, IReadOnlyList<double>?>(nameof(Values));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<LineChart, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<LineChart, IBrush?>(nameof(GridBrush));
    public static readonly StyledProperty<IBrush?> TextBrushProperty = AvaloniaProperty.Register<LineChart, IBrush?>(nameof(TextBrush));

    public IReadOnlyList<double>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    public static readonly StyledProperty<bool> IsRateProperty = AvaloniaProperty.Register<LineChart, bool>(nameof(IsRate));
    /// <summary>Los valores son bytes por segundo y la escala se adapta al más alto.</summary>
    public bool IsRate { get => GetValue(IsRateProperty); set => SetValue(IsRateProperty, value); }

    private double? _pointerX;

    static LineChart() => AffectsRender<LineChart>(ValuesProperty, StrokeProperty, GridBrushProperty, TextBrushProperty);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointerX = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointerX = null;
        InvalidateVisual();
    }

    private FormattedText Text(string text) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 11, TextBrush);

    public override void Render(DrawingContext context)
    {
        const double top = 8, bottom = 8;
        double right = IsRate ? 70 : 38;
        // Con la red casi parada, un mínimo evita que cualquier paquete parezca un pico.
        var maximum = IsRate ? Math.Max(12_500, Values?.DefaultIfEmpty().Max() ?? 0) : 100;
        string Label(double value) => IsRate ? Core.Format.BitRate(value) : $"{value:0} %";
        var (width, height) = (Bounds.Width - right, Bounds.Height - top - bottom);
        if (width <= 0 || height <= 0) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // recibe el cursor en toda el área

        var grid = new Pen(GridBrush, 1);
        foreach (var level in IsRate ? [0, 1] : new[] { 0, 0.5, 1 })
        {
            var y = Math.Round(top + height * (1 - level)) + 0.5;
            context.DrawLine(grid, new Point(0, y), new Point(width, y));
            var label = Text(Label(level * maximum));
            context.DrawText(label, new Point(width + 6, y - label.Height / 2));
        }

        if (Values is not { Count: > 1 } values) return;
        var step = width / (Capacity - 1);
        var start = width - step * (values.Count - 1);
        Point At(int i) => new(start + i * step, top + height * (1 - Math.Clamp(values[i] / maximum, 0, 1)));

        var line = new StreamGeometry();
        using (var draw = line.Open())
        {
            draw.BeginFigure(At(0), false);
            for (var i = 1; i < values.Count; i++) draw.LineTo(At(i));
            draw.EndFigure(false);
        }
        if (Stroke is ISolidColorBrush { Color: var color })
        {
            var area = new StreamGeometry();
            using (var draw = area.Open())
            {
                draw.BeginFigure(new Point(start, top + height), true);
                for (var i = 0; i < values.Count; i++) draw.LineTo(At(i));
                draw.LineTo(new Point(width, top + height));
                draw.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(color, 0.14), null, area);
        }
        context.DrawGeometry(null, new Pen(Stroke, 2, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round), line);

        if (_pointerX is not { } x || x < start || x > width) return;
        var index = Math.Clamp((int)Math.Round((x - start) / step), 0, values.Count - 1);
        var point = At(index);
        context.DrawLine(grid, new Point(point.X, top), new Point(point.X, top + height));
        context.DrawEllipse(Stroke, null, point, 4, 4);
        var tip = Text(Label(values[index]));
        var tipX = point.X + 8 + tip.Width > width ? point.X - 8 - tip.Width : point.X + 8;
        context.DrawText(tip, new Point(tipX, Math.Clamp(point.Y - tip.Height - 4, 0, top + height - tip.Height)));
    }
}
