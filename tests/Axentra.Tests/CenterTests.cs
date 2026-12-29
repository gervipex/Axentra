using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class CenterTests : TempFolder
{
    private static readonly DateTime Now = new(2026, 12, 29, 14, 0, 0);

    [Fact]
    public void A_reminder_tells_once_and_the_next_one_is_known()
    {
        var file = Path.Combine(Root, "recordatorios.json");
        SharedFile.Change<Reminders>(file, r =>
        {
            Assert.False(r.Add("   ", null));
            Assert.True(r.Add(" Llamar al taller ", Now.AddHours(1)));
            Assert.True(r.Add("Pagar el internet", Now.AddMinutes(-5)));
            Assert.True(r.Add("Sin hora", null));
        });
        var read = SharedFile.Load<Reminders>(file);
        Assert.Equal(["Pagar el internet", "Llamar al taller", "Sin hora"], read.Ordered().Select(r => r.Text));
        Assert.Equal(Now.AddMinutes(-5), read.Next);
        Assert.Equal("Pagar el internet", Assert.Single(read.TakeDue(Now)).Text);
        Assert.Empty(read.TakeDue(Now));
        Assert.Equal(Now.AddHours(1), read.Next);
        read.Remove(1);
        Assert.Null(read.Next);
        Assert.Equal(2, read.Items.Count);
    }

    [Fact]
    public void Unknown_and_repeated_widgets_are_left_out()
    {
        Assert.Equal(CenterParts.All, CenterParts.Chosen(null));
        Assert.Empty(CenterParts.Chosen([]));
        Assert.Equal(["Música", "Clima"], CenterParts.Chosen(["Música", "Bolsa", "Clima", "Música"]));
    }

    [Fact]
    public void Widgets_move_one_place_and_never_out_of_the_list()
    {
        Assert.Equal(["b", "a", "c"], CenterParts.Moved(["a", "b", "c"], "a", 1));
        Assert.Equal(["a", "b", "c"], CenterParts.Moved(["a", "b", "c"], "a", -1));
        Assert.Equal(["a", "b", "c"], CenterParts.Moved(["a", "b", "c"], "c", 1));
    }

    [Fact]
    public void Narrow_widgets_share_a_row_and_a_lonely_one_fills_it()
    {
        Assert.Equal([["Calendario"], ["Clima", "Batería"], ["Música"], ["Tu PC", "Reloj mundial"], ["Recordatorios"]], CenterParts.Rows(CenterParts.All));
        Assert.Equal([["Clima"], ["Música"], ["Batería"]], CenterParts.Rows(["Clima", "Música", "Batería"]));
    }

    [Fact]
    public void Other_cities_say_when_it_is_another_day()
    {
        var bogota = new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.FromHours(-5));
        Assert.Equal((new DateTime(2026, 12, 30, 2, 0, 0), 1), WorldClocks.At("Europe/Madrid", bogota));
        Assert.Equal((new DateTime(2026, 12, 30, 10, 0, 0), 1), WorldClocks.At("Asia/Tokyo", bogota));
        Assert.Null(WorldClocks.At("Luna/Mar", bogota));
        Assert.All(WorldClocks.Cities, c => Assert.NotNull(WorldClocks.At(c.Zone, bogota)));
        Assert.Equal(["Nueva York", "Madrid", "Tokio"], WorldClocks.Chosen(null).Select(c => c.Name));
    }
}

public class MonthsTests
{
    [Fact]
    public void A_month_is_shown_in_whole_weeks()
    {
        var days = Months.Days(new(2026, 12, 29), DayOfWeek.Monday);
        Assert.Equal((35, new DateTime(2026, 11, 30), new DateTime(2027, 1, 3)), (days.Count, days[0], days[^1]));
        Assert.Equal(28, Months.Days(new(2027, 2, 1), DayOfWeek.Monday).Count); // empieza en lunes y cabe justo
        Assert.Equal(42, Months.Days(new(2026, 8, 1), DayOfWeek.Monday).Count);
        Assert.Equal(DayOfWeek.Sunday, Months.Days(new(2026, 12, 1), DayOfWeek.Sunday)[0].DayOfWeek);
    }
}
