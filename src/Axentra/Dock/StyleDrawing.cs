using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Axentra.Dock;

/// <summary>Una pantalla en pequeño con uno de los dos estilos puesto, sobre el fondo de este PC.</summary>
public sealed class StyleDrawing : Control
{
    public static readonly StyledProperty<IImage?> SceneProperty = AvaloniaProperty.Register<StyleDrawing, IImage?>(nameof(Scene));
    public static readonly StyledProperty<bool> IsBarProperty = AvaloniaProperty.Register<StyleDrawing, bool>(nameof(IsBar));
    public static readonly StyledProperty<bool> FloatsProperty = AvaloniaProperty.Register<StyleDrawing, bool>(nameof(Floats));

    static StyleDrawing() => AffectsRender<StyleDrawing>(SceneProperty, IsBarProperty, FloatsProperty);

    public IImage? Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public bool IsBar { get => GetValue(IsBarProperty); set => SetValue(IsBarProperty, value); }
    /// <summary>La barra, separada del borde.</summary>
    public bool Floats { get => GetValue(FloatsProperty); set => SetValue(FloatsProperty, value); }

    private static readonly IImmutableBrush Clear = new ImmutableSolidColorBrush(0x70FFFFFF), Ink = new ImmutableSolidColorBrush(0xF0FFFFFF), Paper = new ImmutableSolidColorBrush(0xF2F7F9FC), Lines = new ImmutableSolidColorBrush(0xFFD3DAE3), Shade = new ImmutableSolidColorBrush(0x30000000);
    private static readonly ImmutablePen Rim = new(new ImmutableSolidColorBrush(0x90FFFFFF), 0.8);
    private static readonly IImmutableBrush[] Icons = [.. new uint[] { 0xFF6E8FE8, 0xFF3DB8A5, 0xFFF2B658, 0xFFF48BA8, 0xFFA992FA, 0xFFE8734A, 0xFF5B6B80 }.Select(c => new ImmutableSolidColorBrush(c))];

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        if (Scene is { Size: { Width: > 0, Height: > 0 } size } scene)
        {
            var scale = Math.Max(width / size.Width, height / size.Height);
            var (w, h) = (width / scale, height / scale);
            context.DrawImage(scene, new Rect((size.Width - w) / 2, (size.Height - h) / 2, w, h), new Rect(0, 0, width, height));
        }
        Window(context, new Rect(width * 0.24, height * 0.2, width * 0.52, height * 0.5));
        if (IsBar) DrawBar(context, width, height, Floats);
        else DrawMac(context, width, height);
    }

    private static void Window(DrawingContext context, Rect area)
    {
        context.DrawRectangle(Shade, null, area.Inflate(1.5).Translate(new(0, 2)), 9, 9);
        context.DrawRectangle(Paper, null, area, 8, 8);
        for (var row = 0; row < 3; row++) context.DrawRectangle(Lines, null, new Rect(area.X + 14, area.Y + 22 + row * 14, (area.Width - 28) * (1 - row * 0.22), 5), 2.5, 2.5);
    }

    private static void DrawMac(DrawingContext context, double width, double height)
    {
        const double top = 13, side = 20, gap = 6, pad = 6;
        context.FillRectangle(Clear, new Rect(0, 0, width, top));
        foreach (var (left, wide) in new[] { (8.0, 6.0), (19, 20), (44, 14), (63, 14), (82, 14) }) Dash(context, left, top / 2, wide);
        foreach (var (right, wide) in new[] { (8.0, 22.0), (36, 6), (47, 6), (58, 6) }) Dash(context, width - right - wide, top / 2, wide);
        var dock = new Rect(0, 0, Icons.Length * (side + gap) - gap + 2 * pad, side + 2 * pad).WithX((width - Icons.Length * (side + gap) + gap) / 2 - pad).WithY(height - side - 2 * pad - 7);
        context.DrawRectangle(Clear, Rim, dock, 10, 10);
        for (var i = 0; i < Icons.Length; i++) context.DrawRectangle(Icons[i], null, new Rect(dock.X + pad + i * (side + gap), dock.Y + pad, side, side), 5.5, 5.5);
    }

    private static void DrawBar(DrawingContext context, double width, double height, bool floats)
    {
        const double tall = 21, side = 12, gap = 8;
        var lift = floats ? 6 : 0;
        var y = height - tall - lift;
        if (floats) context.DrawRectangle(Clear, Rim, new Rect(lift, y, width - 2 * lift, tall), 8, 8);
        else
        {
            context.FillRectangle(Clear, new Rect(0, y, width, tall));
            context.DrawLine(Rim, new(0, y), new(width, y));
        }
        var x = (width - Icons.Length * (side + gap) + gap) / 2;
        for (var i = 0; i < Icons.Length; i++) context.DrawRectangle(Icons[i], null, new Rect(x + i * (side + gap), y + (tall - side) / 2, side, side), 3.5, 3.5);
        Dash(context, 10 + lift, y + tall / 2, 24);
        foreach (var (right, wide) in new[] { (10.0, 22.0), (38, 6), (49, 6), (60, 6) }) Dash(context, width - lift - right - wide, y + tall / 2, wide);
    }

    private static void Dash(DrawingContext context, double x, double middle, double wide) => context.DrawRectangle(Ink, null, new Rect(x, middle - 2, wide, 4), 2, 2);
}
