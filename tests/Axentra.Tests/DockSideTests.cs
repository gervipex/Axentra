using System.Text.Json;
using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class DockSideTests
{
    private static readonly ScreenRect Screen = new() { Left = 1920, Top = -200, Right = 3840, Bottom = 880 };

    [Theory]
    [InlineData(DockSide.Bottom)]
    [InlineData(DockSide.Left)]
    [InlineData(DockSide.Right)]
    public void A_point_survives_the_round_trip(DockSide side)
    {
        var frame = new DockFrame(side, 192);
        var (x, y, _, _) = frame.Place(300, 150, 0, 0);
        Assert.Equal((300.0, 150.0), frame.Flat(x, y));
    }

    [Fact]
    public void The_edge_of_the_dock_touches_its_side_of_the_screen()
    {
        // Lo pegado al borde, abajo, queda pegado al lado que toca.
        Assert.Equal((0.0, 40.0, 50.0, 60.0), new DockFrame(DockSide.Left, 200).Place(40, 150, 60, 50));
        Assert.Equal((150.0, 40.0, 50.0, 60.0), new DockFrame(DockSide.Right, 200).Place(40, 150, 60, 50));
        Assert.Equal((40.0, 150.0, 60.0, 50.0), new DockFrame(DockSide.Bottom, 200).Place(40, 150, 60, 50));
        var flat = new ScreenRect { Left = 10, Right = 110, Top = 150, Bottom = 200 };
        Assert.Equal(new ScreenRect { Left = 0, Right = 50, Top = 10, Bottom = 110 }, new DockFrame(DockSide.Left, 200).Place(flat, 200));
        Assert.Equal(new ScreenRect { Left = 150, Right = 200, Top = 10, Bottom = 110 }, new DockFrame(DockSide.Right, 200).Place(flat, 200));
    }

    [Fact]
    public void At_a_side_it_starts_below_the_top_bar()
    {
        Assert.Equal(Screen with { Right = 2020, Top = -170 }, DockFrame.Strip(DockSide.Left, Screen, 100, 30));
        Assert.Equal(Screen with { Left = 3740, Top = -170 }, DockFrame.Strip(DockSide.Right, Screen, 100, 30));
        Assert.Equal(Screen with { Top = 780 }, DockFrame.Strip(DockSide.Bottom, Screen, 100, 30));
    }

    [Fact]
    public void Icons_shrink_only_when_they_do_not_fit()
    {
        Assert.Equal(48, DockFrame.Fit(48, 1900, 12, 0.19, 1.65));
        var small = DockFrame.Fit(48, 700, 20, 0.19, 1.65);
        Assert.InRange(small, DockSettings.SmallestIcon, 40);
        Assert.True(small * (20 * 1.19 + 0.6 + 0.65 * 1.6) <= 700.01);
        Assert.Equal(DockSettings.SmallestIcon, DockFrame.Fit(48, 100, 60, 0.19, 1.65)); // más pequeños no se verían
        Assert.Equal(48, DockFrame.Fit(48, 0, 0, 0.19, 1.65));
    }

    [Fact]
    public void Old_settings_keep_the_dock_as_it_was()
    {
        var old = JsonSerializer.Deserialize<DockSettings>("""{ "Enabled": true, "Style": "mac", "IconSize": 60 }""")!;
        Assert.Equal((DockSide.Bottom, GlassKind.Frosted, 1.0, true), (old.Side, old.DockKind, old.SpeedScale, old.HasGenie));
        Assert.Equal(DockSide.Left, new DockSettings { DockPlace = DockSettings.AtLeft }.Side);
        Assert.Equal(DockSide.Bottom, new DockSettings { DockPlace = "otra cosa" }.Side);
        // La barra de cristal va siempre abajo, y sus ventanas entran en el icono de su programa.
        var bar = new DockSettings { Enabled = true, Style = DockSettings.GlassBar, DockPlace = DockSettings.AtLeft };
        Assert.Equal((DockSide.Bottom, true, false), (bar.Side, bar.HasGenie, bar.KeepsMinimized));
        Assert.False(new DockSettings { Enabled = true, Genie = false }.HasGenie);
        // Cada estilo tiene su interruptor; el que ya estaba apagado sigue apagado en los dos.
        Assert.False(new DockSettings { Enabled = true, Style = "barra", Genie = false }.HasGenie);
        var both = new DockSettings { Enabled = true, Style = "barra", StyleGenie = false };
        Assert.False(both.HasGenie);
        both.Style = "mac";
        Assert.True(both.HasGenie);
        both.StyleGenie = false;
        both.Style = "barra";
        both.StyleGenie = true;
        Assert.True(both.HasGenie);
        both.TakeGenie(); // la nueva se enciende una vez en los dos estilos
        Assert.True(both.HasGenie && both.HasSeenGenie);
        both.StyleGenie = false;
        both.Style = "mac";
        both.StyleGenie = false;
        Assert.False(both.HasGenie || both.HasDots != both.ShowsDots);
        Assert.True(new DockSettings { DockBlur = 90 }.DockKind.Blur > new DockSettings { DockBlur = 10 }.DockKind.Blur);
        Assert.Equal(2, new DockSettings { DockSpeed = 9000 }.SpeedScale);
    }

    private static RecentApp App(string name) => new(name, name, $@"C:\{name}.exe", null);
    private static HashSet<string> Set(params string[] keys) => new(keys, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Recent_apps_go_first_and_leave_when_pinned()
    {
        IReadOnlyList<RecentApp> list = [];
        list = RecentApps.Note(list, [App("a")], Set());
        list = RecentApps.Note(list, [App("b"), App("a")], Set());
        Assert.Equal(["b", "a"], list.Select(a => a.Key));
        Assert.Same(list, RecentApps.Note(list, [App("a")], Set())); // sin cambios no se guarda nada
        Assert.Equal(["a"], RecentApps.Note(list, [], Set("B")).Select(a => a.Key));
    }

    [Fact]
    public void Only_a_few_recent_apps_are_kept_and_shown()
    {
        IReadOnlyList<RecentApp> list = [];
        foreach (var name in "abcdefgh") list = RecentApps.Note(list, [App($"{name}")], Set());
        Assert.Equal(["h", "g", "f", "e"], list.Select(a => a.Key));
        Assert.Equal(["g", "f", "e"], RecentApps.Shown(list, Set("h")).Select(a => a.Key));
    }

    private static readonly ScreenRect Window = new() { Left = 400, Top = 100, Right = 1200, Bottom = 700 };

    [Theory]
    [InlineData(DockSide.Bottom, 900, 1020)]
    [InlineData(DockSide.Left, 10, 500)]
    [InlineData(DockSide.Right, 1860, 500)]
    public void The_genie_starts_as_the_window_and_ends_in_the_icon(DockSide side, int x, int y)
    {
        var icon = new ScreenRect { Left = x, Top = y, Right = x + 48, Bottom = y + 32 };
        var start = GenieShape.At(Window, icon, side, 0, 60);
        Assert.All(start, s => Assert.True(s.IsSeen));
        Assert.Equal(Window, new ScreenRect { Left = start.Min(s => s.Place.Left), Top = start.Min(s => s.Place.Top), Right = start.Max(s => s.Place.Right), Bottom = start.Max(s => s.Place.Bottom) });
        Assert.All(GenieShape.At(Window, icon, side, 1, 60), s => Assert.False(s.IsSeen));
        for (var progress = 0.0; progress <= 1; progress += 0.05)
        {
            var slices = GenieShape.At(Window, icon, side, progress, 60);
            // Una tira empieza donde acaba la anterior: sin huecos ni saltos.
            for (var i = 1; i < slices.Length; i++) if (slices[i - 1].IsSeen && slices[i].IsSeen) Assert.Equal(side == DockSide.Bottom ? slices[i - 1].Place.Bottom : slices[i - 1].Place.Right, side == DockSide.Bottom ? slices[i].Place.Top : slices[i].Place.Left);
            Assert.All(slices.Where(s => s.IsSeen), s => Assert.True(s.Place.Left >= Math.Min(Window.Left, icon.Left) && s.Place.Right <= Math.Max(Window.Right, icon.Right) && s.Place.Top >= Math.Min(Window.Top, icon.Top) && s.Place.Bottom <= Math.Max(Window.Bottom, icon.Bottom)));
        }
    }

    [Fact]
    public void The_genie_narrows_near_the_icon_first()
    {
        var icon = new ScreenRect { Left = 900, Top = 1020, Right = 948, Bottom = 1052 };
        var slices = GenieShape.At(Window, icon, DockSide.Bottom, 0.25, 60);
        Assert.True(slices[^1].Place.Width < slices[0].Place.Width * 0.9);
        Assert.Equal(Window.Width, slices[0].Place.Width, 12.0);
    }

    [Theory]
    [InlineData(DockSide.Bottom)]
    [InlineData(DockSide.Left)]
    [InlineData(DockSide.Right)]
    public void The_genie_can_leave_before_knowing_the_exact_place(DockSide side)
    {
        var screen = new ScreenRect { Left = -1920, Top = 100, Right = 0, Bottom = 1180 };
        var guess = GenieShape.Guess(screen, side, 48);
        Assert.True(guess.Left >= screen.Left && guess.Right <= screen.Right && guess.Top >= screen.Top && guess.Bottom <= screen.Bottom);
        var goal = new ScreenRect { Left = -700, Top = 1100, Right = -652, Bottom = 1148 };
        Assert.Equal((guess, goal, goal), (GenieShape.Between(guess, goal, 0), GenieShape.Between(guess, goal, 1), GenieShape.Between(guess, goal, 5)));
    }

    [Fact]
    public void The_invisible_border_is_left_out()
    {
        Assert.Equal(new ScreenRect { Left = 407, Top = 100, Right = 1193, Bottom = 693 }, Genie.WithoutBorder(Window, 786, 593));
        Assert.Equal(Window, Genie.WithoutBorder(Window, 800, 600));
        Assert.Equal(Window, Genie.WithoutBorder(Window, 160, 120)); // una imagen reducida no es un borde
    }
}
