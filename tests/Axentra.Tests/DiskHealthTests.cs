using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class DiskHealthTests
{
    private static DiskHealth Ssd(int? wear, int health = 0, int? temperature = 40, long? errors = 0) =>
        new() { Id = "a", Name = "Prueba", Media = 4, Size = 1L << 40, Letters = "C", Wear = wear, Health = health, Temperature = temperature, Hours = 4800, Errors = errors };

    [Fact]
    public void Reads_what_Windows_answers()
    {
        var disks = DiskHealth.Parse("""[{"Id":"2","Name":"Otro","Media":3,"Size":1000,"Health":0,"Letters":"","Wear":null,"Temperature":null,"Hours":null,"Errors":null},{"Id":"1","Name":"Rápido","Media":4,"Size":1099511627776,"Health":0,"Letters":"CD","Wear":6,"Temperature":41,"Hours":4800,"Errors":0}]""");
        Assert.Equal(["Discos C y D", "Disco sin letra"], disks.Select(d => d.Title));
        Assert.Equal(94, disks[0].Left);
        Assert.Equal(("6 %", "41 °C", "200 días", "Ninguno"), (disks[0].WearText, disks[0].TemperatureText, disks[0].HoursText, disks[0].ErrorsText));
        Assert.Equal(("No se gasta", "No lo dice", "No lo dice", "No lo dice"), (disks[1].WearText, disks[1].TemperatureText, disks[1].HoursText, disks[1].ErrorsText));
        Assert.Empty(DiskHealth.Parse(""));
        Assert.Empty(DiskHealth.Parse("[]"));
    }

    [Theory]
    [InlineData(6, 0, 40, 0L, DiskState.Fine, "Bien")]
    [InlineData(null, 0, null, null, DiskState.Fine, "Bien")]
    [InlineData(82, 0, 40, 0L, DiskState.Look, "Le queda poco")]
    [InlineData(130, 0, 40, 0L, DiskState.Bad, "Le queda poco")]
    [InlineData(6, 2, 40, 0L, DiskState.Bad, "Va a fallar")]
    [InlineData(6, 1, 40, 0L, DiskState.Look, "Windows avisa")]
    [InlineData(6, 0, 40, 3L, DiskState.Look, "Ha dado errores")]
    [InlineData(6, 0, 75, 0L, DiskState.Look, "Muy caliente")]
    public void Says_how_it_is(int? wear, int health, int? temperature, long? errors, DiskState state, string text)
    {
        var disk = Ssd(wear, health, temperature, errors);
        Assert.Equal((state, text), (disk.State, disk.StateText));
        Assert.Equal(state == DiskState.Fine, disk.Advice is null);
    }

    [Fact]
    public void Tells_only_when_it_gets_worse()
    {
        var notes = new DiskNotes();
        Assert.Empty(notes.Note([Ssd(82)], DateTime.UtcNow)); // ya estaba así: se ve en la sección
        Assert.Empty(notes.Note([Ssd(83)], DateTime.UtcNow));
        Assert.Single(notes.Note([Ssd(96)], DateTime.UtcNow));
        Assert.Empty(notes.Note([Ssd(96)], DateTime.UtcNow));
        Assert.Single(new DiskNotes().Note([Ssd(6, health: 2)], DateTime.UtcNow));
        var hot = new DiskNotes { Disks = [Ssd(6)] };
        Assert.Empty(hot.Note([Ssd(6, temperature: 80)], DateTime.UtcNow));
    }

    [Fact]
    public void Keeps_the_counters_when_there_is_no_permission()
    {
        var notes = new DiskNotes();
        notes.Note([Ssd(82)], DateTime.UtcNow);
        var bare = Ssd(null, temperature: null, errors: null);
        bare.Hours = null;
        Assert.Empty(notes.Note([bare], DateTime.UtcNow));
        Assert.Equal(18, notes.Disks[0].Left);
        Assert.Null(notes.Disks[0].Temperature);
    }
}
