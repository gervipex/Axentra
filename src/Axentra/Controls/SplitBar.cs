using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Axentra.Controls;

/// <param name="Color">El color del tema que lleva.</param>
/// <param name="Share">De 0 a 1.</param>
public sealed record BarPart(string Color, double Share);

/// <summary>Una barra repartida en trozos de color; lo que falta hasta el final queda libre.</summary>
public sealed class SplitBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<BarPart>?> PartsProperty = AvaloniaProperty.Register<SplitBar, IReadOnlyList<BarPart>?>(nameof(Parts));
    public IReadOnlyList<BarPart>? Parts { get => GetValue(PartsProperty); set => SetValue(PartsProperty, value); }

    static SplitBar() => AffectsRender<SplitBar>(PartsProperty);
    public SplitBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        const double gap = 2, least = 3;
        var (wide, tall) = (Bounds.Width, Bounds.Height);
        IBrush? Find(string key) => this.TryFindResource(key, ActualThemeVariant, out var found) ? found as IBrush : null;
        using var clip = context.PushClip(new RoundedRect(new Rect(0, 0, wide, tall), tall / 2));
        context.DrawRectangle(Find("Groove"), null, new Rect(0, 0, wide, tall));
        var at = 0.0;
        foreach (var part in Parts ?? [])
        {
            var size = Math.Max(least, wide * part.Share);
            context.DrawRectangle(Find(part.Color), null, new Rect(at, 0, Math.Max(1, size - gap), tall));
            at += size;
        }
    }
}

/// <summary>El punto de color de cada trozo, junto a su nombre.</summary>
public sealed class Dot : Control
{
    public static readonly StyledProperty<string?> KeyProperty = AvaloniaProperty.Register<Dot, string?>(nameof(Key));
    public string? Key { get => GetValue(KeyProperty); set => SetValue(KeyProperty, value); }

    /// <summary>Redondeo de las esquinas; sin decir nada es un círculo.</summary>
    public double? Corner { get; set; }

    static Dot() => AffectsRender<Dot>(KeyProperty);
    public Dot() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        if (Key is { } key && this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush) context.DrawRectangle(brush, null, new RoundedRect(new Rect(Bounds.Size), Corner ?? Bounds.Width / 2));
    }
}
