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
        Assert.Equal((DockSide.Bottom, GlassKind.Frosted, 1.0), (old.Side, old.DockKind, old.SpeedScale));
        Assert.Equal(DockSide.Left, new DockSettings { DockPlace = DockSettings.AtLeft }.Side);
        Assert.Equal(DockSide.Bottom, new DockSettings { DockPlace = "otra cosa" }.Side);
        // La barra de cristal va siempre abajo, y no lleva ni fotos de ventanas ni puntos.
        var bar = new DockSettings { Enabled = true, Style = DockSettings.GlassBar, DockPlace = DockSettings.AtLeft };
        Assert.Equal((DockSide.Bottom, false, false), (bar.Side, bar.KeepsMinimized, bar.HasDots));
        // Lo que guardaron las versiones con animación propia al minimizar ya no cuenta, pero no estorba.
        Assert.Equal(60, JsonSerializer.Deserialize<DockSettings>("""{ "Enabled": true, "Genie": false, "BarGenie": true, "IconSize": 60 }""")!.IconSize);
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

    [Fact]
    public void The_invisible_border_is_left_out()
    {
        Assert.Equal(new ScreenRect { Left = 407, Top = 100, Right = 1193, Bottom = 693 }, LiveWindows.WithoutBorder(Window, 786, 593));
        Assert.Equal(Window, LiveWindows.WithoutBorder(Window, 800, 600));
        Assert.Equal(Window, LiveWindows.WithoutBorder(Window, 160, 120)); // una imagen reducida no es un borde
    }
}
