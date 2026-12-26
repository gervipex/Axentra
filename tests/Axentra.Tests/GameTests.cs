using System.Diagnostics;
using System.Globalization;
using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class GameTests : TempFolder
{
    [Fact]
    public void Web_pages_and_folders_are_extras_but_games_are_not()
    {
        LaunchItem Url(string name, string address) { var path = Path.Combine(Root, name + ".url"); File.WriteAllText(path, $"[InternetShortcut]\r\nURL={address}\r\n"); return new(name, path); }
        var (page, game) = (Url("Marca en internet", "https://example.com"), Url("Carreras", "steam://rungameid/1"));
        Assert.Equal((true, false, false, true), (Apps.IsExtra(page), Apps.IsGame(page), Apps.IsExtra(game), Apps.IsGame(game)));
    }

    [Fact]
    public void Frames_per_second_come_from_the_last_second()
    {
        var meter = new FrameMeter();
        Assert.Null(meter.Read());
        for (var i = 0; i < 40; i++) meter.Add(i * 100); // 10 FPS mientras cargaba
        for (var i = 1; i <= 288; i++) meter.Add(3900 + i * 1000 / 144.0);
        var reading = meter.Read()!;
        Assert.Equal(144, reading.Fps);
        Assert.Equal(6.94, reading.Milliseconds, 2);
        Assert.Equal(90, reading.History.Count);
        meter.Clear();
        Assert.Null(meter.Read());
    }

    [Fact]
    public void Numbers_go_where_they_are_asked()
    {
        Assert.Equal((10, 10), GameSettings.Corner(0, 1920, 1080, 200, 100, 10));
        Assert.Equal((860, 490), GameSettings.Corner(4, 1920, 1080, 200, 100, 10));
        Assert.Equal((1710, 970), GameSettings.Corner(8, 1920, 1080, 200, 100, 10));
        Assert.Equal((1710, 970), GameSettings.Corner(99, 1920, 1080, 200, 100, 10));
    }

    [Fact]
    public void Browsers_are_not_games()
    {
        Assert.False(GameSettings.IsGame(@"C:\Program Files\Google\Chrome\Application\chrome.exe"));
        Assert.False(GameSettings.IsGame(null));
        Assert.True(GameSettings.IsGame(@"D:\Juegos\Partida.exe"));
    }

    [Fact]
    public void The_busiest_part_of_the_card_counts()
    {
        Assert.Equal(0, GraphicsMeter.Busiest([]));
        Assert.Equal(70, GraphicsMeter.Busiest([("pid_1_luid_0x0_phys_0_eng_0_engtype_3D", 50), ("pid_2_luid_0x0_phys_0_eng_0_engtype_3D", 20), ("pid_1_luid_0x0_phys_0_eng_1_engtype_Copy", 40)]));
    }

    [Fact]
    public async Task Permission_can_be_given_twice()
    {
        // Cambia un grupo de Windows: solo en el PC de pruebas de GitHub.
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("JUEGO") is not { Length: > 0 }) { Assert.Skip("Solo en GitHub"); return; }
        Assert.True(await FramePermission.SetAsync(true));
        Assert.True(await FramePermission.SetAsync(true));
        Assert.True(await FramePermission.SetAsync(false));
    }

    [Fact]
    public async Task Reads_the_same_frames_the_game_draws()
    {
        // El juego de prueba (tests/juego.cpp) solo se compila en GitHub.
        if (Environment.GetEnvironmentVariable("JUEGO") is not { Length: > 0 } game) { Assert.Skip("Sin juego de prueba"); return; }
        foreach (var wanted in new[] { 30, 60, 120 })
        {
            var result = Path.Combine(Root, $"{wanted}.txt");
            using var running = Process.Start(game, [$"{wanted}", "7", result]);
            using var trace = new FrameTrace { Process = running.Id };
            // Si el PC se atasca un momento, el juego recupera de golpe los fotogramas perdidos: unas lecturas salen altas y otras bajas, y vale la media.
            var readings = new List<int>();
            await Task.Delay(2500, TestContext.Current.CancellationToken);
            for (var i = 0; i < 7; i++)
            {
                await Task.Delay(500, TestContext.Current.CancellationToken);
                if (trace.Read() is { } reading) readings.Add(reading.Fps);
            }
            await running.WaitForExitAsync(TestContext.Current.CancellationToken);
            var real = double.Parse(File.ReadAllText(result), CultureInfo.InvariantCulture);
            TestContext.Current.SendDiagnosticMessage($"Pedidos {wanted}, dibujados {real}, leídos {string.Join(", ", readings)}");
            Assert.True(readings.Count >= 5);
            Assert.InRange(readings.Average(), real * 0.88 - 1, real * 1.12 + 1);
        }
    }
}
