using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Axentra.Controls;

/// <summary>
/// En lo que va reducido, como la barra de cristal, las letras acabarían midiendo 11,6 píxeles y saldrían borrosas:
/// se les da el tamaño con el que en la pantalla miden píxeles enteros, y nunca menos de los que hacen falta para leerse.
/// </summary>
public static class CrispText
{
    private const double Smallest = 12;

    /// <summary>Píxeles de la pantalla por cada unidad de lo que hay dentro. 0 si no hace falta ajustar nada.</summary>
    public static readonly AttachedProperty<double> ScaleProperty = AvaloniaProperty.RegisterAttached<TextBlock, Control, double>("Scale", inherits: true);
    private static readonly AttachedProperty<double> DesignedProperty = AvaloniaProperty.RegisterAttached<TextBlock, TextBlock, double>("Designed");

    static CrispText() => ScaleProperty.Changed.AddClassHandler<TextBlock>((text, _) =>
    {
        // El tamaño que heredan no se sabe hasta que están en su ventana.
        text.AttachedToVisualTree -= OnAttached;
        text.AttachedToVisualTree += OnAttached;
        if (TopLevel.GetTopLevel(text) is not null) Fit(text);
    });

    /// <summary>En todas las ventanas y globos: sin los flecos de color de ClearType, que ensucian las letras sobre el cristal.</summary>
    public static void Start() => Control.LoadedEvent.AddClassHandler<TopLevel>((window, _) =>
    {
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.Antialias);
        TextOptions.SetBaselinePixelAlignment(window, BaselinePixelAlignment.Aligned);
        window.InvalidateVisual();
    });

    public static void SetScale(Control inside, double scale) => inside.SetValue(ScaleProperty, scale);

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e) => Fit((TextBlock)sender!);

    private static void Fit(TextBlock text)
    {
        var scale = text.GetValue(ScaleProperty);
        if (scale <= 0) return;
        if (text.GetValue(DesignedProperty) is not (> 0 and var designed)) text.SetValue(DesignedProperty, designed = text.FontSize);
        text.SetCurrentValue(TextBlock.FontSizeProperty, SizeFor(designed, scale));
    }

    public static double SizeFor(double designed, double scale) => Math.Max(Math.Min(Smallest, Math.Ceiling(designed)), Math.Ceiling(designed * scale - 0.1)) / scale;
}
