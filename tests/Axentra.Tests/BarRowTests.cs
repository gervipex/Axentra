using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class BarRowTests
{
    [Theory]
    [InlineData(5), InlineData(19), InlineData(25), InlineData(30)]
    public void Icons_never_touch_what_is_beside_them(int count)
    {
        const double size = 24, inset = 7, left = 180, right = 1010;
        var gap = BarRow.Gap(count, size, inset, left, right, 12);
        var (middle, half) = (BarRow.Middle(count, size, gap, inset, left, right, 768), BarRow.Half(count, size, gap, inset));
        Assert.InRange(gap, 3, 12);
        Assert.True(middle - half >= left - 0.01 && middle + half <= right + 0.01, $"de {middle - half} a {middle + half}");
    }

    [Fact]
    public void Row_is_centered_when_it_fits() => Assert.Equal(960, BarRow.Middle(8, 24, 10, 7, 200, 1500, 960));
}
