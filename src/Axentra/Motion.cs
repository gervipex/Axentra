using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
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
