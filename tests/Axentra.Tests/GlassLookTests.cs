using Axentra.Core;
using Xunit;

public class GlassLookTests
{
    [Fact]
    public void The_strength_goes_from_its_base_to_opaque()
    {
        foreach (var kind in new[] { GlassKind.Frosted, GlassKind.Bar })
        {
            Assert.Equal(kind.Base, kind.Strength(0), 6);
            Assert.Equal(1, kind.Strength(1), 6);
            Assert.True(kind.Strength(0.3) < kind.Strength(0.6));
        }
    }

    [Fact]
    public void The_chosen_look_keeps_a_taller_bar()
    {
        var (normal, tall) = (new DockSettings { BarClear = 20 }, new DockSettings { BarSize = 50 });
        normal.TakeVivid(); tall.TakeVivid();
        Assert.Equal((40, 78, true), (normal.BarTall, normal.BarClear, normal.HasSeenVivid));
        Assert.Equal((50, 0.36), (tall.BarTall, Math.Round(tall.BarStrength, 2)));
    }
}
