using Avalonia.Animation.Easings;

namespace Axentra.Controls;

/// <summary>Avanza a saltos, como una aguja: la ventana se dibuja unas 15 veces por segundo y no 60 mientras algo da vueltas.</summary>
public sealed class StepEasing : Easing
{
    private const int Steps = 16;
    public override double Ease(double progress) => Math.Floor(progress * Steps) / Steps;
}
