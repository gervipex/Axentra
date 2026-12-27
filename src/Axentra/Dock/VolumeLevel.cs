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
    private const double Shadow = 14, Wide = 230, Tall = 44, Track = 130;
    private static VolumeLevel? _open;

    private readonly BarGlyph _glyph = new(BarDrawing.Loud);
    private readonly Border _fill = new() { Height = 5, CornerRadius = new(2.5), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly FineText _percent = new() { FontWeight = FontWeight.SemiBold, Width = 28, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.4) };
    private readonly Core.Monitor _screen;

    /// <param name="bar">Alto de la barra.</param>
    /// <param name="edge">Borde de arriba de la barra, en píxeles.</param>
    /// <param name="side">Lo que está separada la barra del lado de la pantalla.</param>
    public static void Show((int Percent, bool Muted) level, Core.Monitor screen, int bar, int edge, double side)
    {
        if (_open?._screen != screen)
        {
            _open?.Close();
            _open = new(screen, bar, edge, side);
            _open.Set(level);
            _open.Show();
            var handle = _open.TryGetPlatformHandle()!.Handle;
            OpenWindows.MakePanel(handle);
        }
        _open!.Set(level);
        _open._timer.Stop();
        _open._timer.Start();
    }

    private VolumeLevel(Core.Monitor screen, int bar, int edge, double side)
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
        var glass = new LiquidGlass { Radius = 14 * size, Strength = 0.5, Adapts = true };
        glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("Card"));
        glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        _fill.Bind(Border.BackgroundProperty, this.GetResourceObservable("Ink"));
        var track = new Border { Height = 5, CornerRadius = new(2.5) };
        track.Bind(Border.BackgroundProperty, this.GetResourceObservable("Off"));
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _glyph, new Panel { Width = Track, VerticalAlignment = VerticalAlignment.Center, Children = { track, _fill } }, _percent },
        };
        CrispText.SetScale(row, size * screen.Scale);
        Content = new Panel
        {
            Margin = new(Shadow), Children =
            {
                new Border { CornerRadius = new(14 * size), BoxShadow = BoxShadows.Parse("0 4 12 0 #40000000") }, glass,
                new LayoutTransformControl { LayoutTransform = new ScaleTransform(size, size), Child = new Panel { Width = Wide, Height = Tall, Children = { row } } },
            },
        };
        int Pixels(double value) => (int)Math.Round(value * screen.Scale);
        const double above = 8;
        var place = new PixelRect(screen.Area.Right - Pixels(Width + Math.Max(side, above) - Shadow), edge - Pixels(Height + above - Shadow), Pixels(Width), Pixels(Height));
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
        _glyph.Drawing = level.Muted || level.Percent == 0 ? BarDrawing.Silent : level.Percent < 50 ? BarDrawing.Low : BarDrawing.Loud;
        _fill.Width = Track * level.Percent / 100;
        _fill.Opacity = level.Muted ? 0.4 : 1;
        _percent.Text = $"{level.Percent}";
        Avalonia.Automation.AutomationProperties.SetName(this, level.Muted ? "Volumen silenciado" : $"Volumen {level.Percent} %");
    }
}
