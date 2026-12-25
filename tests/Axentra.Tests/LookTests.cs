using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class LookTests
{
    private static IconImage Draw(int size, Func<int, int, bool> inside, byte tone)
    {
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                if (inside(x, y)) (pixels[(y * size + x) * 4], pixels[(y * size + x) * 4 + 1], pixels[(y * size + x) * 4 + 2], pixels[(y * size + x) * 4 + 3]) = (tone, tone, tone, 255);
        return new(size, pixels);
    }

    [Fact]
    public void Square_icons_are_rounded_and_loose_shapes_get_a_base()
    {
        var square = IconShape.Of(Draw(64, (x, y) => x >= 4 && x < 60 && y >= 4 && y < 60, 90))!;
        Assert.Equal((IconFill.Square, 4, 56, false), (square.Fill, square.Left, square.Width, square.IsPale));
        var circle = IconShape.Of(Draw(64, (x, y) => (x - 32) * (x - 32) + (y - 32) * (y - 32) < 900, 250))!;
        Assert.Equal((IconFill.Loose, true), (circle.Fill, circle.IsPale));
        Assert.Equal(IconFill.Loose, IconShape.Of(Draw(64, (x, y) => y is > 10 and < 40, 90))!.Fill);
        // Un círculo de un solo color presta su color a la base; un cuadrado o una figura alargada, no.
        Assert.Equal((0xFFFAFAFA, null, null), (circle.Rim, square.Rim, IconShape.Of(Draw(64, (x, y) => y is > 10 and < 40, 90))!.Rim));
        Assert.Null(IconShape.Of(Draw(16, (_, _) => false, 0)));
    }

    [Fact]
    public void Only_an_untouched_grid_becomes_the_mac_one()
    {
        var old = new LauncherSettings { Columns = 8, Rows = 5, IconSize = 60, Darkness = 70 };
        old.UseMacGrid();
        Assert.Equal((7, 5, 84, true), (old.Columns, old.Rows, old.IconSize, old.HasMacGrid));
        var chosen = new LauncherSettings { Columns = 10, Rows = 5, IconSize = 60, Darkness = 70 };
        chosen.UseMacGrid();
        Assert.Equal((10, 60, true), (chosen.Columns, chosen.IconSize, chosen.HasMacGrid));
    }
}
