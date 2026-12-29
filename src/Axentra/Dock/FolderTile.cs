using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Axentra.Dock;

/// <summary>Una carpeta del lanzador: base de cristal con sus primeros nueve iconos en pequeño.</summary>
public sealed class FolderTile : Control
{
    public static readonly StyledProperty<IReadOnlyList<LazyIcon>?> IconsProperty = AvaloniaProperty.Register<FolderTile, IReadOnlyList<LazyIcon>?>(nameof(Icons));
    public IReadOnlyList<LazyIcon>? Icons { get => GetValue(IconsProperty); set => SetValue(IconsProperty, value); }

    private static readonly IBrush Base = new LinearGradientBrush
    {
        StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative),
        GradientStops = { new(Color.Parse("#66FFFFFF"), 0), new(Color.Parse("#38FFFFFF"), 1) },
    };
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.Parse("#66FFFFFF")));
    private static readonly IBrush Empty = new SolidColorBrush(Color.Parse("#40FFFFFF"));

    static FolderTile() => AffectsRender<FolderTile>(IconsProperty, BoundsProperty);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IconsProperty) return;
        foreach (var icon in change.GetOldValue<IReadOnlyList<LazyIcon>?>() ?? []) icon.PropertyChanged -= OnIcon;
        if (this.GetVisualParent() is not null) foreach (var icon in Icons ?? []) icon.PropertyChanged += OnIcon;
    }

    // Los iconos duran más que la pantalla: al irse deja de escucharlos.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        foreach (var icon in Icons ?? []) { icon.PropertyChanged -= OnIcon; icon.PropertyChanged += OnIcon; }
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var icon in Icons ?? []) icon.PropertyChanged -= OnIcon;
    }

    private void OnIcon(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        const int perRow = 3;
        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0) return;
        // Los iconos de alrededor dejan aire dentro de su cuadro: la base, también.
        var box = new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side).Deflate(side * 0.05);
        context.DrawRectangle(Base, Edge, new RoundedRect(box.Deflate(0.5), box.Width * 0.235));
        var (border, gap) = (box.Width * 0.14, box.Width * 0.05);
        var small = (box.Width - 2 * border - (perRow - 1) * gap) / perRow;
        using var options = context.PushRenderOptions(new() { BitmapInterpolationMode = Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality });
        foreach (var (icon, i) in (Icons ?? []).Take(perRow * perRow).Select((icon, i) => (icon, i)))
        {
            var at = new Rect(box.X + border + i % perRow * (small + gap), box.Y + border + i / perRow * (small + gap), small, small);
            if (icon.Image is { } image) context.DrawImage(image, at);
            else context.DrawRectangle(Empty, null, new RoundedRect(at, small * 0.24));
        }
    }
}
