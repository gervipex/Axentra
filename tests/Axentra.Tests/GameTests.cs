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

public class PlayingTests
{
    [Theory]
    [InlineData(@"D:\SteamLibrary\steamapps\common\EA SPORTS FC 26\FC26.exe", false, true)]
    [InlineData(@"C:\Program Files\EA Games\EA SPORTS FC 26\FC26.exe", false, true)]
    [InlineData(@"C:\Program Files\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe", false, true)]
    [InlineData(@"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", true, false)]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe", true, false)]
    [InlineData(@"C:\Juegos\Otro\otro.exe", true, true)]
    [InlineData(@"C:\Juegos\Otro\otro.exe", false, false)]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", true, false)]
    [InlineData(@"C:\Windows\System32\Mystify.scr", true, false)]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    public void Games_are_told_from_videos_and_launchers(string? path, bool fillsScreen, bool expected) => Assert.Equal(expected, Games.IsGame(path, fillsScreen));

    [Fact]
    public void Anti_cheats_are_left_alone()
    {
        Assert.All(["EAAntiCheat.GameService", "EasyAntiCheat_EOS", "BEService_x64", "vgc"], n => Assert.True(Games.IsGuard(n)));
        Assert.All(["chrome", "svchost", "Axentra"], n => Assert.False(Games.IsGuard(n)));
    }
}
