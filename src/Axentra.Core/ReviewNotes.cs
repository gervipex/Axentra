namespace Axentra.Core;

/// <summary>Good: no hay nada que mirar. Seen: ya se ha mirado y no ha cambiado. Pending: ha pasado algo.</summary>
public enum ReviewState { Good, Seen, Pending }

/// <summary>Cómo estaba cada cosa la última vez que se miró, para avisar en Inicio solo cuando cambia.</summary>
public sealed class ReviewNotes
{
    /// <summary>Programas que se abren con Windows y protecciones que faltan; null si aún no se han revisado.</summary>
    public List<string>? Startup { get; set; }
    public List<string>? Privacy { get; set; }
    /// <summary>Espacio libre y archivos sobrantes que había al mirarlo; null si estaba bien o no se ha mirado.</summary>
    public long? DiskFree { get; set; }
    public long? Leftovers { get; set; }

    /// <summary>Lo nuevo de una lista. Lo que desaparece se olvida: si vuelve, cuenta como nuevo.</summary>
    /// <param name="isGood">Sin haberlo mirado nunca, no hay nada que señalar.</param>
    /// <param name="visited">Se acaba de abrir su sección.</param>
    public static (ReviewState State, IReadOnlyList<string> New, List<string>? Notes) Compare(IReadOnlyList<string> now, List<string>? before, bool isGood, bool visited)
    {
        var added = before is null ? [] : now.Except(before, StringComparer.OrdinalIgnoreCase).ToList();
        if (!visited && (before is null ? !isGood : added.Count > 0)) return (ReviewState.Pending, added, before);
        return (isGood ? ReviewState.Good : ReviewState.Seen, [], [.. now]);
    }

    /// <summary>Una cantidad que preocupa al llegar a un límite, y otra vez si después empeora otro tanto.</summary>
    /// <param name="worse">Cuánto ha empeorado desde que se miró.</param>
    public static (ReviewState State, long? Notes) Compare(long now, long? before, bool isGood, bool visited, long worse, long step) =>
        isGood ? (ReviewState.Good, null)
        : visited ? (ReviewState.Seen, now)
        : before is null || worse > step ? (ReviewState.Pending, before)
        : (ReviewState.Seen, before);
}
