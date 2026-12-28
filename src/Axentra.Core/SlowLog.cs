using System.Globalization;
using System.Text.Json.Serialization;

namespace Axentra.Core;

public enum SlowKind { Cpu, Memory, Disk }

/// <summary>Un rato en que el PC ha ido lento, y el programa que más tuvo que ver.</summary>
public sealed record SlowEvent
{
    public DateTime At { get; init; }
    public SlowKind Kind { get; init; }
    /// <summary>Nombre para enseñar.</summary>
    public string Name { get; init; } = "";
    /// <summary>Nombre del archivo, sin .exe.</summary>
    public string File { get; init; } = "";
    public string? Path { get; init; }
    public int Seconds { get; init; }
    /// <summary>Del programa si es del procesador; del PC si es de la memoria o del disco. De 0 a 100.</summary>
    public int Percent { get; init; }
    /// <summary>La memoria del programa, la que había en uso y la que tiene el PC.</summary>
    public long OwnBytes { get; init; }
    public long UsedBytes { get; init; }
    public long TotalBytes { get; init; }

    [JsonIgnore] public DateTime End => At.AddSeconds(Seconds);
    /// <summary>Lo hace Windows por su cuenta y termina solo.</summary>
    [JsonIgnore] public bool IsWindows => SlowNames.IsWindows(File);

    [JsonIgnore]
    public string Text
    {
        get
        {
            const int most = 40; // por debajo no se le puede echar la culpa a uno solo
            var time = Format.Lasting(Seconds);
            var text = Kind switch
            {
                SlowKind.Cpu when Percent >= most => $"Usó el {Percent} % del procesador durante {time}",
                SlowKind.Cpu => $"Varios programas a la vez durante {time}; este fue el que más usó, un {Percent} %",
                SlowKind.Memory => $"Usaba {Format.Bytes(OwnBytes)} cuando la memoria llegó a {Format.Bytes(UsedBytes)} de {Format.Bytes(TotalBytes)}",
                _ => $"El disco estuvo al {Percent} % durante {time}",
            };
            return IsWindows && Kind != SlowKind.Memory ? $"{text}. Es normal y termina solo" : text;
        }
    }
}

/// <summary>Lo que Windows hace por su cuenta, dicho con palabras corrientes.</summary>
public static class SlowNames
{
    private static readonly Dictionary<string, (string Name, string Help)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TiWorker"] = Update, ["TrustedInstaller"] = Update, ["MoUsoCoreWorker"] = Update, ["wuauclt"] = Update, ["UsoClient"] = Update, ["SetupHost"] = Update,
        ["MsMpEng"] = Shield, ["MpCmdRun"] = Shield, ["MpDefenderCoreService"] = Shield,
        ["SearchIndexer"] = Finder, ["SearchProtocolHost"] = Finder, ["SearchFilterHost"] = Finder,
        ["System"] = ("Windows", "Es Windows leyendo y guardando archivos para los programas. Si pasa a menudo con el disco, mira cuánto espacio libre queda."),
        ["svchost"] = ("Servicios de Windows", "Son las tareas de Windows en segundo plano, como las actualizaciones o la red. Suelen acabar en unos minutos."),
        ["CompatTelRunner"] = ("Compatibilidad de Windows", "Windows revisa de vez en cuando si el PC sirve para la próxima versión. Acaba solo."),
        ["Defrag"] = ("Optimizar unidades", "Windows ordena los discos una vez por semana. Acaba solo."),
    };
    private static (string, string) Update => ("Actualización de Windows", "Windows prepara o instala una actualización. Es mejor dejar que termine: después el PC vuelve a ir normal.");
    private static (string, string) Shield => ("Antivirus de Windows", "Está revisando los archivos. Lo hace cuando hay archivos nuevos o una vez por semana, y acaba solo.");
    private static (string, string) Finder => ("Buscador de Windows", "Está apuntando los archivos nuevos para encontrarlos deprisa. Pasa después de copiar muchos, y acaba solo.");

    public static bool IsWindows(string file) => Known.ContainsKey(file);
    public static string? NameOf(string file) => Known.TryGetValue(file, out var known) ? known.Name : null;
    public static string? HelpOf(string file) => Known.TryGetValue(file, out var known) ? known.Help : null;
}

/// <summary>Los últimos siete días: cuánto trabajaba el PC cada cinco minutos y qué lo puso lento.</summary>
public sealed class SlowLog
{
    public const int Days = 7, Slots = 288, SlotMinutes = 5;
    private const int MostEvents = 200;
    private const char None = ' ', Zero = '0';

    /// <summary>Un día en texto: una letra por cada cinco minutos.</summary>
    public Dictionary<string, string> Loads { get; set; } = [];
    public List<SlowEvent> Events { get; set; } = [];

    private static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static int SlotOf(DateTime at) => (int)(at.TimeOfDay.TotalMinutes / SlotMinutes);

    /// <summary>De 0 a 100, o null donde no se miró: el PC estaba apagado o había un juego.</summary>
    public double?[] Day(DateTime day)
    {
        var text = Loads.GetValueOrDefault(Key(day)) ?? "";
        return [.. Enumerable.Range(0, Slots).Select(i => i < text.Length && text[i] != None ? (double?)Math.Clamp((text[i] - Zero) * 2, 0, 100) : null)];
    }

    public void Note(DateTime at, double load)
    {
        var day = (Loads.GetValueOrDefault(Key(at)) ?? "").PadRight(Slots, None).ToCharArray();
        day[SlotOf(at)] = (char)(Zero + (int)Math.Round(Math.Clamp(load, 0, 100) / 2));
        Loads[Key(at)] = new(day);
        Forget(at);
    }

    /// <summary>Añade un rato, o pone al día el que ya estaba. Dos seguidos del mismo programa son uno.</summary>
    public void Put(SlowEvent slow)
    {
        const int close = 10;
        var index = Events.FindIndex(e => e.Kind == slow.Kind && e.At == slow.At);
        if (index < 0 && Events.FindLastIndex(e => e.Kind == slow.Kind && e.File.Equals(slow.File, StringComparison.OrdinalIgnoreCase) && slow.At >= e.At && slow.At - e.End < TimeSpan.FromMinutes(close)) is >= 0 and var last)
        {
            var before = Events[last];
            Events[last] = slow with { At = before.At, Seconds = (int)(slow.End - before.At).TotalSeconds, Percent = Math.Max(before.Percent, slow.Percent) };
            return;
        }
        if (index >= 0) Events[index] = slow;
        else Events.Add(slow);
        Forget(slow.At);
    }

    private void Forget(DateTime now)
    {
        var first = now.Date.AddDays(1 - Days);
        foreach (var old in Loads.Keys.Where(k => string.CompareOrdinal(k, Key(first)) < 0).ToList()) Loads.Remove(old);
        Events.RemoveAll(e => e.At < first);
        if (Events.Count > MostEvents) Events.RemoveRange(0, Events.Count - MostEvents);
    }
}

/// <param name="Cpu">Porcentajes de todo el PC.</param>
public readonly record struct SlowReading(double Cpu, double Memory, double Disk, long UsedBytes, long TotalBytes)
{
    /// <summary>Lo que se dibuja: la memoria no, que casi nunca baja.</summary>
    public double Load => Math.Max(Cpu, Disk);
}

/// <param name="Cpu">Tiempo de procesador que lleva, en ticks.</param>
/// <param name="Bytes">Lo leído y escrito que lleva.</param>
public readonly record struct ProgramLoad(int Id, long Created, string File, long Cpu, long Bytes, long Memory);

/// <summary>Decide cuándo va lento el PC y por culpa de quién. Solo pregunta por los programas mientras algo está alto.</summary>
/// <param name="programs">Todos los que hay ahora.</param>
public sealed class SlowTracker(Func<IReadOnlyList<ProgramLoad>> programs, int processors)
{
    private sealed record Rule(SlowKind Kind, double Starts, double Stays, int Seconds);
    private static readonly Rule[] Rules = [new(SlowKind.Cpu, 85, 75, 30), new(SlowKind.Memory, 92, 88, 30), new(SlowKind.Disk, 95, 85, 60)];
    private static readonly TimeSpan Again = TimeSpan.FromMinutes(5);

    private sealed class Spell(DateTime since)
    {
        public DateTime Since { get; } = since;
        public DateTime Last { get; set; } = since;
        public DateTime Told { get; set; }
        public int Lows { get; set; }
        public double Highest { get; set; }
        public long Used { get; set; }
        /// <summary>Lo que ha gastado cada programa desde que empezó; en la memoria, lo que tenía en el peor momento.</summary>
        public Dictionary<string, (double Amount, int Id)> Spent { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly Spell?[] _spells = new Spell?[Rules.Length];
    private Dictionary<(int, long), ProgramLoad>? _before;

    /// <summary>Se ha dejado de mirar: lo que hubiera a medias no cuenta.</summary>
    public void Drop()
    {
        Array.Clear(_spells);
        _before = null;
    }

    /// <summary>Algo está alto ahora mismo.</summary>
    public bool IsHigh => _spells.Any(s => s is not null);

    /// <summary>Lo que hay que apuntar: al durar lo bastante, cada pocos minutos mientras sigue y al acabar. Los nombres van por ponerse.</summary>
    public IReadOnlyList<(SlowEvent Event, int Id)> Step(DateTime now, SlowReading reading)
    {
        double Of(SlowKind kind) => kind switch { SlowKind.Cpu => reading.Cpu, SlowKind.Memory => reading.Memory, _ => reading.Disk };
        if (!IsHigh && !Rules.Any(r => Of(r.Kind) >= r.Starts)) return [];

        var loads = programs();
        var deltas = new Dictionary<string, (double Cpu, double Bytes, int Id, double Best)>(StringComparer.OrdinalIgnoreCase);
        if (_before is not null)
            foreach (var load in loads)
            {
                // El que se acaba de abrir también cuenta: todo lo suyo es de ahora.
                var old = _before.GetValueOrDefault((load.Id, load.Created));
                var (cpu, bytes) = ((double)Math.Max(0, load.Cpu - old.Cpu), (double)Math.Max(0, load.Bytes - old.Bytes));
                var sum = deltas.GetValueOrDefault(load.File);
                deltas[load.File] = (sum.Cpu + cpu, sum.Bytes + bytes, sum.Id == 0 || cpu + bytes > sum.Best ? load.Id : sum.Id, Math.Max(sum.Best, cpu + bytes));
            }
        _before = loads.ToDictionary(l => (l.Id, l.Created));

        var found = new List<(SlowEvent, int)>();
        for (var i = 0; i < Rules.Length; i++)
        {
            var (rule, value) = (Rules[i], Of(Rules[i].Kind));
            if (_spells[i] is not { } spell)
            {
                if (value >= rule.Starts) _spells[i] = new(now) { Highest = value, Used = reading.UsedBytes, Spent = rule.Kind == SlowKind.Memory ? Memory(loads) : new(StringComparer.OrdinalIgnoreCase) };
                continue;
            }
            if (rule.Kind != SlowKind.Memory)
                foreach (var (file, delta) in deltas)
                {
                    var spent = rule.Kind == SlowKind.Cpu ? delta.Cpu : delta.Bytes;
                    if (spent > 0) spell.Spent[file] = (spell.Spent.GetValueOrDefault(file).Amount + spent, delta.Id);
                }
            else if (value > spell.Highest) (spell.Spent, spell.Used) = (Memory(loads), reading.UsedBytes);
            spell.Highest = Math.Max(spell.Highest, value);
            if (value >= rule.Stays) (spell.Last, spell.Lows) = (now, 0);
            else spell.Lows++;

            var isOver = spell.Lows >= 2;
            if (isOver) _spells[i] = null;
            var seconds = (spell.Last - spell.Since).TotalSeconds;
            if (seconds < rule.Seconds || spell.Spent.Count == 0 || !isOver && spell.Told != default && now - spell.Told < Again) continue;
            spell.Told = now;
            var (name, (amount, id)) = spell.Spent.MaxBy(s => s.Value.Amount);
            var whole = Math.Max(1, (now - spell.Since).TotalSeconds) * TimeSpan.TicksPerSecond * processors;
            found.Add((new()
            {
                At = spell.Since, Kind = rule.Kind, File = name, Name = name, Seconds = (int)seconds,
                Percent = (int)Math.Round(Math.Clamp(rule.Kind == SlowKind.Cpu ? 100 * amount / whole : spell.Highest, 0, 100)),
                OwnBytes = rule.Kind == SlowKind.Memory ? (long)amount : 0, UsedBytes = spell.Used, TotalBytes = reading.TotalBytes,
            }, id));
        }
        if (!IsHigh) _before = null;
        return found;
    }

    private static Dictionary<string, (double, int)> Memory(IReadOnlyList<ProgramLoad> loads) => loads.Where(l => l.File != "Memory Compression")
        .GroupBy(l => l.File, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => ((double)g.Sum(l => l.Memory), g.MaxBy(l => l.Memory).Id), StringComparer.OrdinalIgnoreCase);
}

/// <summary>Mira el PC cada pocos segundos y lo apunta. Mientras se juega no se le llama.</summary>
public sealed class SlowKeeper(string file)
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
    private readonly SlowTracker _tracker = new(ProcessService.Loads, Environment.ProcessorCount);
    private readonly SystemMonitor _monitor = new();
    private readonly Queue<double> _recent = [];
    private List<DiskMeter>? _disks;
    private DateTime _last, _slot;
    private double _highest;

    /// <summary>Se llama siempre desde el mismo turno, fuera del hilo de la interfaz.</summary>
    public void Look(DateTime now)
    {
        const int smooth = 6; // medio minuto
        _disks ??= [.. LocalDisks.All().Select(d => new DiskMeter(d.Name))];
        var memory = SystemMonitor.Memory();
        var reading = new SlowReading(_monitor.CpuPercent(), memory.Percent, _disks.Max(d => (double?)d.Busy()) ?? 0, memory.UsedBytes, memory.TotalBytes);
        var isGap = now - _last > 3 * Every || now < _last; // recién abierto, tras un juego o al despertar el PC: el dato mezcla lo de antes
        _last = now;
        if (isGap) { _tracker.Drop(); _recent.Clear(); return; }

        _recent.Enqueue(reading.Load);
        if (_recent.Count > smooth) _recent.Dequeue();
        var slot = now.Date.AddMinutes(SlowLog.SlotOf(now) * SlowLog.SlotMinutes);
        var events = _tracker.Step(now, reading);
        // Un juego en una ventana también es un juego: no se apunta.
        if (_tracker.IsHigh && Games.IsGame(OpenWindows.Foreground)) { _tracker.Drop(); events = []; }
        if (slot != _slot)
        {
            var (done, highest) = (_slot, _highest);
            (_slot, _highest) = (slot, 0);
            if (done != default) SharedFile.Change<SlowLog>(file, l => l.Note(done, highest));
        }
        _highest = Math.Max(_highest, _recent.Average());
        if (events.Count > 0) SharedFile.Change<SlowLog>(file, l => { foreach (var (slow, id) in events) l.Put(Named(slow, id)); });
    }

    private readonly Dictionary<string, (string Path, string Name)> _names = new(StringComparer.OrdinalIgnoreCase);

    private SlowEvent Named(SlowEvent slow, int id)
    {
        if (SlowNames.NameOf(slow.File) is { } known) return slow with { Name = known };
        // Al acabar puede haberse cerrado ya, y entonces Windows no dice cuál era.
        if (ProcessService.PathOf(id) is { } path) _names[slow.File] = (path, ProcessService.TitleOf(slow.File, path));
        return _names.TryGetValue(slow.File, out var found) ? slow with { Path = found.Path, Name = found.Name } : slow;
    }
}
