using Axentra.Core;
using Xunit;

public class WallpaperColorTests
{
    // Trozos de un color, cada uno con las partes que ocupa.
    private static byte[] Picture(params (int Color, int Count)[] parts) =>
        parts.SelectMany(p => Enumerable.Repeat(new[] { (byte)p.Color, (byte)(p.Color >> 8), (byte)(p.Color >> 16), (byte)255 }, p.Count)).SelectMany(b => b).ToArray();

    private static double Apart(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 2 * Math.PI));
    private static double HueOf(int c) => Tone.Of((byte)(c >> 16), (byte)(c >> 8), (byte)c).Hue;

    [Theory]
    [InlineData(0x6E46D6), InlineData(0xF4694C), InlineData(0x2F6FD0), InlineData(0xE2457A), InlineData(0x27CFC0), InlineData(0xE00020)]
    public void The_color_that_stands_out_wins_over_grays(int color)
    {
        var found = WallpaperColor.Of(Picture((0x101014, 500), (0xF4F4F4, 300), (color, 200)), "a");
        Assert.NotNull(found.Hue);
        Assert.True(Apart(found.Hue.Value, HueOf(color)) < 0.12, $"{found.Hue} no es {HueOf(color)}");
        Assert.True(Apart(Tone.Of(found.ForLight().R, found.ForLight().G, found.ForLight().B).Hue, HueOf(color)) < 0.2);
    }

    [Fact]
    public void A_picture_without_color_gives_a_gray()
    {
        var found = WallpaperColor.Of(Picture((0x202020, 500), (0xC8C8C8, 500), (0xFF0000, 5)), "a");
        Assert.Null(found.Hue);
        var (r, g, b) = found.ForLight();
        Assert.InRange(Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)), 0, 40);
        Assert.Null(WallpaperColor.Of([], "a").Hue);
    }

    [Fact]
    public void White_letters_can_be_read_on_any_of_them()
    {
        for (var hue = 0.0; hue < 6.28; hue += 0.05)
            foreach (var chroma in new[] { 0.04, 0.15, 0.3 })
            {
                var color = new WallpaperColor { Hue = hue, Chroma = chroma };
                var (light, dark) = (color.ForLight(), color.ForDark());
                Assert.True(Tone.Of(light.R, light.G, light.B).OnWhite() >= 4.5);
                Assert.True(21 / Tone.Of(dark.R, dark.G, dark.B).OnWhite() >= 8, "sobre negro");
            }
    }

    [Fact]
    public void A_moving_wallpaper_keeps_its_color_until_it_is_gone_twice()
    {
        var (violet, orange) = (0x7B4FE0, 0xF08030);
        var first = new WallpaperColor { Source = "foto" }.After(Picture((violet, 700), (orange, 300)));
        Assert.True(Apart(first.Hue!.Value, HueOf(violet)) < 0.12);
        // Otra escena con más naranja, pero el violeta sigue ahí.
        Assert.Same(first, first.After(Picture((violet, 250), (orange, 750))));
        var once = first.After(Picture((orange, 1000)));
        Assert.Equal((first.Hue, 1), (once.Hue, once.Missing));
        Assert.Equal((first.Hue, 0), (once.After(Picture((violet, 1000))).Hue, once.After(Picture((violet, 1000))).Missing));
        Assert.True(Apart(once.After(Picture((orange, 1000))).Hue!.Value, HueOf(orange)) < 0.12);
    }

    [Fact]
    public void It_is_kept_between_runs()
    {
        var file = Path.Combine(Path.GetTempPath(), $"axentra-{Guid.NewGuid():N}.json");
        try
        {
            SharedFile.Change<WallpaperColor>(file, c => (c.Source, c.Hue, c.Chroma) = ("animado", 1.5, 0.2));
            var saved = SharedFile.Load<WallpaperColor>(file);
            Assert.Equal(("animado", 1.5, 0.2), (saved.Source, saved.Hue!.Value, saved.Chroma));
        }
        finally { foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(f); }
    }

    [Fact]
    public void The_edge_always_has_five_different_colors()
    {
        foreach (var picture in new[] { Picture((0x7B4FE0, 900)), Picture((0x7B4FE0, 500), (0xF08030, 400)), Picture((0x27CFC0, 200), (0xFFD257, 200), (0xE8395B, 200), (0x2F6FD0, 200), (0xA04BC0, 200), (0x30C040, 200)) })
        {
            var color = WallpaperColor.Of(picture, "a");
            Assert.Equal(WallpaperColor.Most, color.Hues!.Count);
            Assert.Equal(WallpaperColor.Most, color.ForEdge().Distinct().Count());
        }
        // Los del fondo están entre ellos.
        var two = WallpaperColor.Of(Picture((0x7B4FE0, 500), (0xF08030, 400)), "a").Hues!;
        Assert.All(new[] { 0x7B4FE0, 0xF08030 }, c => Assert.Contains(two, h => Apart(h, HueOf(c)) < 0.2));
    }

    [Fact]
    public void A_gray_wallpaper_gives_a_silver_edge()
    {
        var gray = WallpaperColor.Of(Picture((0x404040, 100)), "a");
        Assert.Equal(WallpaperColor.Most, gray.ForEdge().Count);
        Assert.All(gray.ForEdge(), c => Assert.InRange(Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)), 0, 45));
        Assert.Equal(WallpaperColor.Most, new WallpaperColor().ForEdge().Count);
    }
}
