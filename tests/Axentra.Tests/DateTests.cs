using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class DateTests
{
    private static readonly DateTime Saturday = new(2026, 12, 26, 15, 7, 0);

    [Fact]
    public void It_reads_like_the_picture()
    {
        var settings = new WidgetSettings();
        Assert.Equal(["SABADO", "26  DICIEMBRE,  2026.", "3:07 PM"], [settings.DayText(Saturday), WidgetSettings.DateText(Saturday), settings.TimeText(Saturday)]);
        (settings.Letters, settings.Hours24) = (WidgetSettings.Round, true);
        Assert.Equal(["SÁBADO", "15:07"], [settings.DayText(Saturday), settings.TimeText(Saturday)]);
    }

    [Fact]
    public void It_stays_where_it_was_left_unless_that_screen_is_gone()
    {
        ScreenRect below = new() { Right = 1920, Bottom = 1080 }, above = new() { Top = -1080, Right = 1920 };
        var settings = new WidgetSettings();
        Assert.Equal((960, 180), settings.Place([below, above], below));
        (settings.X, settings.Y) = (500, -700);
        Assert.Equal((500, -700), settings.Place([below, above], below));
        Assert.Equal((960, 180), settings.Place([below], below));
    }

    [Fact]
    public void The_letters_of_the_pc_are_found_and_kept()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var deep = Directory.CreateDirectory(Path.Combine(folder, "Fecha", "@Resources", "Fonts")).FullName;
            File.WriteAllText(Path.Combine(deep, "Anurati-Regular.otf"), "letra");
            File.WriteAllText(Path.Combine(deep, "anurati.txt"), "no");
            var own = Path.Combine(folder, "letras", "anurati.otf");
            CutLetters.Keep(Assert.Single(CutLetters.Files(folder)), own);
            Assert.Equal("letra", File.ReadAllText(own));
        }
        finally { Directory.Delete(folder, true); }
    }
}
