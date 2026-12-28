using Axentra.Core;
using Xunit;

public class SlowTests
{
    private static readonly DateTime Start = new(2026, 5, 4, 15, 12, 0);
    private const long Second = TimeSpan.TicksPerSecond;
    private readonly Dictionary<string, (long Cpu, long Bytes, long Memory)> _apps = new() { ["juego"] = (0, 0, 2L << 30), ["navegador"] = (0, 0, 1L << 30), ["Axentra"] = (0, 0, 1L << 27) };
    private int _asked;
    private readonly SlowTracker _tracker;
    private readonly SlowLog _log = new();
    private DateTime _now = Start;

    public SlowTests() => _tracker = new(() => { _asked++; return [.. _apps.Select((a, i) => new ProgramLoad(i + 1, 1, a.Key, a.Value.Cpu, a.Value.Bytes, a.Value.Memory))]; }, 4);

    // Cada paso son cinco segundos; el navegador usa esa parte del procesador.
    private void Go(int steps, double cpu, double memory = 50, double disk = 0, double browser = 0, long bytes = 0)
    {
        for (var i = 0; i < steps; i++, _now = _now.AddSeconds(5))
        {
            var app = _apps["navegador"];
            _apps["navegador"] = (app.Cpu + (long)(browser / 100 * 5 * Second * 4), app.Bytes + bytes, app.Memory);
            foreach (var (slow, _) in _tracker.Step(_now, new(cpu, memory, disk, 14L << 30, 16L << 30))) _log.Put(slow);
        }
    }

    [Fact]
    public void With_nothing_high_it_does_not_even_look_at_the_programs()
    {
        Go(1000, 40);
        Assert.Equal(0, _asked);
        Assert.Empty(_log.Events);
    }

    [Fact]
    public void A_short_peak_is_normal() { Go(4, 100, browser: 90); Go(10, 10); Assert.Empty(_log.Events); Assert.False(_tracker.IsHigh); }

    [Fact]
    public void It_names_the_one_that_used_the_processor_and_for_how_long()
    {
        Go(49, 96, browser: 91);
        Go(5, 10);
        var slow = Assert.Single(_log.Events);
        Assert.Equal((SlowKind.Cpu, "navegador", Start, 240), (slow.Kind, slow.File, slow.At, slow.Seconds));
        Assert.InRange(slow.Percent, 86, 91);
        Assert.EndsWith("del procesador durante 4 minutos", slow.Text);
    }

    [Fact]
    public void It_is_already_there_while_it_still_lasts()
    {
        Go(8, 96, browser: 91);
        Assert.Single(_log.Events);
        Go(1000, 96, browser: 91);
        Assert.InRange(Assert.Single(_log.Events).Seconds, 4600, 5100);
    }

    [Fact]
    public void Full_memory_blames_the_biggest_one()
    {
        Go(10, 10, memory: 95);
        var slow = Assert.Single(_log.Events);
        Assert.Equal((SlowKind.Memory, "juego", 2L << 30), (slow.Kind, slow.File, slow.OwnBytes));
        Assert.Contains("de 16", slow.Text);
    }

    [Fact]
    public void The_disk_waits_a_minute()
    {
        Go(12, 10, disk: 100, bytes: 1000);
        Assert.Empty(_log.Events);
        Go(3, 10, disk: 100, bytes: 1000);
        Assert.Equal((SlowKind.Disk, "navegador"), (_log.Events[0].Kind, _log.Events[0].File));
    }

    [Fact]
    public void What_was_going_on_when_a_game_starts_is_forgotten() { Go(5, 96, browser: 91); _tracker.Drop(); Go(5, 96, browser: 91); Assert.Empty(_log.Events); }

    [Fact]
    public void Two_in_a_row_of_the_same_program_are_one()
    {
        Go(12, 96, browser: 91); Go(24, 10); Go(12, 96, browser: 91); Go(3, 10);
        Assert.InRange(Assert.Single(_log.Events).Seconds, 200, 260);
        Go(200, 10); Go(12, 96, browser: 91); Go(3, 10);
        Assert.Equal(2, _log.Events.Count);
    }

    [Fact]
    public void The_week_is_kept_and_the_rest_is_forgotten()
    {
        for (var day = 0; day < 10; day++) { _log.Note(Start.AddDays(day), 50 + day); _log.Put(new() { At = Start.AddDays(day), Kind = SlowKind.Cpu, File = "x", Seconds = 60 }); }
        Assert.Equal((7, 7), (_log.Loads.Count, _log.Events.Count));
        var today = _log.Day(Start.AddDays(9));
        Assert.Equal((288, 1), (today.Length, today.Count(v => v is not null)));
        Assert.InRange(today[SlowLog.SlotOf(Start)]!.Value, 58, 60);
        Assert.All(_log.Day(Start), v => Assert.Null(v));
    }

    [Fact]
    public void It_is_saved_whole()
    {
        var file = Path.Combine(Path.GetTempPath(), $"lento-{Guid.NewGuid():N}.json");
        try
        {
            SharedFile.Change<SlowLog>(file, l => { l.Note(Start, 72); l.Put(new() { At = Start, Kind = SlowKind.Disk, File = "TiWorker", Name = "Actualización de Windows", Seconds = 360, Percent = 100 }); });
            var read = SharedFile.Load<SlowLog>(file);
            Assert.Equal(72, read.Day(Start)[SlowLog.SlotOf(Start)]);
            Assert.Equal("El disco estuvo al 100 % durante 6 minutos. Es normal y termina solo", read.Events[0].Text);
        }
        finally { foreach (var left in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(left); }
    }
}
