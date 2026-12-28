using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Axentra.Controls;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

/// <summary>Un rato en que algo se pasó.</summary>
public sealed class SlowItem(SlowEvent slow, string time)
{
    public SlowEvent Event => slow;
    public string Name => slow.Name;
    public string Initial => slow.Name.Length == 0 ? "?" : slow.Name[..1].ToUpperInvariant();
    public string Text => slow.Text;
    public string Time => time;
    public LazyIcon? Icon { get; } = slow.Path is { } path ? new(() => IconReader.ForPath(path)) : null;
    public string Kind => slow.Kind switch { SlowKind.Cpu => "Procesador", SlowKind.Memory => "Memoria", _ => "Disco" };
    public bool IsCpu => slow.Kind == SlowKind.Cpu;
    public bool IsMemory => slow.Kind == SlowKind.Memory;
    public bool IsDisk => slow.Kind == SlowKind.Disk;
    public string Action => slow.IsWindows ? "Saber más" : "Ver en Procesos";
}

/// <summary>Qué puso lento el PC. Lo apunta la parte que sigue en segundo plano; aquí solo se lee.</summary>
/// <param name="see">Enseña ese programa en Procesos.</param>
/// <param name="report">Dice algo abajo de la página.</param>
public partial class SlowViewModel(Action<string> see, Action<string> report) : ObservableObject
{
    private const string Today = "hoy", Yesterday = "ayer", Week = "semana";
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");
    private DateTime _written;
    private string _range = Today;

    [ObservableProperty] public partial SlowPicture? Picture { get; set; }
    [ObservableProperty] public partial string Heading { get; set; } = "Tu PC hoy";
    [ObservableProperty] public partial string Empty { get; set; } = "";
    public ObservableCollection<SlowItem> Items { get; } = [];
    [ObservableProperty] public partial bool HasItems { get; set; }
    public bool IsToday => _range == Today;
    public bool IsYesterday => _range == Yesterday;
    public bool IsWeek => _range == Week;

    [RelayCommand]
    private async Task Choose(string range)
    {
        _range = range;
        OnPropertyChanged(nameof(IsToday));
        OnPropertyChanged(nameof(IsYesterday));
        OnPropertyChanged(nameof(IsWeek));
        _written = default;
        await ReadAsync();
    }

    /// <summary>Vuelve a leer solo si se ha apuntado algo.</summary>
    public async Task ReadAsync()
    {
        var written = File.Exists(Services.SlowFile) ? File.GetLastWriteTimeUtc(Services.SlowFile) : DateTime.MinValue.AddTicks(1);
        if (written == _written) return;
        _written = written;
        var (log, hours24) = await Task.Run(() => (SharedFile.Load<SlowLog>(Services.SlowFile), DockSettings.Load(Services.DockFile).Hours24));
        Show(log, DateTime.Now, hours24);
    }

    private void Show(SlowLog log, DateTime now, bool hours24)
    {
        var day = IsYesterday ? now.Date.AddDays(-1) : now.Date;
        var first = IsWeek ? now.Date.AddDays(1 - SlowLog.Days) : day;
        var events = log.Events.Where(e => e.At >= first && e.At < day.AddDays(1)).OrderByDescending(e => e.At).ToList();
        Picture = IsWeek ? WeekOf(log, first, events, hours24) : DayOf(log, day, events, now, hours24);
        Heading = IsWeek ? "Tu PC esta semana" : IsYesterday ? "Tu PC ayer" : "Tu PC hoy";
        Items.Clear();
        foreach (var slow in events) Items.Add(new(slow, IsWeek && slow.At.Date != now.Date ? $"{Name(slow.At)}, {Format.Time(slow.At, hours24)}" : Format.Time(slow.At, hours24)));
        HasItems = Items.Count > 0;
        Empty = !Dock.DockControl.IsNeeded ? "Para apuntarlo, Axentra tiene que seguir en segundo plano. Enciende la barra, el dock o el lanzador."
            : Picture.Values.All(v => v is null) ? IsToday ? "Acaba de empezar a mirar. En unos minutos sale aquí la gráfica." : "De ese día no hay nada apuntado."
            : IsWeek ? "Esta semana nada ha puesto lento tu PC." : IsYesterday ? "Ayer nada puso lento tu PC." : "Hoy nada ha puesto lento tu PC.";
    }

    private static string Name(DateTime day) => day.ToString("ddd", Spanish).TrimEnd('.');

    private static SlowPicture DayOf(SlowLog log, DateTime day, List<SlowEvent> events, DateTime now, bool hours24)
    {
        const int shortest = 6;
        var values = log.Day(day);
        // Solo las horas en que el PC estuvo encendido, redondeadas a pares.
        var used = Enumerable.Range(0, values.Length).Where(i => values[i] is not null).Append(day == now.Date ? SlowLog.SlotOf(now) : SlowLog.Slots / 2).ToList();
        const int hour = 60 / SlowLog.SlotMinutes;
        var from = used.Min() / hour / 2 * 2;
        var to = Math.Min(24, (used.Max() / hour + 2) / 2 * 2);
        if (to - from < shortest) (from, to) = from + shortest <= 24 ? (from, from + shortest) : (24 - shortest, 24);
        var hours = to - from;
        var step = hours <= 12 ? 2 : 4;
        var ticks = Enumerable.Range(0, hours / step + 1).Select(i => ((double)i * step / hours, Hour(from + i * step))).ToList();
        string Hour(int h) => hours24 ? $"{h % 24}:00" : $"{(h + 11) % 12 + 1} {(h % 24 < 12 ? "a" : "p")}. m.";
        return new(values[(from * hour)..(to * hour)], [.. events.Select(e => new SlowMark(((e.At - day).TotalHours - from) / hours, e.Kind))], ticks, at => Format.Time(day.AddHours(from + at * hours), hours24));
    }

    private static SlowPicture WeekOf(SlowLog log, DateTime first, List<SlowEvent> events, bool hours24)
    {
        const int together = 12; // una hora
        var values = Enumerable.Range(0, SlowLog.Days).SelectMany(d => log.Day(first.AddDays(d)).Chunk(together).Select(c => c.Max())).ToList();
        return new(values, [.. events.Select(e => new SlowMark((e.At - first).TotalDays / SlowLog.Days, e.Kind))],
            [.. Enumerable.Range(0, SlowLog.Days).Select(d => ((d + 0.5) / SlowLog.Days, Name(first.AddDays(d))))],
            at => { var hour = first.AddHours(Math.Floor(at * SlowLog.Days * 24)); return $"{Name(hour)}, {Format.Time(hour, hours24)}"; });
    }

    [RelayCommand]
    private async Task Act(SlowItem item)
    {
        if (item.Event.IsWindows) { await Dialogs.Current.ShowAsync(item.Name, SlowNames.HelpOf(item.Event.File)!); return; }
        var running = Process.GetProcessesByName(item.Event.File);
        foreach (var process in running) process.Dispose();
        if (running.Length == 0) report($"{item.Name} ya está cerrado.");
        else see(item.Event.File); // el nombre de la ventana puede ir en otro idioma; el del archivo no cambia
    }
}
