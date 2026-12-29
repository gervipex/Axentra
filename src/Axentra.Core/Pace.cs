using System.Diagnostics;

namespace Axentra.Core;

/// <summary>Cuenta los fotogramas de un movimiento y lo que tarda cada uno. Fuera de las pruebas no hace nada, salvo en lo que pide contarse siempre: ahí solo dice algo si ha dado tirones.</summary>
public sealed class Pace(string name, bool isAlways = false)
{
    public static bool IsOn { get; } = Environment.GetEnvironmentVariable("AXENTRA_RITMO") == "1";

    private readonly List<double> _gaps = [], _works = [];
    private long _last, _began;

    public void Begin()
    {
        if (!IsOn && !isAlways) return;
        _began = Stopwatch.GetTimestamp();
        if (_last != 0) _gaps.Add(Stopwatch.GetElapsedTime(_last, _began).TotalMilliseconds);
        _last = _began;
    }

    public void End()
    {
        if (IsOn || isAlways) _works.Add(Stopwatch.GetElapsedTime(_began).TotalMilliseconds);
    }

    /// <summary>Una parada a propósito no cuenta como un fotograma lento.</summary>
    public void Pause() => _last = 0;

    /// <returns>El resumen, o null si no hay nada que contar.</returns>
    public string? Finish()
    {
        if (_gaps.Count < 3 || !IsOn && _gaps.Count(g => g > 25) < 3) { _gaps.Clear(); _works.Clear(); _last = 0; return null; }
        var sorted = _gaps.Order().ToList();
        var text = $"RITMO {name}: {_gaps.Count} fotogramas, uno cada {_gaps.Average():0.0} ms, 95 % en {sorted[(int)(sorted.Count * 0.95)]:0.0}, peor {sorted[^1]:0.0}, de más de 40 ms {_gaps.Count(g => g > 40)}; trabajo {_works.Average():0.00} ms, peor {_works.Max():0.0}";
        _gaps.Clear(); _works.Clear(); _last = 0;
        return text;
    }
}
