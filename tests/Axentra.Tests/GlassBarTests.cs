using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class GlassBarTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_bar_floats_and_stays_in_sight_until_told_otherwise()
    {
        var bar = new DockSettings { Style = DockSettings.GlassBar };
        Assert.Equal((DockSettings.BarLift, false), (bar.ShownLift, bar.StepsAside));
        (bar.BarFloats, bar.BarStepsAside) = (false, true);
        Assert.Equal((0, true), (bar.ShownLift, bar.StepsAside));
        Assert.Equal((0, true), (new DockSettings().ShownLift, new DockSettings { BarStepsAside = false }.StepsAside)); // el dock no cambia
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
        Assert.Null(watch.Shown(null, Now));
    }
}
