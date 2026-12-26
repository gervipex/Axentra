using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class TimeTests
{
    [Theory]
    [InlineData(0, 5, "12:05 a. m.", "00:05")] [InlineData(9, 30, "9:30 a. m.", "09:30")]
    [InlineData(12, 0, "12:00 p. m.", "12:00")] [InlineData(13, 5, "1:05 p. m.", "13:05")] [InlineData(23, 59, "11:59 p. m.", "23:59")]
    public void The_clock_reads_in_12_or_24_hours(int hour, int minute, string twelve, string all)
    {
        var time = new DateTime(2026, 1, 2, hour, minute, 0);
        Assert.Equal((twelve, all), (Format.Time(time, false).Replace('\u00a0', ' '), Format.Time(time, true)));
    }

    [Fact]
    public void A_notification_shows_what_it_says_and_where_it_leads()
    {
        var said = Notices.Parse("""<toast launch="https://a.b/c" activationType="protocol"><visual><binding template="ToastGeneric"><text>Hola</text><text>Uno</text><text>Dos</text><text placement="attribution">Web</text></binding></visual></toast>""");
        Assert.Equal(("Hola", "Uno\nDos", "https://a.b/c", true), said);
        Assert.Null(Notices.Parse("<toast/>"));
        Assert.Null(Notices.Parse("roto"));
    }

    [Theory]
    [InlineData(20, "ahora")] [InlineData(300, "hace 5 min")] [InlineData(7300, "hace 2 h")] [InlineData(86400, "ayer")]
    public void Time_since_is_short(int seconds, string expected)
    {
        var now = new DateTime(2026, 5, 10, 18, 0, 0);
        Assert.Equal(expected, Format.Ago(now.AddSeconds(-seconds), now));
    }
}
