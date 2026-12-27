using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Axentra.Controls;

/// <summary>
/// Texto dibujado con el contorno de cada letra, como los iconos. En una ventana transparente, las letras que prepara Windows salen gruesas y con dientes:
/// sus bordes están pensados para un fondo opaco.
/// </summary>
public sealed class FineText : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        var scale = (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) * (this.TransformToVisual((Visual?)TopLevel.GetTopLevel(this) ?? this)?.M22 ?? 1);
        var start = this.TranslatePoint(default, (Visual?)TopLevel.GetTopLevel(this) ?? this)?.Y * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) ?? 0;
        var y = origin.Y;
        foreach (var line in TextLayout.TextLines)
        {
            // La base de las letras cae en un píxel entero: así no se reparte entre dos filas.
            var floor = (Math.Round(start + (y + line.Baseline) * scale) - start) / scale;
            var x = origin.X + line.Start;
            foreach (var run in line.TextRuns)
            {
                if (run is ShapedTextRun shaped)
                {
                    if (shaped.GlyphRun.BuildGeometry() is { } outline)
                    {
                        var at = shaped.GlyphRun.BaselineOrigin;
                        using (context.PushTransform(Matrix.CreateTranslation(x - at.X, floor - at.Y))) context.DrawGeometry(shaped.Properties?.ForegroundBrush ?? Foreground, null, outline);
                    }
                    x += shaped.Size.Width;
                }
                else if (run is DrawableTextRun other)
                {
                    other.Draw(context, new Point(x, floor - other.Baseline));
                    x += other.Size.Width;
                }
            }
            y += line.Height;
        }
    }
}
