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
