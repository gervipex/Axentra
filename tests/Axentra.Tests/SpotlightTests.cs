using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

/// <summary>Spotlight y los atajos.</summary>
public sealed class SpotlightTests
{
    [Fact]
    public void Shortcuts_come_ready_and_only_the_useful_ones_are_on()
    {
        var settings = new ShortcutSettings();
        Assert.Equal(ShortcutSettings.Spotlight, settings.Find(new(0x20, Alt: true)));
        Assert.Null(settings.Find(new(0x20)));
        Assert.Null(settings.Find(new(0x20, Alt: true, Shift: true)));
        Assert.Null(settings.Find(new(0x73))); // F4 sigue siendo de los programas
        Assert.Equal("Alt + Espacio", new Chord(0x20, Alt: true).Name);
        Assert.Equal("Ctrl + Mayús + K", new Chord('K', Ctrl: true, Shift: true).Name);
        Assert.All(ShortcutSettings.All, i => Assert.Null(i.Keys.Problem));
    }

    [Fact]
    public void A_shortcut_changes_unless_it_belongs_to_something_else()
    {
        var settings = new ShortcutSettings();
        var (spotlight, launchpad) = (ShortcutSettings.All.First(i => i.Id == ShortcutSettings.Spotlight), ShortcutSettings.All.First(i => i.Id == ShortcutSettings.Launchpad));
        Assert.Null(settings.Set(spotlight, new('J', Ctrl: true), true));
        Assert.Equal(ShortcutSettings.Spotlight, settings.Find(new('J', Ctrl: true)));
        Assert.Null(settings.Find(new(0x20, Alt: true)));
        Assert.Contains("Spotlight", settings.Set(launchpad, new('J', Ctrl: true), true));
        Assert.Null(settings.Set(spotlight, new('J', Ctrl: true), false));
        Assert.Null(settings.Find(new('J', Ctrl: true)));
        Assert.Null(settings.Set(launchpad, new('J', Ctrl: true), true)); // ya está libre
    }

    [Theory]
    [InlineData('C', true, false, false)] [InlineData(0x73, false, true, false)] [InlineData(0x09, false, true, false)] [InlineData('L', false, false, true)] [InlineData('K', false, false, false)] [InlineData(0, true, false, false)]
    public void Keys_that_everybody_uses_are_refused(int key, bool ctrl, bool alt, bool win) => Assert.NotNull(new Chord(key, ctrl, alt, false, win).Problem);

    [Theory]
    [InlineData("hoy", "Martes 29 de diciembre de 2026, 2:05 p. m.")] [InlineData("¿Qué hora es?", "2:05 p. m.")] [InlineData("mañana", "Miércoles 30 de diciembre de 2026")] [InlineData("ayer", "Lunes 28 de diciembre de 2026")]
    [InlineData("en 10 días", "Viernes 8 de enero de 2027")] [InlineData("hace 2 semanas", "Martes 15 de diciembre de 2026")] [InlineData("en 1 mes", "Viernes 29 de enero de 2027")] [InlineData("hoyo", null)] [InlineData("en 99999 días", null)]
    public void Dates_are_answered(string asked, string? said) => Assert.Equal(said, DateAnswers.Solve(asked, new(2026, 12, 29, 14, 5, 0)));

    [Theory]
    [InlineData("250 * 35", "8.750")] [InlineData("1500 / 12", "125")] [InlineData("25 + 35", "60")] [InlineData("15% de 250000", "37.500")] [InlineData("2^10", "1.024")]
    public void The_sums_of_the_request_work(string sum, string shown) => Assert.Equal(shown, Calculator.Solve(sum)?.Shown);

    [Fact]
    public void What_is_written_never_becomes_part_of_the_query()
    {
        var query = WindowsIndex.QueryFor("50%_a' OR 1=1", [@"C:\Users\O'Brien\Documents", @"D:\Fotos"], 7);
        Assert.StartsWith("SELECT TOP 7 ", query);
        Assert.Contains("LIKE '%50[%][_]a''%'", query);
        Assert.Contains("(SCOPE='file:C:/Users/O''Brien/Documents' OR SCOPE='file:D:/Fotos')", query);
        Assert.Equal(@"C:\Users\a b\x.txt", WindowsIndex.PathOf("file:C:/Users/a b/x.txt"));
        Assert.Null(WindowsIndex.PathOf("outlookexpress://x"));
    }

    [Fact]
    public void History_keeps_the_last_ones_and_can_be_off()
    {
        var settings = new SpotlightSettings();
        for (var i = 0; i < 20; i++) settings.Note($"n{i}", $"p{i}");
        settings.Note("n15", "P15");
        Assert.Equal(SpotlightSettings.Most, settings.History.Count);
        Assert.Equal(["P15", "p19", "p18"], settings.History.Take(3).Select(h => h.Path));
        settings.KeepsHistory = false;
        settings.Note("otro", "otro");
        Assert.Equal("P15", settings.History[0].Path);
        Assert.Equal("https://www.google.com/search?q=a%26b%20c", settings.WebFor("a&b c"));
    }

    [Fact]
    public void Files_say_what_they_are_and_when_they_changed()
    {
        var now = new DateTime(2026, 12, 29, 1, 0, 0);
        Assert.Equal(("PDF", "Hoja de cálculo", "Archivo ABC", "Archivo"), (FileKinds.NameOf("a.PDF"), FileKinds.NameOf("b.xlsx"), FileKinds.NameOf("c.abc"), FileKinds.NameOf("sin")));
        Assert.Equal(("hoy", "ayer", "12 dic", "3 mar 2024"), (FileKinds.When(now, now), FileKinds.When(now.AddHours(-3), now), FileKinds.When(new(2026, 12, 12), now), FileKinds.When(new(2024, 3, 3), now)));
    }
}
