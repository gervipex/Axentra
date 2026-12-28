using System.Text.Json;
using Axentra.Core;
using Xunit;

public class GlassLookTests
{
    [Fact]
    public void Each_glass_has_its_own_name_and_id()
    {
        Assert.Equal(Enum.GetValues<GlassLook>(), GlassKind.All.Select(k => k.Look));
        Assert.Equal(GlassKind.All.Count, GlassKind.All.Select(k => k.Id).Distinct().Count());
        Assert.All(GlassKind.All, k => Assert.Same(k, GlassKind.Of(k.Id)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("uno que ya no existe")]
    public void Without_a_known_choice_it_stays_as_it_was(string? id) => Assert.Equal(GlassLook.Frosted, GlassKind.Of(id).Look);

    [Fact]
    public void The_strength_goes_from_its_base_to_opaque() => Assert.All(GlassKind.All, k =>
    {
        Assert.Equal(k.Base, k.Strength(0), 6);
        Assert.Equal(1, k.Strength(1), 6);
        Assert.True(k.Strength(0.3) < k.Strength(0.6));
    });

    [Fact]
    public void The_choice_is_kept_and_the_rest_is_not_written()
    {
        var json = JsonSerializer.Serialize(new DockSettings { BarGlass = "ahumado" });
        Assert.DoesNotContain("BarKind", json);
        Assert.DoesNotContain("BarStrength", json);
        Assert.Equal(GlassLook.Smoked, JsonSerializer.Deserialize<DockSettings>(json)!.BarKind.Look);
    }
}
