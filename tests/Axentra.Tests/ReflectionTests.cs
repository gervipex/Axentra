using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class ReflectionTests
{
    [Fact]
    public void What_touches_the_bar_ends_on_top()
    {
        byte[] rows = [1, 1, 2, 2, 3, 3];
        Assert.Equal([3, 3, 2, 2, 1, 1], Reflection.Flip(rows, 2));
    }

    [Fact]
    public void It_changes_little_by_little()
    {
        byte[] from = [0, 200], to = [100, 0];
        Assert.Equal([50, 100], Reflection.Mix(from, to, 0.5));
        Assert.Equal(to, Reflection.Mix(from, to, 1));
    }

    [Fact]
    public void A_blinking_cursor_does_not_count()
    {
        var before = new byte[4000];
        var now = new byte[4000];
        for (var i = 0; i < 8; i++) now[i] = 255;
        Assert.False(Reflection.Differs(before, now));
        Array.Fill<byte>(now, 40, 0, 2000);
        Assert.True(Reflection.Differs(before, now));
    }

    [Theory]
    [InlineData(0.2, null, true)]
    [InlineData(0.9, true, false)]
    [InlineData(0.57, true, true)]
    [InlineData(0.52, false, false)]
    [InlineData(0.3, false, true)]
    public void Letters_do_not_flicker_at_half_light(double light, bool? was, bool isDark) => Assert.Equal(isDark, Reflection.IsDark(light, was));
}
