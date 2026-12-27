using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class GameTests : TempFolder
{
    [Fact]
    public void Web_pages_and_folders_are_extras_but_games_are_not()
    {
        LaunchItem Url(string name, string address) { var path = Path.Combine(Root, name + ".url"); File.WriteAllText(path, $"[InternetShortcut]\r\nURL={address}\r\n"); return new(name, path); }
        var (page, game) = (Url("Marca en internet", "https://example.com"), Url("Carreras", "steam://rungameid/1"));
        Assert.Equal((true, false, false, true), (Apps.IsExtra(page), Apps.IsGame(page), Apps.IsExtra(game), Apps.IsGame(game)));
    }

    [Fact]
    public void The_busiest_part_of_the_card_counts()
    {
        Assert.Equal(0, GraphicsMeter.Busiest([]));
        Assert.Equal(70, GraphicsMeter.Busiest([("pid_1_luid_0x0_phys_0_eng_0_engtype_3D", 50), ("pid_2_luid_0x0_phys_0_eng_0_engtype_3D", 20), ("pid_1_luid_0x0_phys_0_eng_1_engtype_Copy", 40)]));
    }

    [Fact]
    public void Old_frame_settings_leave_nothing_behind()
    {
        var file = Path.Combine(Root, "juegos.json");
        File.WriteAllText(file, """{ "Enabled": true, "Design": 2 }""");
        File.WriteAllText(file + ".copia", "{}");
        Assert.True(OldFrames.Clean(file));
        Assert.Empty(Directory.GetFiles(Root, "juegos*"));
        // Solo en GitHub: cambia un grupo de Windows. Que no estuviera dentro no es un fallo.
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        File.WriteAllText(file, """{ "HasPermission": true }""");
        Assert.True(OldFrames.Clean(file));
    }
}
