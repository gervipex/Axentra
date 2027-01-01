using Axentra.Core;
using Xunit;

public class GenieTests
{
    private static ScreenRect Rect(int left, int top, int right, int bottom) => new() { Left = left, Top = top, Right = right, Bottom = bottom };

    [Theory]
    [InlineData(DockSide.Bottom)]
    [InlineData(DockSide.Left)]
    [InlineData(DockSide.Right)]
    public void The_whole_drawing_follows_the_same_shape_as_the_strips(DockSide side)
    {
        var window = Rect(200, 100, 1200, 800);
        var icon = side switch { DockSide.Left => Rect(4, 400, 52, 448), DockSide.Right => Rect(1868, 400, 1916, 448), _ => Rect(900, 1020, 948, 1068) };
        foreach (var progress in new[] { 0, 0.2, 0.5, 0.8 })
        {
            var curve = GenieShape.Curve(window, icon, side, progress);
            var slice = GenieShape.At(window, icon, side, progress, 700)[350];
            if (!slice.IsSeen) continue; // ya está dentro del icono
            var first = slice.Place;
            var (at, a, b) = side == DockSide.Bottom ? (first.Top, first.Left, first.Right) : (first.Left, first.Top, first.Bottom);
            Assert.Equal(curve.First + curve.Length / 2 + curve.Slide, at, 1.5);
            var near = Math.Clamp(Math.Abs(at - curve.Start) / Math.Abs(curve.End - curve.Start), 0, 1);
            var narrow = (0.5 - 0.5 * Math.Cos(Math.PI * near)) * curve.Bend;
            Assert.Equal(curve.From + (curve.NarrowFrom - curve.From) * narrow, a, 3.0);
            Assert.Equal(curve.To + (curve.NarrowTo - curve.To) * narrow, b, 3.0);
        }
    }

    [Fact]
    public void The_sides_finish_bending_when_the_window_reaches_its_place()
    {
        foreach (var (aside, gap, travel) in new[] { (380.0, 330.0, 830.0), (700, 8, 1000), (0, 200, 600), (900, 600, 700) })
        {
            Assert.Equal((0, 0), GenieShape.Phases(0, aside, gap, travel));
            var reached = Enumerable.Range(0, 1001).First(i => GenieShape.Phases(i / 1000.0, aside, gap, travel).Slide * travel >= gap) / 1000.0;
            Assert.InRange(GenieShape.Phases(reached, aside, gap, travel).Bend, 0.99, 1);
            Assert.InRange(GenieShape.Phases(1, aside, gap, travel).Slide, 0.9999, 1.0001);
        }
    }

    [Fact]
    public void A_window_goes_in_through_the_edge_of_its_place_and_ends_inside()
    {
        var icon = Rect(900, 1020, 948, 1068);
        Assert.Equal(1020, GenieShape.Curve(Rect(200, 100, 1200, 800), icon, DockSide.Bottom, 0.5).End);
        Assert.Equal(1040, GenieShape.Curve(Rect(0, 0, 1920, 1040), icon, DockSide.Bottom, 0.5).End); // ya lo tapaba
        Assert.DoesNotContain(GenieShape.At(Rect(200, 100, 1200, 800), icon, DockSide.Bottom, 1, 60), s => s.IsSeen);
    }

    [Fact]
    public void A_window_half_out_of_the_screen_has_no_whole_picture()
    {
        ScreenRect[] screens = [Rect(0, 0, 1920, 1080), Rect(1920, 0, 3840, 1080)];
        Assert.Equal(Rect(0, 0, 1920, 1040), Genie.Inside(Rect(-8, -8, 1920, 1040), screens));
        Assert.Equal(Rect(1800, 10, 2500, 500), Genie.Inside(Rect(1800, 10, 2500, 500), screens));
        Assert.Null(Genie.Inside(Rect(-300, 10, 500, 500), screens));
        Assert.Null(Genie.Inside(Rect(0, 0, 100, 100), []));
    }

    [Fact]
    public void La_imagen_que_da_la_ventana_se_queda_sin_su_borde_invisible()
    {
        const int wide = 6, tall = 4;
        var pixels = new byte[wide * tall * 4];
        for (var y = 0; y < tall - 1; y++) for (var x = 1; x < wide - 1; x++) pixels[(y * wide + x) * 4] = (byte)(10 * y + x);
        var cut = new FullPicture(wide, tall, pixels).Cut(1, 0, 4, 3)!;
        Assert.Equal((4, 3), (cut.Width, cut.Height));
        Assert.Equal([1, 2, 3, 4, 11, 12, 13, 14, 21, 22, 23, 24], Enumerable.Range(0, 12).Select(i => (int)cut.Pixels[i * 4]));
        Assert.Null(new FullPicture(wide, tall, pixels).Cut(-1, 0, 4, 3));
        Assert.Null(new FullPicture(wide, tall, pixels).Cut(3, 0, 4, 3));
    }

    [Fact]
    public void Una_maximizada_no_se_lleva_la_raya_de_la_pantalla_vecina_ni_la_de_la_barra()
    {
        var (screen, work) = (Rect(0, 0, 2560, 1440), Rect(0, 0, 2560, 1392));
        Assert.Equal(work, Genie.WithoutOverhang(Rect(-8, -8, 2568, 1400), screen, work));
        Assert.Equal(work, Genie.WithoutOverhang(work, screen, work));
        Assert.Equal(screen, Genie.WithoutOverhang(Rect(-8, -8, 2568, 1448), screen, work)); // tapa la barra a propósito
        Assert.Equal(Rect(2560, 0, 4480, 1040), Genie.WithoutOverhang(Rect(2552, -8, 4488, 1048), Rect(2560, 0, 4480, 1080), Rect(2560, 0, 4480, 1040)));
    }

    [Fact]
    public void El_paso_es_una_curva_de_bezier_que_arranca_y_frena_igual()
    {
        Assert.Equal((0, 1), (GenieShape.Ease(-1), GenieShape.Ease(2)));
        Assert.Equal(0.5, GenieShape.Ease(0.5), 6);
        for (var t = 0.05; t < 1; t += 0.05)
        {
            Assert.Equal(1, GenieShape.Ease(t) + GenieShape.Ease(1 - t), 6);
            Assert.True(GenieShape.Ease(t) > GenieShape.Ease(t - 0.05));
            Assert.Equal(t, GenieShape.WhenAt(GenieShape.Ease(t)), 6);
        }
    }

    [Fact]
    public void Kept_pictures_come_back_once_and_the_oldest_leave()
    {
        static FullPicture Made(byte color) => new(4, 3, [.. Enumerable.Repeat(color, 48)]);
        var kept = new KeptPictures(most: 2);
        kept.Keep(1, Made(1)); kept.Keep(2, Made(2)); kept.Keep(2, Made(9)); kept.Keep(3, Made(3));
        Assert.Null(kept.Take(1));
        var back = kept.Take(2);
        Assert.Equal((4, 3, (byte)9), (back!.Width, back.Height, back.Pixels[47]));
        Assert.Null(kept.Take(2));
        kept.Forget(w => w == 3);
        Assert.Equal(0, kept.Count);
    }

    [Fact]
    public void The_edge_of_the_picture_shows_nothing_from_behind_the_window()
    {
        const int width = 12, height = 10;
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (x is >= 2 and < width - 2 && y is >= 2 and < height - 2) pixels.AsSpan((y * width + x) * 4, 4).Fill(7);
        Assert.All(new FullPicture(width, height, pixels).Trim(2).Pixels, p => Assert.Equal(7, p));
    }

    [Fact]
    public void The_small_picture_keeps_the_shape_and_the_colors()
    {
        var pixels = new byte[1000 * 620 * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (255, 255);
        var small = new FullPicture(1000, 620, pixels).Small(320);
        Assert.Equal((320, 198), (small.Width, small.Height));
        for (var i = 0; i < small.Pixels.Length; i += 4) Assert.Equal((255, 0, 255, 255), (small.Pixels[i], small.Pixels[i + 1], small.Pixels[i + 2], small.Pixels[i + 3]));
        var tiny = new FullPicture(3, 2, new byte[24]).Small(320);
        Assert.Equal((3, 2), (tiny.Width, tiny.Height));
    }
}
