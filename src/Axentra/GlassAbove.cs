using Avalonia;
using Avalonia.Threading;
using Axentra.Core;
using SkiaSharp;

namespace Axentra;

/// <summary>
/// Lo que refleja la barra de cristal cuando una ventana llega hasta ella: la franja que se ve justo encima, del revés, como en un vidrio apoyado en la ventana.
/// Sin ninguna ventana, la barra enseña el fondo del escritorio.
/// </summary>
public static class GlassAbove
{
    private const int Smaller = 4;
    private const float Blur = 5f;
    private const int Steps = 5, StepTime = 33;

    private sealed record Seen(byte[] Pixels, SKImageInfo Size, Backdrop Picture, bool IsDark);
    private static readonly Dictionary<PixelRect, Seen> _seen = [];
    private static readonly HashSet<PixelRect> _busy = [];

    /// <summary>Ha cambiado lo que refleja alguna barra. Llega en el hilo de la interfaz.</summary>
    public static event Action? Changed;

    public static Backdrop? On(PixelRect screen) => _seen.GetValueOrDefault(screen)?.Picture;
    /// <summary>Si pide letras claras; null si no refleja ninguna ventana.</summary>
    public static bool? IsDarkOn(PixelRect screen) => _seen.GetValueOrDefault(screen)?.IsDark;

    /// <summary>Vuelve a mirar encima de la barra. Se llama en el hilo de la interfaz; lee la pantalla en otro.</summary>
    /// <param name="tall">Alto de la barra, en píxeles.</param>
    public static async void Look(PixelRect screen, int tall)
    {
        if (!Glass.IsLiquid) { Forget(screen); return; }
        if (!_busy.Add(screen)) return;
        try
        {
            var (isClear, now) = await Task.Run(() => Read(screen, tall));
            if (isClear) { Forget(screen); return; }
            if (now is not { } fresh) return;
            var before = _seen.GetValueOrDefault(screen);
            if (before is null || before.Size != fresh.Size || !Motion.IsEnabled) { Show(screen, tall, fresh.Pixels, fresh.Size); return; }
            if (!Reflection.Differs(before.Pixels, fresh.Pixels)) return;
            // Cambia poco a poco: de golpe parpadearía al mover una página.
            for (var step = 1; step <= Steps; step++)
            {
                Show(screen, tall, step == Steps ? fresh.Pixels : Reflection.Mix(before.Pixels, fresh.Pixels, step / (double)Steps), fresh.Size);
                if (step < Steps) await Task.Delay(StepTime);
                if (!_seen.ContainsKey(screen)) return;
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Services.Log.Write($"Error al leer lo que hay encima de la barra: {e.Message}"); }
        finally { _busy.Remove(screen); }
    }

    public static void Forget(PixelRect screen)
    {
        if (_seen.Remove(screen)) Changed?.Invoke();
    }

    private static void Show(PixelRect screen, int tall, byte[] pixels, SKImageInfo size)
    {
        using var sharp = SKImage.FromPixelCopy(size, pixels);
        var picture = new Backdrop(Backdrop.Soften(sharp, Blur), new(screen.X, screen.Bottom - tall, screen.Width, tall));
        _seen[screen] = new(pixels, size, picture, Reflection.IsDark(picture.Light, _seen.GetValueOrDefault(screen)?.IsDark));
        Changed?.Invoke();
    }

    private static (bool IsClear, (byte[] Pixels, SKImageInfo Size)? Seen) Read(PixelRect screen, int tall)
    {
        const int near = 4;
        var bottom = screen.Bottom - tall;
        var (windows, own) = LiveWallpaper.Over(new() { Left = screen.X, Top = bottom - 2 * near, Right = screen.Right, Bottom = bottom });
        if (own > 0) return (false, null); // un panel de Axentra tapa la franja: se queda como estaba
        if (windows == 0) return (true, null);
        var size = new SKImageInfo(Math.Max(1, screen.Width / Smaller), Math.Max(1, tall / Smaller), SKColorType.Bgra8888, SKAlphaType.Opaque);
        if (ScreenPicture.Read(new() { Left = screen.X, Top = bottom - tall, Right = screen.Right, Bottom = bottom }, size.Width, size.Height) is not { } pixels) return (false, null);
        return (false, (Reflection.Flip(pixels, size.Width * 4), size));
    }
}
