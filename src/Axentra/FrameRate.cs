using System.Diagnostics;
using Avalonia.Controls;
using Axentra.Core;

namespace Axentra;

/// <summary>Mide a cuántas imágenes por segundo se mueve lo de Axentra y a cuántas va cada pantalla.</summary>
public static class FrameRate
{
    private static readonly TimeSpan Time = TimeSpan.FromSeconds(1);

    public static async Task<string> MeasureAsync(TopLevel window)
    {
        var screens = Core.Monitor.All().OrderByDescending(m => m.IsPrimary).ToList();
        var beats = await Task.WhenAll(screens.Select(s => Task.Factory.StartNew(() => Beat(s.Area), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        var own = await CountAsync(window);
        var each = beats.Select((rate, i) => $"{(beats.Length == 1 ? "Tu pantalla" : i == 0 ? "La principal" : beats.Length == 2 ? "La otra" : $"La {i + 1}")}: {(rate is { } known ? $"{known}" : "no se sabe")}");
        var text = $"{string.Join(". ", each)}. Los iconos, menús y paneles: {own}. Son imágenes por segundo.";
        Services.Log.Write($"Velocidad de las animaciones. {text}");
        return text;
    }

    private static int? Beat(ScreenRect area)
    {
        using var beat = new ScreenBeat(area);
        beat.Wait();
        var (clock, count) = (Stopwatch.StartNew(), 0);
        for (; clock.Elapsed < Time && beat.IsOwn; count++) beat.Wait();
        return beat.IsOwn ? (int)Math.Round(count / clock.Elapsed.TotalSeconds) : null;
    }

    private static Task<int> CountAsync(TopLevel window)
    {
        var done = new TaskCompletionSource<int>();
        var (clock, count) = (new Stopwatch(), 0);
        void Step(TimeSpan _)
        {
            if (!clock.IsRunning) clock.Start(); else count++;
            if (clock.Elapsed < Time) window.RequestAnimationFrame(Step);
            else done.TrySetResult((int)Math.Round(count / clock.Elapsed.TotalSeconds));
        }
        window.RequestAnimationFrame(Step);
        return done.Task;
    }
}
