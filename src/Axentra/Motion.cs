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
    private static readonly Animation Rise = new()
    {
        Duration = TimeSpan.FromMilliseconds(240),
        Easing = new CubicEaseOut(),
        FillMode = FillMode.None,
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d), new Setter(TranslateTransform.YProperty, 18d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d), new Setter(TranslateTransform.YProperty, 0d) } },
        },
    };

    public async Task Start(Visual? from, Visual? to, bool forward, CancellationToken token)
    {
        if (from is not null) from.IsVisible = false;
        if (to is null) return;
        to.IsVisible = true;
        if (Motion.IsEnabled) await Rise.RunAsync(to, token);
    }
}

/// <summary>Mueve algo entero en el hilo que dibuja: aunque el PC esté ocupado abriendo un programa, no da tirones ni vuelve a pintar lo que se mueve.</summary>
public static class Glide
{
    private static readonly Easing Leaving = new SplineEasing(0.4, 0, 0.9, 0.6), Coming = new SplineEasing(0.1, 0.7, 0.2, 1);

    /// <summary>Lo que tarda en apartarse y en volver.</summary>
    public static TimeSpan TimeFor(bool leaves) => TimeSpan.FromMilliseconds(!Motion.IsEnabled ? 1 : leaves ? 130 : 190);

    /// <summary>Empieza desde donde esté, también a medio camino.</summary>
    public static void Move(Visual what, double y, bool leaves)
    {
        if (ElementComposition.GetElementVisual(what) is not { } visual) return;
        var move = visual.Compositor.CreateVector3DKeyFrameAnimation();
        move.InsertExpressionKeyFrame(0, "this.StartingValue");
        move.InsertKeyFrame(1, new Vector3D(0, y, 0), leaves ? Leaving : Coming);
        move.Duration = TimeFor(leaves);
        visual.StartAnimation("Translation", move);
    }
}
