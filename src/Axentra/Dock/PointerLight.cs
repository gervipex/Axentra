using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>La luz que sigue al ratón por la barra y por el dock. Quieta no gasta nada.</summary>
public sealed class PointerLight : Control
{
    private const double Reach = 150;
    private const double Follow = 26; // cuánto corre detrás del ratón
    private double _x, _goal;
    private bool _isMoving;
    private TimeSpan? _frame;

    /// <summary>Redondeo de lo que alumbra.</summary>
    public double Corner { get; set; }

    public PointerLight()
    {
        (IsHitTestVisible, Opacity) = (false, 0);
        if (Motion.IsEnabled) Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(170) }];
    }

    /// <param name="x">Dónde está el ratón; null si se ha ido.</param>
    public void Move(double? x)
    {
        if (x is not { } at) { Opacity = 0; return; }
        // Al entrar aparece donde está el ratón, no viene desde donde se quedó.
        if (Opacity == 0 || !Motion.IsEnabled) { _x = at; InvalidateVisual(); }
        (_goal, Opacity) = (at, 1);
        if (_isMoving || Math.Abs(_goal - _x) < 0.5) return;
        (_isMoving, _frame) = (true, null);
        Next();
    }

    private void Next()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) { _isMoving = false; return; }
        top.RequestAnimationFrame(now =>
        {
            var seconds = Math.Clamp((now - (_frame ?? now - TimeSpan.FromMilliseconds(16))).TotalSeconds, 0, 0.05);
            _frame = now;
            _x += (_goal - _x) * (1 - Math.Exp(-seconds * Follow));
            _isMoving = Math.Abs(_goal - _x) >= 0.5;
            if (!_isMoving) _x = _goal;
            InvalidateVisual();
            if (_isMoving) Next();
        });
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width < 1) return;
        static Color White(byte alpha) => Color.FromArgb(alpha, 255, 255, 255);
        var brush = new RadialGradientBrush
        {
            Center = new(_x, 0, RelativeUnit.Absolute), GradientOrigin = new(_x, 0, RelativeUnit.Absolute),
            RadiusX = new(Reach, RelativeUnit.Absolute), RadiusY = new(Bounds.Height * 1.25, RelativeUnit.Absolute),
            GradientStops = { new(White(0x70), 0), new(White(0x2B), 0.45), new(White(0), 1) },
        };
        using (context.PushClip(new RoundedRect(new Rect(Bounds.Size), Corner))) context.FillRectangle(brush, new Rect(_x - Reach, 0, 2 * Reach, Bounds.Height));
    }
}

/// <summary>El destello que sale por encima de la barra o del dock al abrir algo o al llegar un aviso. Deja pasar los clics y se va solo. La ventana se hace una vez y se esconde: crearla con cada clic cortaba el movimiento del icono.</summary>
public sealed class ClickFlash : Window
{
    private const double Wide = 760, Tall = 70, Seconds = 0.48;
    private static readonly Dictionary<PixelRect, ClickFlash> Open = [];

    private sealed class Glow : Control
    {
        private long _start;
        private bool _isRunning;
        public Action? Ended { get; set; }

        public void Start()
        {
            _start = Stopwatch.GetTimestamp();
            InvalidateVisual();
            if (_isRunning) return;
            _isRunning = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(Next); // con la ventana ya a la vista
        }

        private void Next() => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ =>
        {
            if (Stopwatch.GetElapsedTime(_start).TotalSeconds >= Seconds) { (_isRunning, _start) = (false, 0); InvalidateVisual(); Ended?.Invoke(); return; }
            InvalidateVisual();
            Next();
        });

        public override void Render(DrawingContext context)
        {
            if (_start == 0) return;
            var t = Math.Clamp(Stopwatch.GetElapsedTime(_start).TotalSeconds / Seconds, 0, 1);
            var strength = t < 0.18 ? t / 0.18 : (1 - t) / 0.82;
            var spread = 1 - Math.Pow(1 - t, 2);
            Color White(double alpha) => Color.FromArgb((byte)(255 * alpha * strength), 255, 255, 255);
            context.FillRectangle(new RadialGradientBrush
            {
                Center = new(Wide / 2, Tall, RelativeUnit.Absolute), GradientOrigin = new(Wide / 2, Tall, RelativeUnit.Absolute),
                RadiusX = new(Wide / 2 * (0.12 + 0.88 * spread), RelativeUnit.Absolute), RadiusY = new(Tall * (0.35 + 0.65 * spread), RelativeUnit.Absolute),
                GradientStops = { new(White(0.7), 0), new(White(0.3), 0.35), new(White(0), 1) },
            }, new Rect(0, 0, Wide, Tall));
        }
    }

    /// <summary>La deja hecha para esa pantalla, y quita las de pantallas que ya no están.</summary>
    public static void Prepare(Core.Monitor screen)
    {
        if (!Motion.IsEnabled || DockHost.IsPlaying) return;
        var area = AreaOf(screen);
        if (Open.TryGetValue(area, out var made) && made._screen == screen) return;
        made?.Close();
        var there = Core.Monitor.All().Select(AreaOf).ToHashSet();
        foreach (var gone in Open.Keys.Where(a => !there.Contains(a)).ToList()) Open[gone].Close();
        var flash = new ClickFlash(screen);
        Open[area] = flash;
        flash.Closed += (_, _) => { if (Open.GetValueOrDefault(area) == flash) Open.Remove(area); };
        flash.Show();
        if (flash.TryGetPlatformHandle()?.Handle is { } handle)
        {
            OpenWindows.MakePanel(handle);
            OpenWindows.LetClicksThrough(handle);
        }
        flash.Hide();
    }

    private static PixelRect AreaOf(Core.Monitor screen) => new(screen.Area.Left, screen.Area.Top, screen.Area.Width, screen.Area.Height);

    /// <param name="x">El centro, en puntos desde la izquierda de la pantalla.</param>
    /// <param name="edge">El borde de arriba de la barra o del dock, en píxeles.</param>
    public static void Show(Core.Monitor screen, double x, int edge)
    {
        if (!Motion.IsEnabled || DockHost.IsPlaying) return;
        Prepare(screen);
        if (!Open.TryGetValue(AreaOf(screen), out var flash)) return;
        flash.Position = new PixelPoint(screen.Area.Left + (int)Math.Round((x - Wide / 2) * screen.Scale), edge - (int)Math.Round(Tall * screen.Scale));
        flash._glow.Start();
        if (!flash.IsVisible) flash.Show();
    }

    private readonly Glow _glow;
    private readonly Core.Monitor _screen;

    private ClickFlash(Core.Monitor screen)
    {
        _screen = screen;
        Title = "Destello de Axentra";
        WindowDecorations = WindowDecorations.None;
        (CanResize, ShowInTaskbar, ShowActivated, Topmost, IsHitTestVisible) = (false, false, false, true, false);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        (Width, Height) = (Wide, Tall);
        Position = new PixelPoint(screen.Area.Left, screen.Area.Top); // así nace con la escala de su pantalla
        Content = _glow = new Glow { Ended = Hide };
        const int styleChanging = 0x7C;
        Win32Properties.AddWndProcHookCallback(this, (nint _, uint message, nint w, nint l, ref bool _) => { if (message == styleChanging) OpenWindows.KeepClicksThrough(w, l); return 0; });
    }
}
