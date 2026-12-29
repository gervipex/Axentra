using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Axentra.Dock;

/// <summary>
/// La sombra de algo que cambia de largo muchas veces por segundo. Se desenfoca una sola vez y luego se estira por el centro:
/// la de Avalonia se vuelve a desenfocar en cada fotograma, y en el dock costaba más que todo lo demás junto.
/// </summary>
public sealed class SoftShadow : Control
{
    /// <summary>Hacia abajo, cuánto se difumina, cuánto crece y su color.</summary>
    public readonly record struct Kind(float Down, float Blur, float Spread, Color Color)
    {
        public float Reach => Blur + Spread + Math.Abs(Down) + 1;
    }

    private readonly record struct Shape(Kind Kind, float Radius, float Short, bool IsWide, float Scale);
    private (Shape Shape, SKImage Image)? _made;

    public Kind Look { get; set { if (value == field) return; field = value; InvalidateVisual(); } }
    public double Radius { get; set { if (value == field) return; field = value; InvalidateVisual(); } }

    public SoftShadow() => IsHitTestVisible = false;

    // Lo que no se estira en cada punta.
    private static float End(in Shape shape) => MathF.Ceiling((2 * shape.Kind.Reach + shape.Radius) * shape.Scale);

    public override void Render(DrawingContext context)
    {
        var (width, height) = ((float)Bounds.Width, (float)Bounds.Height);
        if (width < 1 || height < 1 || Look.Color.A == 0) return;
        var shape = new Shape(Look, (float)Math.Min(Radius, Math.Min(width, height) / 2), Math.Min(width, height), width >= height, (float)(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
        if (_made?.Shape != shape) _made = (shape, Draw(shape));
        context.Custom(new Stretch(new Rect(Bounds.Size).Inflate(Look.Reach), _made.Value.Image, (int)End(shape), shape.IsWide, shape.Scale));
    }

    private static SKImage Draw(in Shape shape)
    {
        var (kind, scale, reach) = (shape.Kind, shape.Scale, shape.Kind.Reach);
        var (across, along) = ((int)MathF.Round((shape.Short + 2 * reach) * scale), 2 * (int)End(shape) + 2);
        var (width, height) = shape.IsWide ? (along, across) : (across, along);
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        surface.Canvas.Scale(scale);
        var box = SKRect.Create(reach, reach, width / scale - 2 * reach, height / scale - 2 * reach);
        using var hole = new SKRoundRect(box, shape.Radius);
        surface.Canvas.ClipRoundRect(hole, SKClipOperation.Difference, true); // debajo del cristal no hay sombra
        box.Inflate(kind.Spread, kind.Spread);
        box.Offset(0, kind.Down);
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 0.288675f * kind.Blur + 0.5f); // el mismo que usa Avalonia
        using var paint = new SKPaint { IsAntialias = true, Color = new(kind.Color.R, kind.Color.G, kind.Color.B, kind.Color.A), MaskFilter = blur };
        surface.Canvas.DrawRoundRect(box, shape.Radius + kind.Spread, shape.Radius + kind.Spread, paint);
        return surface.Snapshot();
    }

    private sealed record Stretch(Rect Bounds, SKImage Image, int End, bool IsWide, float Scale) : ICustomDrawOperation
    {
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => other is Stretch stretch && Equals(stretch);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            var (width, height) = ((float)Bounds.Width * Scale, (float)Bounds.Height * Scale);
            var center = IsWide ? new SKRectI(End, Image.Height / 2, End + 2, Image.Height / 2 + 1) : new SKRectI(Image.Width / 2, End, Image.Width / 2 + 1, End + 2);
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * lease.CurrentOpacity)) };
            canvas.Save();
            canvas.Translate((float)Bounds.X, (float)Bounds.Y);
            canvas.Scale(1 / Scale);
            canvas.DrawImageNinePatch(Image, center, SKRect.Create(width, height), SKFilterMode.Linear, paint);
            canvas.Restore();
        }
    }
}
