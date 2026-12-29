namespace Axentra.Core;

/// <summary>Un muelle: arranca enseguida, se pasa un pelo y se queda quieto. Se puede cambiar de destino a medio camino sin que dé un salto.</summary>
/// <param name="stiffness">Cuánto tira.</param>
/// <param name="damping">Cuánto frena.</param>
public sealed class Spring(double stiffness = 620, double damping = 36)
{
    public double At { get; private set; }
    public double Goal { get; set; }
    private double _speed;

    public bool IsStill => At == Goal && _speed == 0;

    /// <summary>Lo deja quieto en ese sitio.</summary>
    public void Put(double at) => (At, Goal, _speed) = (at, at, 0);

    /// <summary>Lo aparta hasta ahí para que vuelva solo a su destino.</summary>
    public void Pull(double by) => At += by;

    /// <param name="close">Lo cerca que hay que estar para darlo por llegado.</param>
    public void Step(double seconds, double close)
    {
        // A trozos pequeños: con un fotograma largo saldría disparado.
        const double longest = 0.004;
        for (var left = seconds; left > 0; left -= longest)
        {
            var step = Math.Min(left, longest);
            _speed += ((Goal - At) * stiffness - _speed * damping) * step;
            At += _speed * step;
        }
        if (Math.Abs(Goal - At) < close && Math.Abs(_speed) < close * 20) Put(Goal);
    }
}
