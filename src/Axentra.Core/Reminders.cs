namespace Axentra.Core;

/// <param name="At">Cuándo avisa; null si no tiene hora.</param>
public sealed record Reminder(long Id, string Text, DateTime? At, bool HasTold = false);

/// <summary>Los recordatorios que se apuntan en la barra. Son de Axentra: el calendario de Windows pide un permiso que no se da a estos programas.</summary>
public sealed class Reminders
{
    public const int Most = 100, Longest = 200;
    public List<Reminder> Items { get; set; } = [];

    /// <summary>Los que tienen hora, el más cercano primero, y detrás los demás.</summary>
    public IReadOnlyList<Reminder> Ordered() => [.. Items.OrderBy(r => r.At is null).ThenBy(r => r.At).ThenBy(r => r.Id)];

    /// <returns>false si no había nada escrito o ya no caben más.</returns>
    public bool Add(string? text, DateTime? at)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0 || Items.Count >= Most) return false;
        Items.Add(new(Items.Count == 0 ? 1 : Items.Max(r => r.Id) + 1, text.Length > Longest ? text[..Longest] : text, at));
        return true;
    }

    public void Remove(long id) => Items.RemoveAll(r => r.Id == id);

    /// <summary>Los que ya tocan. Cada uno avisa una vez, aunque el PC estuviera apagado a su hora.</summary>
    public IReadOnlyList<Reminder> TakeDue(DateTime now)
    {
        var due = Items.Where(r => !r.HasTold && r.At <= now).ToList();
        if (due.Count > 0) Items = [.. Items.Select(r => due.Contains(r) ? r with { HasTold = true } : r)];
        return due;
    }

    /// <summary>Cuándo hay que volver a mirar; null si ninguno espera.</summary>
    public DateTime? Next => Items.Where(r => !r.HasTold).Min(r => r.At);

    /// <summary>«hoy, 3:00 p. m.», «mañana, 9:00 a. m.» o «jueves 31, 9:00 a. m.».</summary>
    public static string When(DateTime at, DateTime now, bool hours24)
    {
        var days = (at.Date - now.Date).Days;
        var day = days switch { 0 => "hoy", 1 => "mañana", -1 => "ayer", > 1 and < 7 => at.ToString("dddd d"), _ => at.ToString("d MMM") };
        return $"{day}, {Format.Time(at, hours24)}";
    }
}

/// <summary>Lo que se puede poner en el centro de notificaciones y en qué orden.</summary>
public static class CenterParts
{
    public const string Calendar = "Calendario", Sky = "Clima", Battery = "Batería", Music = "Música", Pc = "Tu PC", Clocks = "Reloj mundial", Reminders = "Recordatorios";
    public static readonly string[] All = [Calendar, Sky, Battery, Music, Pc, Clocks, Reminders];

    /// <summary>Lo guardado, sin repetidos ni nombres que ya no existan; todos si nunca se ha elegido.</summary>
    public static IReadOnlyList<string> Chosen(IEnumerable<string>? saved) => saved is null ? All : [.. saved.Where(All.Contains).Distinct()];

    /// <summary>Lo cambia por el de antes o el de después.</summary>
    public static IReadOnlyList<string> Moved(IReadOnlyList<string> order, string name, int by)
    {
        var list = order.ToList();
        var (from, to) = (list.IndexOf(name), list.IndexOf(name) + by);
        if (from < 0 || to < 0 || to >= list.Count) return order;
        (list[from], list[to]) = (list[to], list[from]);
        return list;
    }

    /// <summary>En filas de dos: los anchos van solos, y uno estrecho que se queda sin pareja ocupa toda la fila.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Rows(IReadOnlyList<string> order)
    {
        var rows = new List<IReadOnlyList<string>>();
        for (var i = 0; i < order.Count; i++)
        {
            if (!IsWide(order[i]) && i + 1 < order.Count && !IsWide(order[i + 1])) rows.Add([order[i], order[++i]]);
            else rows.Add([order[i]]);
        }
        return rows;
    }

    private static bool IsWide(string name) => name is Calendar or Music or Reminders;
}

/// <summary>Las horas de otras ciudades.</summary>
public static class WorldClocks
{
    public static readonly (string Zone, string Name)[] Cities =
    [
        ("America/Bogota", "Bogotá"), ("America/Mexico_City", "Ciudad de México"), ("America/Lima", "Lima"), ("America/Santiago", "Santiago"), ("America/Argentina/Buenos_Aires", "Buenos Aires"), ("America/Caracas", "Caracas"),
        ("America/Sao_Paulo", "São Paulo"), ("America/New_York", "Nueva York"), ("America/Chicago", "Chicago"), ("America/Los_Angeles", "Los Ángeles"), ("Europe/Madrid", "Madrid"), ("Europe/London", "Londres"), ("Europe/Paris", "París"),
        ("Europe/Berlin", "Berlín"), ("Europe/Rome", "Roma"), ("Europe/Istanbul", "Estambul"), ("Europe/Moscow", "Moscú"), ("Asia/Dubai", "Dubái"), ("Asia/Kolkata", "Nueva Delhi"), ("Asia/Shanghai", "Pekín"), ("Asia/Seoul", "Seúl"),
        ("Asia/Tokyo", "Tokio"), ("Australia/Sydney", "Sídney"), ("Pacific/Auckland", "Auckland"),
    ];
    public const int Most = 5;
    public static readonly string[] Usual = ["America/New_York", "Europe/Madrid", "Asia/Tokyo"];

    public static IReadOnlyList<(string Zone, string Name)> Chosen(IEnumerable<string>? saved) => [.. (saved ?? Usual).Distinct().Select(z => Cities.FirstOrDefault(c => c.Zone == z)).Where(c => c.Zone is not null).Take(Most)];

    /// <summary>La hora de allí, y si es otro día que aquí. null si este Windows no conoce esa zona.</summary>
    public static (DateTime Time, int Days)? At(string zone, DateTimeOffset now)
    {
        try
        {
            var there = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime;
            return (there, (there.Date - now.DateTime.Date).Days);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { return null; }
    }
}
