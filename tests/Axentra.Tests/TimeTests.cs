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
}
