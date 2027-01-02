using Axentra.Core;
using Xunit;

public class MaterialTests
{
    [Fact]
    public void Without_choosing_everything_stays_as_it_is()
    {
        Assert.Null(new DockSettings().Material.Resolve());
        Assert.Null(new MaterialChoice { Everywhere = false }.Resolve());
        Assert.NotNull(new MaterialChoice { Blur = 10 }.Resolve());
    }

    [Fact]
    public void What_is_not_touched_comes_from_the_material()
    {
        var made = new MaterialChoice { Kind = "claro", Blur = 500, Contrast = 0 }.Resolve()!;
        var own = Material.Of("claro");
        Assert.Equal(own with { Blur = Material.MostBlur, Contrast = Material.LeastContrast }, made);
        Assert.False(made.IsDark);
    }

    [Fact]
    public void Each_material_is_different_and_only_the_plain_one_is_opaque()
    {
        Assert.Equal(6, Material.All.Select(m => m.Kind).Distinct().Count());
        Assert.Equal(["liso"], Material.All.Where(m => m.IsSolid).Select(m => m.Kind));
        Assert.Equal(1, Material.Of("liso").Cover);
        Assert.Equal(Material.Normal, Material.Of("uno de más adelante").Kind);
    }

    [Fact]
    public void More_blur_is_always_blurrier()
    {
        var all = Enumerable.Range(0, Material.MostBlur + 1).Select(b => (Material.All[1] with { Blur = b }).Glass).Select(g => g.Smaller * g.Blur).ToList();
        Assert.Equal(all.Order(), all);
        // La reducción no puede coincidir con la de siempre, o se usaría su imagen, con otro desenfoque.
        Assert.DoesNotContain(GlassKind.Frosted.Smaller, Enumerable.Range(0, 81).Select(b => (Material.All[1] with { Blur = b }).Glass.Smaller));
    }

    [Fact]
    public void The_choice_and_the_hidden_apps_are_kept()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "dock.json");
        DockSettings.Change(file, s => { s.Material = new() { Kind = "oscuro", Everywhere = false, Edge = 5 }; s.ShowInTray(@"C:\Uno.exe", false); s.ShowInTray(@"c:\uno.exe", false); });
        var kept = DockSettings.Load(file);
        Assert.Equal(("oscuro", false, 5, null), (kept.Material.Kind, kept.Material.Everywhere, kept.Material.Edge, kept.Material.Blur));
        Assert.Single(kept.HiddenTray);
        Assert.False(kept.ShowsInTray(@"C:\UNO.EXE"));
        kept.ShowInTray(@"C:\UNO.exe", true);
        Assert.True(kept.ShowsInTray(@"C:\Uno.exe"));
    }

    [Fact]
    public void Plain_icons_come_once_and_then_the_choice_stays()
    {
        var settings = new DockSettings { MacIcons = true };
        settings.TakePlain();
        Assert.Equal((false, true), (settings.MacIcons, settings.HasSeenPlain));
    }
}
