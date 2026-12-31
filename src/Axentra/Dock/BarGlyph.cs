using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Axentra.Dock;

/// <summary>Dibujo de 16 × 16 de la barra superior: trazos finos y partes rellenas.</summary>
public sealed record BarDrawing(string Lines, string Solids = "")
{
    public Geometry Trace { get; } = Geometry.Parse(Lines);
    public Geometry? Fill { get; } = Solids.Length > 0 ? Geometry.Parse(Solids) : null;

    private const string Speaker = "M1.6,6.2 H3.6 L7,3.3 V12.7 L3.6,9.8 H1.6 Z";
    public static BarDrawing Wifi { get; } = new("M1.6,6.4 A9.4,9.4 0 0 1 14.4,6.4 M4,9.1 A5.9,5.9 0 0 1 12,9.1", "M8,14 L5.8,11.5 A3.2,3.2 0 0 1 10.2,11.5 Z");
    public static BarDrawing Cable { get; } = new("M8,5.8 V8 M3.8,10.2 V8 H12.2 V10.2", "M6.4,1.6 H9.6 A0.8,0.8 0 0 1 10.4,2.4 V5 A0.8,0.8 0 0 1 9.6,5.8 H6.4 A0.8,0.8 0 0 1 5.6,5 V2.4 A0.8,0.8 0 0 1 6.4,1.6 Z M2.2,10.2 H5.4 A0.8,0.8 0 0 1 6.2,11 V13.6 A0.8,0.8 0 0 1 5.4,14.4 H2.2 A0.8,0.8 0 0 1 1.4,13.6 V11 A0.8,0.8 0 0 1 2.2,10.2 Z M10.6,10.2 H13.8 A0.8,0.8 0 0 1 14.6,11 V13.6 A0.8,0.8 0 0 1 13.8,14.4 H10.6 A0.8,0.8 0 0 1 9.8,13.6 V11 A0.8,0.8 0 0 1 10.6,10.2 Z");
    public static BarDrawing Silent { get; } = new(Speaker + " M10.2,6.2 L13.8,9.8 M13.8,6.2 L10.2,9.8", Speaker);
    public static BarDrawing Low { get; } = new(Speaker + " M9.6,6 A3.2,3.2 0 0 1 9.6,10", Speaker);
    public static BarDrawing Loud { get; } = new(Speaker + " M9.6,6 A3.2,3.2 0 0 1 9.6,10 M11.8,4 A6,6 0 0 1 11.8,12", Speaker);
    public static BarDrawing Controls { get; } = new("M4,2.3 H12 A2.2,2.2 0 0 1 12,6.7 H4 A2.2,2.2 0 0 1 4,2.3 Z", "F0 M4.2,3.2 A1.3,1.3 0 1 1 4.19,3.2 Z M4,8.7 H12 A2.8,2.8 0 0 1 12,14.3 H4 A2.8,2.8 0 0 1 4,8.7 Z M11.8,10.1 A1.4,1.4 0 1 0 11.81,10.1 Z");
    public static BarDrawing Search { get; } = new("M6.8,2 A4.8,4.8 0 1 1 6.79,2 Z M10.4,10.4 L14,14");
    public static BarDrawing Start { get; } = new("M1,1", "M2.4,1.4 H7.4 V7.4 H1.4 V2.4 A1,1 0 0 1 2.4,1.4 Z M8.6,1.4 H13.6 A1,1 0 0 1 14.6,2.4 V7.4 H8.6 Z M1.4,8.6 H7.4 V14.6 H2.4 A1,1 0 0 1 1.4,13.6 Z M8.6,8.6 H14.6 V13.6 A1,1 0 0 1 13.6,14.6 H8.6 Z");
    public static BarDrawing Mission { get; } = new("M2.8,2.2 H8.4 A1.2,1.2 0 0 1 9.6,3.4 V7 A1.2,1.2 0 0 1 8.4,8.2 H2.8 A1.2,1.2 0 0 1 1.6,7 V3.4 A1.2,1.2 0 0 1 2.8,2.2 Z M12.4,4.4 H13.4 A1.2,1.2 0 0 1 14.6,5.6 V7 A1.2,1.2 0 0 1 13.4,8.2 H12.4 M2.8,11 H5.6 V13.8 H2.8 A1.2,1.2 0 0 1 1.6,12.6 V11 M8.6,11 H13.4 A1.2,1.2 0 0 1 14.6,12.2 V12.6 A1.2,1.2 0 0 1 13.4,13.8 H8.6 Z");
    public static BarDrawing Axentra { get; } = new("M2.8,13.4 L8,2.6 L13.2,13.4", "M8,9.4 A1.5,1.5 0 1 1 7.99,9.4 Z");
    public static BarDrawing Power { get; } = new("M8,2 V7.4 M4.8,4.1 A5.4,5.4 0 1 0 11.2,4.1");
    public static BarDrawing Bell { get; } = new("M3.2,11.4 C4.4,10.2 4.2,8.6 4.4,6.6 A3.6,3.6 0 0 1 11.6,6.6 C11.8,8.6 11.6,10.2 12.8,11.4 Z M8,1.8 V3 M6.6,13.6 A1.6,1.6 0 0 0 9.4,13.6");
    public static BarDrawing Play { get; } = new("M4.6,3 L12.6,8 L4.6,13 Z", "M4.6,3 L12.6,8 L4.6,13 Z");
    public static BarDrawing Pause { get; } = new("M5.2,3.4 V12.6 M10.8,3.4 V12.6", "M4.2,3 H6.2 V13 H4.2 Z M9.8,3 H11.8 V13 H9.8 Z");
    public static BarDrawing Next { get; } = new("M3.4,3.6 L10.2,8 L3.4,12.4 Z M12.6,3.4 V12.6", "M3.4,3.6 L10.2,8 L3.4,12.4 Z");
    public static BarDrawing Previous { get; } = new("M12.6,3.6 L5.8,8 L12.6,12.4 Z M3.4,3.4 V12.6", "M12.6,3.6 L5.8,8 L12.6,12.4 Z");
    public static BarDrawing Note { get; } = new("M6.2,11.8 V3.8 L12.4,2.6 V10.6", "M4.6,10 A1.8,1.8 0 1 1 4.59,10 Z M10.8,8.8 A1.8,1.8 0 1 1 10.79,8.8 Z");
    public static BarDrawing Copied { get; } = new("M6.6,5.2 H12 A1.4,1.4 0 0 1 13.4,6.6 V12.6 A1.4,1.4 0 0 1 12,14 H6.6 A1.4,1.4 0 0 1 5.2,12.6 V6.6 A1.4,1.4 0 0 1 6.6,5.2 Z M2.9,10.4 A1.4,1.4 0 0 1 2.6,9.6 V3.4 A1.4,1.4 0 0 1 4,2 H9.4 A1.4,1.4 0 0 1 10.4,2.5");
    public static BarDrawing Sun { get; } = new("M8,5.2 A2.8,2.8 0 1 1 7.99,5.2 Z M8,1.5 V2.8 M8,13.2 V14.5 M1.5,8 H2.8 M13.2,8 H14.5 M3.4,3.4 L4.3,4.3 M11.7,11.7 L12.6,12.6 M12.6,3.4 L11.7,4.3 M4.3,11.7 L3.4,12.6");
    public static BarDrawing Microphone { get; } = new("M3.6,7.6 A4.4,4.4 0 0 0 12.4,7.6 M8,12 V14.2", "M8,1.6 A2.2,2.2 0 0 1 10.2,3.8 V7.2 A2.2,2.2 0 0 1 5.8,7.2 V3.8 A2.2,2.2 0 0 1 8,1.6 Z");
    public static BarDrawing Camera { get; } = new("M10.8,7 L14.2,4.8 V11.2 L10.8,9", "M3.2,4 H9.2 A1.6,1.6 0 0 1 10.8,5.6 V10.4 A1.6,1.6 0 0 1 9.2,12 H3.2 A1.6,1.6 0 0 1 1.6,10.4 V5.6 A1.6,1.6 0 0 1 3.2,4 Z");
    public static BarDrawing More { get; } = new("M4,6.2 L8,10 L12,6.2");
    public static BarDrawing Bluetooth { get; } = new("M4.6,5.2 L11,10.8 L8,13.8 V2.2 L11,5.2 L4.6,10.8");
}

public sealed class BarGlyph : Control
{
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<BarGlyph, IBrush?>(nameof(Ink));
    public static readonly StyledProperty<BarDrawing?> DrawingProperty = AvaloniaProperty.Register<BarGlyph, BarDrawing?>(nameof(Drawing));

    static BarGlyph() => AffectsRender<BarGlyph>(InkProperty, DrawingProperty);

    /// <param name="ink">Null para el color de las letras del tema.</param>
    public BarGlyph(BarDrawing drawing, IBrush? ink = null)
    {
        (Drawing, Width, Height, VerticalAlignment) = (drawing, 16, 16, Avalonia.Layout.VerticalAlignment.Center);
        if (ink is null) this.Bind(InkProperty, this.GetResourceObservable("Ink")); else Ink = ink;
    }

    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public BarDrawing? Drawing { get => GetValue(DrawingProperty); set => SetValue(DrawingProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Drawing is not { } drawing) return;
        using var _ = context.PushTransform(Matrix.CreateScale(Bounds.Width / 16, Bounds.Height / 16));
        if (drawing.Fill is { } fill) context.DrawGeometry(Ink, null, fill);
        context.DrawGeometry(null, new Pen(Ink, 1.35, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), drawing.Trace);
    }

    /// <summary>El icono de otra app en grises, para que no destaque entre los de la barra.</summary>
    public static Bitmap WithoutColor(Bitmap picture)
    {
        var size = picture.PixelSize;
        var pixels = new byte[size.Width * size.Height * 4];
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var copy = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var frame = copy.Lock()) picture.CopyPixels(frame);
            copy.CopyPixels(new PixelRect(size), pinned.AddrOfPinnedObject(), pixels.Length, size.Width * 4);
            for (var i = 0; i < pixels.Length; i += 4) pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)(0.11 * pixels[i] + 0.59 * pixels[i + 1] + 0.3 * pixels[i + 2]);
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pinned.AddrOfPinnedObject(), size, new Vector(96, 96), size.Width * 4);
        }
        finally { pinned.Free(); }
    }
}
