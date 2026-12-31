using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class MissionTests
{
    private static ScreenRect At(int x, int y, int width, int height) => new() { Left = x, Top = y, Right = x + width, Bottom = y + height };
    private static IReadOnlyList<MissionSpot> Place(params ScreenRect[] windows) => MissionLayout.Place(windows, 20, 140, 1880, 860, 28, 34);

    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(5), InlineData(8), InlineData(13), InlineData(30)]
    public void AllFitWithoutTouching(int count)
    {
        var random = new Random(count);
        var windows = Enumerable.Range(0, count).Select(_ => At(random.Next(-20, 900), random.Next(0, 500), random.Next(200, 1920), random.Next(120, 1040))).ToArray();
        var spots = Place(windows);
        for (var i = 0; i < count; i++)
        {
            var s = spots[i];
            Assert.True(s.X >= 20 && s.Y >= 140 && s.X + s.Width <= 1900.01 && s.Y + s.Height + 34 <= 1000.01);
            Assert.True(s.Width <= windows[i].Width + 0.01); // nunca más grande que la de verdad
            Assert.Equal((double)windows[i].Width / windows[i].Height, s.Width / s.Height, 3);
            for (var j = 0; j < i; j++) Assert.False(s.X < spots[j].X + spots[j].Width && spots[j].X < s.X + s.Width && s.Y < spots[j].Y + spots[j].Height && spots[j].Y < s.Y + s.Height);
        }
    }

    [Fact]
    public void SideBySideKeepTheirSides()
    {
        var spots = Place(At(960, 0, 960, 1040), At(0, 0, 960, 1040));
        Assert.True(spots[1].X < spots[0].X);
        Assert.Equal(spots[0].Y, spots[1].Y);
    }

    [Fact] public void NothingOpenIsNoSpots() => Assert.Empty(Place());

    [Fact]
    public void ArrowsGoToTheNeighbour()
    {
        MissionSpot Spot(double x, double y) => new(x, y, 100, 80, x, 100);
        MissionSpot[] four = [Spot(0, 0), Spot(200, 0), Spot(0, 200), Spot(200, 200)];
        Assert.Equal(1, MissionLayout.Next(four, 0, 1, 0));
        Assert.Equal(2, MissionLayout.Next(four, 0, 0, 1));
        Assert.Equal(1, MissionLayout.Next(four, 3, 0, -1));
        Assert.Equal(0, MissionLayout.Next(four, 0, -1, 0));
        Assert.Equal(0, MissionLayout.Next(four, -1, 1, 0));
        Assert.Equal(-1, MissionLayout.Next([], -1, 1, 0));
    }

    [Fact]
    public void ReadsTheDesktopsWindowsSaves()
    {
        var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal([one, two], VirtualDesktops.Split([.. one.ToByteArray(), .. two.ToByteArray()]));
        Assert.Empty(VirtualDesktops.Split(null));
        Assert.Empty(VirtualDesktops.Split(new byte[7]));
    }

    [Fact]
    public void NamesAreOursAndCanBeUndone()
    {
        VirtualDesktop[] all = [new(Guid.NewGuid()), new(Guid.NewGuid(), "De Windows")];
        var settings = new MissionSettings();
        Assert.Equal("Escritorio 1", settings.NameOf(all, 0));
        Assert.Equal("De Windows", settings.NameOf(all, 1));
        settings.Rename(all[0].Id, "  Trabajo ");
        settings.Rename(all[1].Id, new('a', 90));
        Assert.Equal("Trabajo", settings.NameOf(all, 0));
        Assert.Equal(40, settings.NameOf(all, 1).Length);
        settings.Rename(all[0].Id, " ");
        Assert.Equal("Escritorio 1", settings.NameOf(all, 0));
    }

    [Fact]
    public void NamesSurviveSaving()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var id = Guid.NewGuid();
        try
        {
            SharedFile.Change<MissionSettings>(file, s => { s.Rename(id, "Juegos"); s.ShowsMinimized = false; });
            var read = SharedFile.Load<MissionSettings>(file);
            Assert.Equal("Juegos", read.Names[id]);
            Assert.False(read.ShowsMinimized);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void ItsShortcuts()
    {
        var shortcuts = new ShortcutSettings();
        Assert.Equal(ShortcutSettings.Mission, shortcuts.Find(new(0x26, Ctrl: true)));
        Assert.Null(shortcuts.Find(new(0x72)));
        Assert.Null(shortcuts.Find(new(0x25, Ctrl: true)));
        Assert.All(ShortcutSettings.All, i => Assert.Null(i.Keys.Problem));
        Assert.Equal(ShortcutSettings.All.Count, ShortcutSettings.All.Select(i => i.Keys).Distinct().Count());
    }
}
