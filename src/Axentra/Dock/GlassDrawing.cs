using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Axentra.Core;
using SkiaSharp;

namespace Axentra.Dock;

/// <summary>Una muestra de un cristal de la barra: el de verdad, en pequeño, sobre el fondo de este PC.</summary>
public sealed class GlassDrawing : Panel
{
    private const int Wide = 148, Tall = 74, Bar = 27, Detail = 2;
    public static readonly StyledProperty<Bitmap?> SceneProperty = AvaloniaProperty.Register<GlassDrawing, Bitmap?>(nameof(Scene));
    public static readonly StyledProperty<GlassKind?> KindProperty = AvaloniaProperty.Register<GlassDrawing, GlassKind?>(nameof(Kind));

    public Bitmap? Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public GlassKind? Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private readonly Image _view = new() { Stretch = Stretch.Fill };
    private readonly LiquidGlass _glass = new() { Height = Bar, VerticalAlignment = VerticalAlignment.Bottom, Radius = 0, Rim = 1, IsStrip = true };
    private readonly StackPanel _icons = new() { Orientation = Orientation.Horizontal, Spacing = 5, Height = Bar, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Border _clock = new() { Width = 22, Height = 4, CornerRadius = new(2), Margin = new(0, 0, 9, (Bar - 4) / 2.0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };

    public GlassDrawing()
    {
        (Width, Height, ClipToBounds) = (Wide, Tall, true);
        foreach (var color in new uint[] { 0xFF6E8FE8, 0xFF3DB8A5, 0xFFF2B658, 0xFFF48BA8 }) _icons.Children.Add(new Border { Width = 13, Height = 13, CornerRadius = new(3.5), Background = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center });
        Children.AddRange([_view, _glass, _icons, _clock]);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if ((change.Property == SceneProperty || change.Property == KindProperty) && Scene is { } scene && Kind is { } kind) Draw(scene, kind);
    }

    /// <summary>Lo que cuesta hacer: el trozo de fondo y ese trozo desenfocado como el cristal.</summary>
    private sealed record Made(Bitmap View, SKImage Sample, double Light);

    // Se guardan mientras el fondo sea el mismo: al volver a entrar salen ya hechas.
    private static Bitmap? _scene;
    private static readonly Dictionary<GlassKind, Task<Made?>> Ready = [];
    private static Task<SKImage?> _near = Task.FromResult<SKImage?>(null);

    private async void Draw(Bitmap scene, GlassKind kind)
    {
        if (_scene != scene)
        {
            _scene = scene;
            Ready.Clear();
            _near = Task.Run(() => Near(scene));
        }
        if (!Ready.TryGetValue(kind, out var making)) Ready[kind] = making = Make(_near, kind);
        try { if (await making is { } made && Scene == scene && Kind == kind) Show(made, kind); }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException) { Services.Log.Write($"Error al dibujar la muestra de {kind.Name}: {e.Message}"); }
    }

    // La parte de abajo del fondo, que es la que queda detrás de la barra, de cerca.
    private static SKImage? Near(Bitmap scene)
    {
        using var stream = new MemoryStream();
        scene.Save(stream);
        stream.Position = 0;
        using var full = SKImage.FromEncodedData(stream);
        if (full is null) return null;
        const double part = 0.62;
        var (width, height) = (Wide * Detail, Tall * Detail);
        var (w, h) = ((float)(full.Width * part), (float)(full.Width * part * Tall / Wide));
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.DrawImage(full, SKRect.Create((full.Width - w) / 2, full.Height - h, w, h), new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return surface.Snapshot();
    }

    private static async Task<Made?> Make(Task<SKImage?> cut, GlassKind kind)
    {
        if (await cut is not { } near) return null;
        return await Task.Run(() =>
        {
            using var data = near.Encode(SKEncodedImageFormat.Png, 100);
            // Aquí todo es más pequeño, y el desenfoque también.
            const float share = 0.4f;
            var tall = Bar * Detail;
            using var strip = near.Subset(SKRectI.Create(0, near.Height - tall, near.Width, tall));
            using var plain = strip.ToRasterImage(true);
            var sample = Backdrop.Soften(plain, kind.Smaller * kind.Blur * share);
            return new Made(new Bitmap(data.AsStream()), sample, new Backdrop(sample, default).Light);
        });
    }

    private void Show(Made made, GlassKind kind)
    {
        _view.Source = made.View;
        _glass.Sample = made.Sample;
        var isDark = kind.IsDark ?? made.Light < 0.55;
        (_glass.Look, _glass.Strength) = (kind.Look, kind.Strength(0.22));
        _glass.Tint = Color.Parse(isDark ? "#171C24" : "#F7F9FC");
        _clock.Background = new SolidColorBrush(isDark ? Colors.White : Color.Parse("#171C24"), 0.92);
    }
}
