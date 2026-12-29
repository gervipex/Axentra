using Avalonia;
using Avalonia.Threading;
using Axentra.Core;
using SkiaSharp;

namespace Axentra;

/// <summary>
/// Lo que refleja el cristal de las barras y del dock cuando una ventana llega hasta ellos: la franja que se ve justo al lado, del revés, como en un vidrio apoyado en la ventana.
/// Sin ninguna ventana enseñan el fondo del escritorio.
/// </summary>
public static class GlassReflection
{
    private const int Steps = 5, StepTime = 33;

    private sealed record Seen(byte[] Pixels, SKImageInfo Size, Backdrop Picture, bool IsDark);
    private static readonly Dictionary<(PixelRect Screen, bool AtTop), Seen> _seen = [];
    private static readonly HashSet<(PixelRect, bool)> _busy = [];

    /// <summary>Ha cambiado lo que refleja algún cristal. Llega en el hilo de la interfaz.</summary>
    public static event Action? Changed;

    /// <param name="atTop">El cristal está arriba de la pantalla; si no, abajo.</param>
    public static Backdrop? On(PixelRect screen, bool atTop) => _seen.GetValueOrDefault((screen, atTop))?.Picture;
    /// <summary>Si pide letras claras; null si no refleja ninguna ventana.</summary>
    public static bool? IsDarkOn(PixelRect screen, bool atTop) => _seen.GetValueOrDefault((screen, atTop))?.IsDark;

    /// <summary>Vuelve a mirar al lado del cristal. Se llama en el hilo de la interfaz; lee la pantalla en otro.</summary>
    /// <param name="tall">Lo que ocupa el cristal desde el borde, en píxeles.</param>
    /// <param name="gap">Lo que sobresale su sombra.</param>
    public static async void Look(PixelRect screen, bool atTop, int tall, int gap = 0)
    {
        var place = (screen, atTop);
        if (!Glass.IsLiquid) { Forget(screen, atTop); return; }
        if (!_busy.Add(place)) return;
        try
        {
            var zone = new PixelRect(screen.X, atTop ? screen.Y : screen.Bottom - tall, screen.Width, tall);
            var kind = Backdrop.Kind;
            var (isClear, now) = await Task.Run(() => Read(zone, atTop, gap, kind.Smaller));
            if (isClear) { Forget(screen, atTop); return; }
            if (now is not { } fresh) return;
            var before = _seen.GetValueOrDefault(place);
            if (before is null || before.Size != fresh.Size || !Motion.IsEnabled) { await Show(fresh.Pixels); return; }
            if (!Reflection.Differs(before.Pixels, fresh.Pixels)) return;
            // Cambia poco a poco: de golpe parpadearía al mover una página.
            for (var step = 1; step <= Steps; step++)
            {
                await Show(step == Steps ? fresh.Pixels : Reflection.Mix(before.Pixels, fresh.Pixels, step / (double)Steps));
                if (step < Steps) await Task.Delay(StepTime);
                if (!_seen.ContainsKey(place)) return;
            }

            async Task Show(byte[] pixels)
            {
                // El desenfoque, fuera del hilo que mueve los iconos.
                var picture = await Task.Run(() =>
                {
                    using var sharp = SKImage.FromPixelCopy(fresh.Size, pixels);
                    return new Backdrop(Backdrop.Soften(sharp, kind.Blur), zone);
                });
                _seen[place] = new(pixels, fresh.Size, picture, Reflection.IsDark(picture.Light, _seen.GetValueOrDefault(place)?.IsDark));
                Changed?.Invoke();
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Services.Log.Write($"Error al leer lo que refleja el cristal: {e.Message}"); }
        finally { _busy.Remove(place); }
    }

    public static void Forget(PixelRect screen, bool atTop)
    {
        if (_seen.Remove((screen, atTop))) Changed?.Invoke();
    }

    private static (bool IsClear, (byte[] Pixels, SKImageInfo Size)? Seen) Read(PixelRect zone, bool atTop, int gap, int smaller)
    {
        const int near = 4;
        // El borde del cristal por el que asoma la ventana, hacia fuera.
        ScreenRect Beside(int from, int to) => new() { Left = zone.X, Right = zone.Right, Top = atTop ? zone.Bottom + from : zone.Y - to, Bottom = atTop ? zone.Bottom + to : zone.Y - from };
        var (windows, own) = LiveWallpaper.Over(Beside(gap, gap + 2 * near));
        if (own > 0) return (false, null); // algo de Axentra tapa la franja: se queda como estaba
        if (windows == 0) return (true, null);
        var size = new SKImageInfo(Math.Max(1, zone.Width / smaller), Math.Max(1, zone.Height / smaller), SKColorType.Bgra8888, SKAlphaType.Opaque);
        if (ScreenPicture.Read(Beside(gap, gap + zone.Height), size.Width, size.Height) is not { } pixels) return (false, null);
        return (false, (Reflection.Flip(pixels, size.Width * 4), size));
    }
}
