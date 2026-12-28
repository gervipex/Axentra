using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>El nivel del volumen al girar la rueda sobre la barra de cristal. Se va solo y deja pasar los clics.</summary>
public sealed class VolumeLevel : Window
{
    private const double Shadow = 14, Around = 8, Wide = 240, Tall = 38 + 2 * Around;
    private static VolumeLevel? _open;

    private readonly SoundBar _level = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.4) };
    private readonly Core.Monitor _screen;

    /// <param name="bar">Alto de la barra.</param>
    /// <param name="edge">Borde de arriba de la barra, en píxeles.</param>
    /// <param name="middle">Centro del altavoz de la barra, en píxeles. Null si no está.</param>
    public static void Show((int Percent, bool Muted) level, Core.Monitor screen, int bar, int edge, int? middle)
    {
        if (_open?._screen != screen)
        {
            _open?.Close();
            _open = new(screen, bar, edge, middle);
            _open.Set(level);
            _open.Show();
            var handle = _open.TryGetPlatformHandle()!.Handle;
            OpenWindows.MakePanel(handle);
        }
        _open!.Set(level);
        _open._timer.Stop();
        _open._timer.Start();
    }

    private VolumeLevel(Core.Monitor screen, int bar, int edge, int? middle)
    {
        _screen = screen;
        var size = BarPanel.SizeFor(bar);
        Title = "Volumen de Axentra";
        WindowDecorations = WindowDecorations.None;
        (CanResize, ShowInTaskbar, ShowActivated, Topmost, IsHitTestVisible) = (false, false, false, true, false);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        (Width, Height) = (Wide * size + 2 * Shadow, Tall * size + 2 * Shadow);
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));
        Position = new PixelPoint(screen.Area.Left, screen.Area.Top); // así nace con la escala de su pantalla
        var glass = new LiquidGlass { Radius = BarPanel.Corner * size, Strength = BarPanel.Cover, Adapts = true };
        glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("Card"));
        glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        CrispText.SetScale(_level, size * screen.Scale);
        Content = new Panel
        {
            Margin = new(Shadow), Children =
            {
                new Border { CornerRadius = new(BarPanel.Corner * size), BoxShadow = BoxShadows.Parse("0 4 12 0 #40000000") }, glass,
                new LayoutTransformControl { LayoutTransform = new ScaleTransform(size, size), Child = new Border { Width = Wide, Height = Tall, Padding = new(Around), Child = _level } },
            },
        };
        int Pixels(double value) => (int)Math.Round(value * screen.Scale);
        const double above = 6, aside = 8;
        var last = screen.Area.Right - Pixels(Width + aside - Shadow);
        var left = middle is { } center ? Math.Clamp(center - Pixels(Width / 2), screen.Area.Left, last) : last;
        var place = new PixelRect(left, edge - Pixels(Height + above - Shadow), Pixels(Width), Pixels(Height));
        Position = place.Position;
        glass.Behind = Backdrop.Capture(place);
        if (glass.Behind is { } behind) RequestedThemeVariant = behind.Light < 0.55 ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        _timer.Tick += (_, _) => Close();
        Closed += (_, _) =>
        {
            _timer.Stop();
            if (_open == this) _open = null;
        };
    }

    private void Set((int Percent, bool Muted) level)
    {
        _level.Show(level.Percent, level.Muted);
        Avalonia.Automation.AutomationProperties.SetName(this, level.Muted ? "Volumen silenciado" : $"Volumen {level.Percent} %");
    }
}
