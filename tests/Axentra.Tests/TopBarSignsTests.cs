using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class TopBarSignsTests
{
    [Fact]
    public void New_signs_enter_after_their_usual_neighbour()
    {
        Assert.Equal(DockSettings.Indicators, DockSettings.Ordered(null));
        var order = DockSettings.Ordered(["Notificaciones", "Volumen", "Red", "no existe", "Red"]);
        Assert.Equal(DockSettings.Indicators.Length, order.Count);
        Assert.Equal(order.Count, order.Distinct().Count());
        Assert.True(order.ToList().IndexOf("Notificaciones") < order.ToList().IndexOf("Volumen"));
        Assert.Equal(order.ToList().IndexOf("Volumen") + 1, order.ToList().IndexOf("Brillo"));
    }

    [Theory]
    [InlineData("corta", "Mar 29 Dic")]
    [InlineData("larga", "Martes, 29 de diciembre")]
    [InlineData("numeros", "29/12/2026")]
    public void The_date_follows_the_chosen_style(string style, string expected)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
        try { Assert.Equal($"{expected}   13:05", Format.BarTime(new(2026, 12, 29, 13, 5, 0), style, true)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
        Assert.Equal("13:05", Format.BarTime(new(2026, 12, 29, 13, 5, 0), "sin", true));
    }

    [Fact]
    public void Only_programs_without_an_end_time_that_are_still_open_use_the_microphone()
    {
        var registry = new FakeRegistry();
        var start = new DateTime(2026, 12, 29, 13, 0, 0, DateTimeKind.Utc);
        void Add(string place, long stop)
        {
            registry.Values[(Hive.User, $@"{InUse.Place}\{place}", "LastUsedTimeStart")] = start.ToFileTimeUtc();
            registry.Values[(Hive.User, $@"{InUse.Place}\{place}", "LastUsedTimeStop")] = stop;
        }
        Add(@"microphone\NonPackaged\C:#Apps#Voz.exe", 0);
        Add(@"microphone\NonPackaged\C:#Apps#Cerrado.exe", 0);
        Add(@"microphone\NonPackaged\C:#Apps#Antes.exe", 5);
        Add(@"webcam\Microsoft.WindowsCamera_8wekyb3d8bbwe", 0);
        using var uses = new InUse(registry, path => !path.Contains("Cerrado"));
        Assert.Equal([new CaptureUse(@"C:\Apps\Voz.exe", false, start.ToLocalTime()), new CaptureUse("WindowsCamera", true, start.ToLocalTime())], uses.Read());
    }
}
