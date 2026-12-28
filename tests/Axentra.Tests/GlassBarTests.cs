using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class GlassBarTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_bar_goes_from_side_to_side_and_stays_in_sight_until_told_otherwise()
    {
        var bar = new DockSettings { Style = DockSettings.GlassBar };
        Assert.Equal((0, false), (bar.ShownLift, bar.StepsAside));
        (bar.BarFloats, bar.BarStepsAside) = (true, true);
        Assert.Equal((DockSettings.BarLift, true), (bar.ShownLift, bar.StepsAside));
        Assert.Equal((0, true), (new DockSettings().ShownLift, new DockSettings { BarStepsAside = false }.StepsAside)); // el dock no cambia
    }

    [Fact]
    public void Outputs_lose_the_name_of_the_card_unless_two_would_look_the_same()
    {
        Assert.Equal(["Altavoces", "Audífonos"], AudioOutput.ShortNames(["Altavoces (Realtek(R) Audio)", "Audífonos (MX-T50)"]));
        Assert.Equal(["Altavoces (A)", "Altavoces (B)", "Monitor"], AudioOutput.ShortNames(["Altavoces (A)", "Altavoces (B)", "Monitor"]));
    }

    [Fact]
    public void Notices_are_counted_on_the_icon_of_the_app_that_sent_them()
    {
        LinkInfo? Find(string app) => app switch
        {
            "Chrome" => new(@"C:\m\Chrome.lnk", @"C:\Chrome\chrome.exe", "", "Chrome"),
            "com.squirrel.slack.slack" => new(@"C:\m\Slack.lnk", @"C:\slack\Update.exe", "--processStart \"slack.exe\"", app),
            _ => null,
        };
        string Of(LinkInfo link) => DockApps.KeyOf(link).ToLowerInvariant();
        Assert.Equal(Of(Find("Chrome")!), NoticeCounts.KeyOf("Chrome", Find));
        Assert.Equal(Of(Find("com.squirrel.slack.slack")!), NoticeCounts.KeyOf("com.squirrel.slack.slack", Find));
        var store = new LinkInfo(StoreApps.Prefix + "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", "", "", null);
        Assert.Equal(Of(store), NoticeCounts.KeyOf("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", Find));
        Assert.Equal("windows.systemtoast.usb", NoticeCounts.KeyOf("Windows.SystemToast.USB", Find)); // no es de ningún icono
    }

    [Fact]
    public void Seen_notices_do_not_count()
    {
        (string, DateTime) At(string key, int minutes) => (key, Now.AddMinutes(minutes));
        var counts = NoticeCounts.Count([At("a", 1), At("a", 5), At("a", 9), At("b", 2), At("b", -3), At("c", -1)], seen: Now, new Dictionary<string, DateTime> { ["a"] = Now.AddMinutes(5) });
        Assert.Equal(1, counts["a"]); // las de antes de abrirlo ya se han visto
        Assert.Equal(1, counts["b"]);
        Assert.False(counts.ContainsKey("c"));
    }

    [Theory]
    [InlineData(50, false, 4, 54, false)] [InlineData(98, false, 4, 100, false)] [InlineData(2, false, -4, 0, false)]
    [InlineData(40, true, 4, 44, false)] [InlineData(40, true, -4, 36, true)] // al subir se vuelve a oír; al bajar no
    public void The_wheel_moves_the_volume(int percent, bool muted, int by, int expected, bool silent) =>
        Assert.Equal((expected, silent), Volume.After((percent, muted), by));

    [Fact]
    public void Music_shows_up_when_it_plays_and_leaves_a_while_after_the_pause()
    {
        var (watch, playing) = (new MusicWatch(), new MusicNow("Canción", "Artista", "x", true, true, true));
        var paused = playing with { IsPlaying = false };
        Assert.Null(watch.Shown(paused, Now)); // una pestaña en pausa desde hace horas no sale
        Assert.Equal(playing, watch.Shown(playing, Now));
        Assert.Equal(paused, watch.Shown(paused, Now.AddMinutes(1)));
        Assert.Null(watch.Shown(paused, Now.AddMinutes(3)));
        Assert.Null(watch.Shown(null, Now.AddMinutes(4)));
        Assert.Equal(playing, watch.Shown(playing, Now.AddMinutes(5)));
        Assert.Equal(playing, watch.Shown(null, Now.AddMinutes(5).AddSeconds(1))); // cambia de canción
        Assert.Null(watch.Shown(null, Now.AddMinutes(5).AddSeconds(4)));
    }

    [Fact]
    public void After_pressing_next_the_old_song_never_comes_back()
    {
        MusicNow first = new("Uno", "A", "x", true, true, true), half = new("Dos", "A", "x", true, true, true), second = new("Dos", "B", "x", true, true, true);
        var says = first;
        MusicFeed.Ask(() => { }, () => says, _ => { });
        Assert.Equal(first, MusicFeed.ForBar);
        // Sigue diciendo la de antes, después nada, después solo el nombre nuevo, y por fin todo.
        var answers = new Queue<MusicNow?>([first, first, null, half, second, second, first]);
        MusicFeed.Ask(() => { }, () => { Assert.Equal(first, MusicFeed.Read(TimeSpan.Zero)); return answers.Dequeue(); }, _ => { });
        Assert.Equal((second, second), (MusicFeed.ForBar, MusicFeed.Latest));
    }

    [Fact]
    public void Only_what_is_heard_goes_in_the_sound_panel()
    {
        AppVolume music = new("m.exe", "Música", 30, false, true, true), game = new("j.exe", "Juego", 80, false, true), call = new("l.exe", "Llamada", 100, true, true);
        var playing = new PlayingApps();
        Assert.Equal([music, call], playing.Shown([music, game, call], Now)); // lo silenciado sigue, para poder volver a oírlo
        var quiet = music with { IsHeard = false };
        Assert.Equal([quiet], playing.Shown([quiet, game], Now.AddSeconds(3)));
        Assert.Empty(playing.Shown([quiet, game], Now.AddSeconds(9)));
        Assert.Equal([game with { IsHeard = true }], playing.Shown([quiet, game with { IsHeard = true }], Now.AddSeconds(10)));
    }

    [Fact]
    public void The_line_of_a_song_moves_on_between_readings_and_stops_when_paused()
    {
        static TimeSpan Seconds(double value) => TimeSpan.FromSeconds(value);
        var line = MusicLine.From(Seconds(10), Seconds(210), Seconds(60), Now, true, true)!;
        Assert.Equal((Seconds(50), Seconds(65), Seconds(200)), (line.PlaceAt(Now), line.PlaceAt(Now.AddSeconds(15)), line.PlaceAt(Now.AddMinutes(9))));
        Assert.Equal(Seconds(50), (line with { IsPlaying = false }).PlaceAt(Now.AddSeconds(15)));
        Assert.Equal(Seconds(50), (line with { At = default }).PlaceAt(Now));
        Assert.Null(MusicLine.From(default, default, Seconds(60), Now, true, true)); // una emisora
    }

    [Theory]
    [InlineData("Spotify.exe", @"C:\Users\a\AppData\Roaming\Spotify\Spotify.exe")]
    [InlineData("MSEdge", @"C:\Edge\msedge.exe")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", @"C:\Program Files\WindowsApps\SpotifyAB.SpotifyMusic_1.2_x64__zpdnekdrzrea0\Spotify.exe")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", @"C:\Program Files\WindowsApps\Microsoft.ZuneMusic_11.1_x64__8wekyb3d8bbwe\Microsoft.Media.Player.exe")]
    public void The_volume_in_the_song_panel_is_the_one_of_its_program(string app, string path)
    {
        AppVolume game = new(@"C:\Juegos\fc.exe", "Juego", 80, false, true, true), music = new(path, "Música", 30, false, true, true);
        Assert.Equal(music, MusicApp.Find(app, [game, music]));
        Assert.Equal(game, MusicApp.Find("308046B0AF4A39CB", [game]));
        Assert.Null(MusicApp.Find("308046B0AF4A39CB", [game, music]));
    }
}
