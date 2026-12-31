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

    // Pantalla pequeña: no caben ni juntos, así que menguan todos por igual.
    [Theory]
    [InlineData(20, 700), InlineData(30, 700), InlineData(18, 560)]
    public void On_a_small_screen_icons_shrink_instead_of_touching(int count, double right)
    {
        const double inset = 7, left = 120;
        var size = BarRow.Size(count, 24, inset, left, right);
        var gap = BarRow.Gap(count, size, inset, left, right, 12);
        var (middle, half) = (BarRow.Middle(count, size, gap, inset, left, right, 500), BarRow.Half(count, size, gap, inset));
        Assert.InRange(size, 14, 24);
        Assert.True(middle - half >= left - 0.01 && middle + half <= right + 0.01, $"de {middle - half} a {middle + half}");
    }

    [Fact]
    public void Icons_keep_their_size_when_they_fit() => Assert.Equal(24, BarRow.Size(25, 24, 7, 180, 1010));

    [Fact]
    public void Row_is_centered_when_it_fits() => Assert.Equal(960, BarRow.Middle(8, 24, 10, 7, 200, 1500, 960));
}
