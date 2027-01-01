using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra;

/// <summary>Mide a cuántas imágenes por segundo se mueve lo de Axentra en cada pantalla y a cuántas va ella.</summary>
public static class FrameRate
{
    private static readonly TimeSpan Time = TimeSpan.FromSeconds(1), Start = TimeSpan.FromMilliseconds(250);

    private sealed record Rate(int? Screen, int Windows, int Own, int Longest);

    public static async Task<string> MeasureAsync()
    {
        var screens = Core.Monitor.All().OrderByDescending(m => m.IsPrimary).ToList();
        List<string> parts = [];
        for (var i = 0; i < screens.Count; i++)
        {
            var rate = await MeasureAsync(screens[i].Area);
            var name = screens.Count == 1 ? "Tu pantalla" : i == 0 ? "La principal" : screens.Count == 2 ? "La otra" : $"La {i + 1}";
            parts.Add($"{name} va a {(rate.Screen is { } known ? $"{known}" : "no se sabe cuánto")}, Windows la junta a {rate.Windows} y los iconos, menús y paneles se mueven a {rate.Own}; el paso más largo, {rate.Longest} ms.");
        }
        var text = string.Join(" ", parts);
        Services.Log.Write($"Velocidad de las animaciones. {text}");
        return text;
    }

    private static async Task<Rate> MeasureAsync(ScreenRect area)
    {
        // Tiene que moverse algo de verdad: si no hay nada que pintar, Avalonia descansa 16 ms entre un paso y otro.
        var mark = new Border { Width = 4, Height = 4, Background = new SolidColorBrush(Colors.Gray, 0.04), RenderTransform = new TranslateTransform() };
        var sheet = new Window
        {
            Title = "Medida de Axentra", Width = 60, Height = 8, CanResize = false, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false, IsHitTestVisible = false,
            WindowDecorations = WindowDecorations.None, Background = null, TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(area.Left + area.Width / 2, area.Top + area.Height / 2),
            Content = new Canvas { Children = { mark } },
        };
        sheet.Show();
        try
        {
            var moving = CountAsync(sheet, (TranslateTransform)mark.RenderTransform);
            await Task.Delay(Start);
            var screen = Count(() => new ScreenBeat(area), beat => beat.IsOwn, beat => beat.Wait());
            var windows = Count(() => null, _ => true, _ => ScreenBeat.WaitWindows());
            var (own, longest) = await moving;
            return new(await screen, await windows ?? 0, own, longest);
        }
        finally { sheet.Close(); }
    }

    private static Task<int?> Count(Func<ScreenBeat?> open, Func<ScreenBeat, bool> isGood, Action<ScreenBeat> wait) => Task.Factory.StartNew(() =>
    {
        using var beat = open();
        wait(beat!);
        var (clock, count) = (Stopwatch.StartNew(), 0);
        for (; clock.Elapsed < Time && isGood(beat!); count++) wait(beat!);
        return isGood(beat!) ? (int?)Math.Round(count / clock.Elapsed.TotalSeconds) : null;
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static Task<(int Rate, int Longest)> CountAsync(Window window, TranslateTransform place)
    {
        var done = new TaskCompletionSource<(int, int)>();
        var (clock, count, last, longest, steps) = (Stopwatch.StartNew(), 0, TimeSpan.Zero, TimeSpan.Zero, 0);
        TimeSpan first = default;
        void Step(TimeSpan _)
        {
            place.X = ++steps % 50;
            var now = clock.Elapsed;
            if (now >= Start) // los primeros, mientras se abre, no cuentan
            {
                if (last > TimeSpan.Zero) { count++; if (now - last > longest) longest = now - last; }
                else first = now;
                last = now;
            }
            if (now < Start + Time) window.RequestAnimationFrame(Step);
            else done.TrySetResult(((int)Math.Round(count / (now - first).TotalSeconds), (int)Math.Round(longest.TotalMilliseconds)));
        }
        window.RequestAnimationFrame(Step);
        return done.Task;
    }
}
