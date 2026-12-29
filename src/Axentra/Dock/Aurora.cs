using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Los colores del borde de la barra Aurora: salen del fondo de escritorio.</summary>
public static class Aurora
{
    public const int Parts = WallpaperColor.Most;

    /// <summary>De izquierda a derecha.</summary>
    public static Color[] Colors { get; private set; } = Make(null);
    /// <summary>Los mismos, para el cristal: rojo, verde y azul de 0 a 1.</summary>
    public static float[] Floats { get; private set; } = Flatten(Colors);

    public static bool Set(WallpaperColor from)
    {
        var next = Make(from);
        if (next.SequenceEqual(Colors)) return false;
        (Colors, Floats) = (next, Flatten(next));
        return true;
    }

    private static Color[] Make(WallpaperColor? from) => [.. (from ?? new()).ForEdge().Select(c => Color.FromRgb(c.R, c.G, c.B))];
    private static float[] Flatten(Color[] colors) => [.. colors.SelectMany(c => new[] { c.R / 255f, c.G / 255f, c.B / 255f })];

    /// <summary>El color del borde en ese punto, de 0 a 1.</summary>
    public static Color At(double across)
    {
        var at = Math.Clamp(across, 0, 1) * (Parts - 1);
        var (a, b, t) = (Colors[(int)at], Colors[Math.Min((int)at + 1, Parts - 1)], at - (int)at);
        byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * t);
        return Color.FromRgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }
}

/// <summary>La luz que sigue al ratón por la barra Aurora. Quieta no gasta nada.</summary>
public sealed class AuroraLight : Control
{
    private const double Reach = 130;
    private double _x;

    public AuroraLight()
    {
        (IsHitTestVisible, Opacity) = (false, 0);
        if (Motion.IsEnabled) Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(300) }];
    }

    /// <param name="x">Dónde está el ratón; null si se ha ido.</param>
    public void Move(double? x)
    {
        Opacity = x is null ? 0 : 1;
        if (x is not { } at || Math.Abs(at - _x) < 0.5) return;
        _x = at;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width < 1) return;
        var area = new Rect(_x - Reach, 0, 2 * Reach, Bounds.Height);
        Color Shade(double at, byte alpha) { var c = Aurora.At((_x + at) / Bounds.Width); return Color.FromArgb(alpha, c.R, c.G, c.B); }
        var brush = new RadialGradientBrush
        {
            Center = new(_x, 0, RelativeUnit.Absolute), GradientOrigin = new(_x, 0, RelativeUnit.Absolute),
            RadiusX = new(Reach, RelativeUnit.Absolute), RadiusY = new(Bounds.Height * 1.05, RelativeUnit.Absolute),
            GradientStops = { new(Shade(0, 0xD8), 0), new(Shade(0, 0x74), 0.5), new(Shade(0, 0), 1) },
        };
        context.FillRectangle(brush, area);
    }
}

/// <summary>El destello que sale por encima de la barra Aurora al abrir algo o al llegar un aviso. Deja pasar los clics y se va solo.</summary>
public sealed class AuroraFlash : Window
{
    private const double Wide = 760, Tall = 70, Seconds = 0.9;
    private static readonly Dictionary<PixelRect, AuroraFlash> Open = [];

    private sealed class Glow(Color color) : Control
    {
        private long _start;
        public Action? Ended { get; set; }

        public void Start()
        {
            _start = Stopwatch.GetTimestamp();
            Next();
        }

        private void Next() => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ =>
        {
            if (Stopwatch.GetElapsedTime(_start).TotalSeconds >= Seconds) { Ended?.Invoke(); return; }
            InvalidateVisual();
            Next();
        });

        public override void Render(DrawingContext context)
        {
            if (_start == 0) return;
            var t = Math.Clamp(Stopwatch.GetElapsedTime(_start).TotalSeconds / Seconds, 0, 1);
            var strength = t < 0.25 ? t / 0.25 : (1 - t) / 0.75;
            var spread = 1 - Math.Pow(1 - t, 2);
            Color Shade(double alpha) => Color.FromArgb((byte)(255 * alpha * strength), color.R, color.G, color.B);
            context.FillRectangle(new RadialGradientBrush
            {
                Center = new(Wide / 2, Tall, RelativeUnit.Absolute), GradientOrigin = new(Wide / 2, Tall, RelativeUnit.Absolute),
                RadiusX = new(Wide / 2 * (0.12 + 0.88 * spread), RelativeUnit.Absolute), RadiusY = new(Tall * (0.35 + 0.65 * spread), RelativeUnit.Absolute),
                GradientStops = { new(Color.FromArgb((byte)(150 * strength), 255, 255, 255), 0), new(Shade(0.45), 0.35), new(Shade(0), 1) },
            }, new Rect(0, 0, Wide, Tall));
        }
    }

    /// <param name="x">El centro, en puntos desde la izquierda de la pantalla.</param>
    /// <param name="edge">El borde de arriba de la barra, en píxeles.</param>
    public static void Show(Core.Monitor screen, double x, int edge)
    {
        if (!Motion.IsEnabled || DockHost.IsPlaying) return;
        var area = new PixelRect(screen.Area.Left, screen.Area.Top, screen.Area.Width, screen.Area.Height);
        if (Open.TryGetValue(area, out var old)) old.Close();
        var flash = new AuroraFlash(screen, x, edge);
        Open[area] = flash;
        flash.Closed += (_, _) => { if (Open.GetValueOrDefault(area) == flash) Open.Remove(area); };
        flash.Show();
        if (flash.TryGetPlatformHandle()?.Handle is not { } handle) return;
        OpenWindows.MakePanel(handle);
        OpenWindows.LetClicksThrough(handle);
        flash._glow.Start();
    }

    private readonly Glow _glow;

    private AuroraFlash(Core.Monitor screen, double x, int edge)
    {
        Title = "Destello de Axentra";
        WindowDecorations = WindowDecorations.None;
        (CanResize, ShowInTaskbar, ShowActivated, Topmost, IsHitTestVisible) = (false, false, false, true, false);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        (Width, Height) = (Wide, Tall);
        Position = new PixelPoint(screen.Area.Left, screen.Area.Top); // así nace con la escala de su pantalla
        Position = new PixelPoint(screen.Area.Left + (int)Math.Round((x - Wide / 2) * screen.Scale), edge - (int)Math.Round(Tall * screen.Scale));
        Content = _glow = new Glow(Aurora.At(x / (screen.Area.Width / screen.Scale))) { Ended = Close };
        const int styleChanging = 0x7C;
        Win32Properties.AddWndProcHookCallback(this, (nint _, uint message, nint w, nint l, ref bool _) => { if (message == styleChanging) OpenWindows.KeepClicksThrough(w, l); return 0; });
    }
}
