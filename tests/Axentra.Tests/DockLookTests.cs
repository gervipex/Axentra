using Xunit;
using System.Text.Json;
using Axentra.Core;

namespace Axentra.Tests;

public sealed class DockLookTests
{
    [Theory]
    [InlineData("{}", DockSettings.WhenMaximized)]
    [InlineData("""{ "HidesForWindows": false }""", DockSettings.Never)] // lo elegido antes de la 0.8.17
    [InlineData("""{ "HidesForWindows": false, "DockHides": "siempre" }""", DockSettings.Always)]
    [InlineData("""{ "DockHides": "otra cosa" }""", DockSettings.WhenMaximized)]
    public void The_old_choice_of_when_to_hide_is_kept(string saved, string expected)
    {
        var settings = JsonSerializer.Deserialize<DockSettings>(saved)!;
        Assert.Equal((expected, expected != DockSettings.Never), (settings.DockHiding, settings.StepsAside));
    }

    [Fact]
    public void Sizes_out_of_range_are_brought_back()
    {
        var wild = new DockSettings { DockAir = 900, DockEdge = -5, DockSpace = 9000, DockRound = 900, ZoomSize = 5 };
        Assert.Equal((DockSettings.MostAir, 0, 2.6, 0.5, 1.1), (wild.ShownAir, wild.ShownEdge, wild.SpaceScale, wild.RoundScale, wild.ZoomScale));
        var normal = new DockSettings();
        Assert.Equal((0, 6, 1.0, 0.38, 1.65), (normal.ShownAir, normal.ShownEdge, normal.SpaceScale, normal.RoundScale, normal.ZoomScale));
        Assert.Equal((24, 48), (normal.TraySide, new DockSettings { TrayIcon = 500 }.TraySide));
    }

    [Fact]
    public void Recent_documents_are_only_those_the_program_opens()
    {
        (string, string)[] files = [("a.docx", @"C:\a.docx"), ("b.png", @"C:\b.png"), ("c.DOCX", @"C:\c.DOCX"), ("d.docx", @"C:\d.docx")];
        string? Opener(string extension) => extension.ToLowerInvariant() is ".docx" ? @"C:\Word.exe" : null;
        Assert.Equal(["a.docx", "c.DOCX"], RecentFiles.Of(files, Opener, @"c:\word.EXE", 2).Select(f => f.Name));
        Assert.Empty(RecentFiles.Of(files, Opener, @"C:\Paint.exe", 8));
    }
}
