using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Controls;

/// <param name="At">Sitio en la gráfica, de 0 a 1.</param>
public readonly record struct SlowMark(double At, SlowKind Kind);

/// <param name="Values">Seguidos de izquierda a derecha; null donde no se miró.</param>
/// <param name="Ticks">Letreros de abajo, con su sitio de 0 a 1.</param>
/// <param name="TimeAt">La hora que se enseña bajo el cursor.</param>
public sealed record SlowPicture(IReadOnlyList<double?> Values, IReadOnlyList<SlowMark> Marks, IReadOnlyList<(double At, string Text)> Ticks, Func<double, string> TimeAt);

/// <summary>Cuánto ha trabajado el PC a lo largo del día, con un punto donde fue lento.</summary>
public class SlowChart : Control
{
    public static readonly StyledProperty<SlowPicture?> PictureProperty = AvaloniaProperty.Register<SlowChart, SlowPicture?>(nameof(Picture));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<SlowChart, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<SlowChart, IBrush?>(nameof(GridBrush));
    public static readonly StyledProperty<IBrush?> TextBrushProperty = AvaloniaProperty.Register<SlowChart, IBrush?>(nameof(TextBrush));
    public static readonly StyledProperty<IBrush?> CpuBrushProperty = AvaloniaProperty.Register<SlowChart, IBrush?>(nameof(CpuBrush));
    public static readonly StyledProperty<IBrush?> MemoryBrushProperty = AvaloniaProperty.Register<SlowChart, IBrush?>(nameof(MemoryBrush));
    public static readonly StyledProperty<IBrush?> DiskBrushProperty = AvaloniaProperty.Register<SlowChart, IBrush?>(nameof(DiskBrush));

    public SlowPicture? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public IBrush? CpuBrush { get => GetValue(CpuBrushProperty); set => SetValue(CpuBrushProperty, value); }
    public IBrush? MemoryBrush { get => GetValue(MemoryBrushProperty); set => SetValue(MemoryBrushProperty, value); }
    public IBrush? DiskBrush { get => GetValue(DiskBrushProperty); set => SetValue(DiskBrushProperty, value); }

    private double? _pointerX;

    static SlowChart() => AffectsRender<SlowChart>(PictureProperty, StrokeProperty, GridBrushProperty, TextBrushProperty, CpuBrushProperty, MemoryBrushProperty, DiskBrushProperty);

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

    private FormattedText Text(string text) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, TextBrush);

    public override void Render(DrawingContext context)
    {
        const double top = 10, below = 26, dot = 5.5;
        var (width, height) = (Bounds.Width, Bounds.Height - top - below);
        if (Picture is not { } picture || width <= 0 || height <= 0) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // recibe el cursor en toda el área
        var floor = Math.Round(top + height) + 0.5;
        context.DrawLine(new Pen(GridBrush, 1), new Point(0, floor), new Point(width, floor));
        foreach (var (at, name) in picture.Ticks)
        {
            var label = Text(name);
            context.DrawText(label, new Point(Math.Clamp(at * width - label.Width / 2, 0, Math.Max(0, width - label.Width)), floor + 8));
        }

        var values = picture.Values;
        if (values.Count < 2) return;
        double X(int i) => (i + 0.5) / values.Count * width;
        Point At(int i) => new(X(i), floor - height * Math.Clamp((values[i] ?? 0) / 100, 0, 1));
        for (var from = 0; from < values.Count; from++)
        {
            if (values[from] is null) continue;
            var to = from;
            while (to + 1 < values.Count && values[to + 1] is not null) to++;
            Draw(from, to);
            from = to;
        }

        foreach (var mark in picture.Marks)
        {
            var index = Near((int)(mark.At * values.Count));
            var place = new Point(mark.At * width, index is { } i ? At(i).Y : floor);
            var brush = mark.Kind switch { SlowKind.Cpu => CpuBrush, SlowKind.Memory => MemoryBrush, _ => DiskBrush };
            context.DrawEllipse(brush, new Pen(Brushes.White, 2), place, dot, dot);
        }

        if (_pointerX is not { } x || x < 0 || x > width || Near((int)(x / width * values.Count)) is not { } under) return;
        var point = At(under);
        context.DrawLine(new Pen(GridBrush, 1), new Point(point.X, top), new Point(point.X, floor));
        context.DrawEllipse(Stroke, null, point, 4, 4);
        var tip = Text($"{picture.TimeAt((under + 0.5) / values.Count)}  ·  {values[under]:0} %");
        context.DrawText(tip, new Point(point.X + 9 + tip.Width > width ? point.X - 9 - tip.Width : point.X + 9, 0));

        void Draw(int from, int to)
        {
            // Un solo dato suelto se ve como una raya corta.
            var ends = (Left: from == to ? X(from) - 1.5 : X(from), Right: from == to ? X(from) + 1.5 : X(to));
            StreamGeometry Path(bool isArea)
            {
                var path = new StreamGeometry();
                using var draw = path.Open();
                draw.BeginFigure(new Point(ends.Left, isArea ? floor : At(from).Y), isArea);
                for (var i = from; i <= to; i++) draw.LineTo(from == to ? new Point(ends.Right, At(i).Y) : At(i));
                if (isArea) draw.LineTo(new Point(ends.Right, floor));
                draw.EndFigure(isArea);
                return path;
            }
            if (Stroke is ISolidColorBrush { Color: var color }) context.DrawGeometry(new SolidColorBrush(color, 0.14), null, Path(true));
            context.DrawGeometry(null, new Pen(Stroke, 2, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round), Path(false));
        }

        // El dato más cercano, si hay alguno al lado.
        int? Near(int index)
        {
            for (var away = 0; away <= 3; away++)
                foreach (var i in (int[])[index - away, index + away])
                    if (i >= 0 && i < values.Count && values[i] is not null) return i;
            return null;
        }
    }
}
