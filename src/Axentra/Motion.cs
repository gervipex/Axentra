using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Styling;

namespace Axentra;

public static class Motion
{
    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint flags);

    /// <summary>Respeta "Efectos de animación" en la accesibilidad de Windows.</summary>
    public static bool IsEnabled { get; } = !SystemParametersInfoW(0x1042, 0, out var on, 0) || on != 0;
}

/// <summary>La pantalla nueva aparece subiendo un poco.</summary>
public sealed class RiseTransition : IPageTransition
{
    public Task Start(Visual? from, Visual? to, bool forward, CancellationToken token)
    {
        if (from is not null) from.IsVisible = false;
        if (to is null) return Task.CompletedTask;
        to.IsVisible = true;
        if (!Motion.IsEnabled) return Task.CompletedTask;
        // Cuanto antes: si llega a pintarse una vez en su sitio, se ve un parpadeo.
        if (ElementComposition.GetElementVisual(to) is not null) Glide.Rise(to);
        else Avalonia.Threading.Dispatcher.UIThread.Post(() => Glide.Rise(to), Avalonia.Threading.DispatcherPriority.Loaded);
        return Task.CompletedTask;
    }
}

/// <summary>Llega enseguida, se pasa un pelo y se asienta.</summary>
public sealed class SpringEasing : Easing
{
    public override double Ease(double progress)
    {
        const double brake = 6.5, swing = 5.2;
        return progress >= 1 ? 1 : 1 - Math.Exp(-brake * progress) * (Math.Cos(swing * progress) + brake / swing * Math.Sin(swing * progress));
    }
}

/// <summary>Mueve algo entero en el hilo que dibuja: aunque el PC esté ocupado abriendo un programa, no da tirones ni vuelve a pintar lo que se mueve.</summary>
public static class Glide
{
    private static readonly Easing Leaving = new SplineEasing(0.4, 0, 0.9, 0.6), Coming = new SplineEasing(0.1, 0.7, 0.2, 1);

    /// <summary>Lo que tarda en apartarse y en volver.</summary>
    public static TimeSpan TimeFor(bool leaves) => TimeSpan.FromMilliseconds(!Motion.IsEnabled ? 1 : leaves ? 130 : 190);

    /// <summary>Empieza desde donde esté, también a medio camino.</summary>
    public static void Move(Visual what, double y, bool leaves) => Move(what, 0, y, leaves, 1);

    /// <param name="speed">1 es la de siempre; 2, el doble de deprisa.</param>
    public static void Move(Visual what, double x, double y, bool leaves, double speed)
    {
        if (ElementComposition.GetElementVisual(what) is not { } visual) return;
        var move = visual.Compositor.CreateVector3DKeyFrameAnimation();
        move.InsertExpressionKeyFrame(0, "this.StartingValue");
        move.InsertKeyFrame(1, new Vector3D(x, y, 0), leaves ? Leaving : Coming);
        move.Duration = TimeFor(leaves) / speed;
        visual.StartAnimation("Translation", move);
    }

    /// <summary>Lo que tarda en entrar o en irse por un lado.</summary>
    public static TimeSpan SlideTime(bool leaves) => TimeSpan.FromMilliseconds(leaves ? 260 : 460);

    /// <summary>Entra desde un lado, o se va por él.</summary>
    public static void Slide(Visual what, double x, bool leaves)
    {
        if (ElementComposition.GetElementVisual(what) is not { } visual) return;
        var move = visual.Compositor.CreateVector3DKeyFrameAnimation();
        if (leaves) move.InsertExpressionKeyFrame(0, "this.StartingValue");
        else move.InsertKeyFrame(0, new Vector3D(x, 0, 0));
        move.InsertKeyFrame(1, leaves ? new Vector3D(x, 0, 0) : default, leaves ? Leaving : Coming);
        move.Duration = SlideTime(leaves);
        visual.StartAnimation("Translation", move);
    }

    /// <summary>Ya está en su sitio nuevo: llega a él desde donde estaba.</summary>
    public static void Shift(Visual what, double from)
    {
        if (ElementComposition.GetElementVisual(what) is not { } visual) return;
        var move = visual.Compositor.CreateVector3DKeyFrameAnimation();
        move.InsertKeyFrame(0, new Vector3D(0, from, 0));
        move.InsertKeyFrame(1, default, Coming);
        move.Duration = TimeSpan.FromMilliseconds(300);
        visual.StartAnimation("Translation", move);
    }

    private static readonly Easing Settling = new SpringEasing();

    /// <summary>Entra subiendo un poco.</summary>
    public static void Rise(Visual what)
    {
        if (ElementComposition.GetElementVisual(what) is not { } visual) return;
        var move = visual.Compositor.CreateVector3DKeyFrameAnimation();
        move.InsertKeyFrame(0, new Vector3D(0, 16, 0));
        move.InsertKeyFrame(1, default, Settling);
        move.Duration = TimeSpan.FromMilliseconds(260);
        visual.StartAnimation("Translation", move);
        Appear(visual, 0, 120);
    }

    /// <summary>Crece hasta su tamaño después de esperar su turno.</summary>
    public static void Grow(Visual what, int wait, double speed = 1)
    {
        if (ElementComposition.GetElementVisual(what) is not { } visual) return;
        const int time = 280;
        const double small = 0.74;
        visual.CenterPoint = new Vector3D(what.Bounds.Width / 2, what.Bounds.Height / 2, 0);
        var grow = visual.Compositor.CreateVector3DKeyFrameAnimation();
        grow.InsertKeyFrame(0, new Vector3D(small, small, 1));
        grow.InsertKeyFrame((float)wait / (wait + time), new Vector3D(small, small, 1));
        grow.InsertKeyFrame(1, new Vector3D(1, 1, 1), Settling);
        grow.Duration = TimeSpan.FromMilliseconds(wait + time) / speed;
        visual.StartAnimation("Scale", grow);
        Appear(visual, wait, 120, speed);
    }

    private static void Appear(CompositionVisual visual, int wait, int time, double speed = 1)
    {
        var show = visual.Compositor.CreateScalarKeyFrameAnimation();
        show.InsertKeyFrame(0, 0);
        if (wait > 0) show.InsertKeyFrame((float)wait / (wait + time), 0);
        show.InsertKeyFrame(1, 1);
        show.Duration = TimeSpan.FromMilliseconds(wait + time) / speed;
        visual.StartAnimation("Opacity", show);
    }
}
