using Axentra.Core;
using SkiaSharp;

namespace Axentra;

/// <summary>El color de Axentra sacado del fondo de la pantalla principal. Lo decide la parte en segundo plano, o la ventana si no está; el otro solo lo lee.</summary>
public static class WallpaperAccent
{
    public const string Id = "fondo";
    private static readonly TimeSpan Again = TimeSpan.FromMinutes(10), Settled = TimeSpan.FromMinutes(1);

    private static DateTime _written, _looked, _stillSince;
    private static bool _busy;

    public static bool IsOn => Services.Settings.Accent == Id;
    /// <summary>Hace falta mirar el fondo: por el color de Axentra o por el borde de la barra.</summary>
    public static bool IsNeeded => IsOn || Backdrop.Kind.Look == GlassLook.Aurora;

    public static AccentColor Color { get; private set; } = Make(new());

    private static AccentColor Make(WallpaperColor color)
    {
        static Avalonia.Media.Color Of((byte R, byte G, byte B) c) => new(255, c.R, c.G, c.B);
        return new(Id, "Según el fondo", Of(color.ForLight()), Of(color.ForDark()));
    }

    /// <summary>Lee el que haya guardado. Devuelve true si es otro.</summary>
    public static bool Load()
    {
        var written = File.GetLastWriteTimeUtc(Services.ColorFile);
        if (written == _written) return false;
        _written = written;
        var saved = SharedFile.Load<WallpaperColor>(Services.ColorFile);
        var (color, hasEdge) = (Make(saved), Dock.Aurora.Set(saved));
        if (color == Color) return hasEdge;
        Color = color;
        return true;
    }

    /// <summary>Mira si ha cambiado el fondo y guarda su color. Barato mientras sea el mismo; un fondo animado se mira cada diez minutos.</summary>
    /// <param name="isFresh">Empezar de cero, sin tener en cuenta el color de antes.</param>
    public static async Task CheckAsync(bool isFresh = false)
    {
        if (_busy && !isFresh) return;
        _busy = true;
        try { await Task.Run(() => Look(isFresh)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Services.Log.Write($"Error al leer el color del fondo: {e.Message}"); }
        finally { _busy = false; }
    }

    private static void Look(bool isFresh)
    {
        var (width, height) = Desktop.ScreenSize;
        var screen = new Avalonia.PixelRect(0, 0, width, height);
        var live = LiveWallpaper.On(new() { Right = width, Bottom = height });
        var saved = SharedFile.Load<WallpaperColor>(Services.ColorFile);
        var now = DateTime.UtcNow;
        isFresh |= saved.Hues is null && saved.Source.Length > 0; // de antes de que hubiera Aurora
        if (live != 0)
        {
            _stillSince = default;
            if (!isFresh && saved.Source == WallpaperColor.Live && now - _looked < Again) return;
            _looked = now;
            using var shot = Backdrop.Photograph(live, screen);
            if (shot is not null) { Save(saved, isFresh ? WallpaperColor.Of(Small(shot), WallpaperColor.Live) : saved.After(Small(shot))); return; }
            // No se deja leer: sirve la imagen de Windows, y no se vuelve a intentar hasta otro rato.
            if (!isFresh && saved.Source == WallpaperColor.Live) return;
        }
        var path = Desktop.Wallpaper;
        var source = File.Exists(path) ? $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}" : $"liso|{ScreenPicture.DesktopColor:X6}";
        if (!isFresh && source == saved.Source) return;
        if (live == 0 && !isFresh && saved.Source == WallpaperColor.Live)
        {
            // Al encender el PC el programa del fondo animado tarda en llegar: el color no va y vuelve.
            if (_stillSince == default) _stillSince = now;
            if (now - _stillSince < Settled) return;
        }
        using var picture = File.Exists(path) ? SKImage.FromEncodedData(path) : null;
        var plain = ScreenPicture.DesktopColor;
        Save(saved, WallpaperColor.Of(picture is not null ? Small(picture) : [(byte)plain, (byte)(plain >> 8), (byte)(plain >> 16), 255], source));
    }

    private static void Save(WallpaperColor before, WallpaperColor after)
    {
        if (ReferenceEquals(before, after)) return;
        SharedFile.Change<WallpaperColor>(Services.ColorFile, c => (c.Source, c.Hue, c.Chroma, c.Hues, c.Missing) = (after.Source, after.Hue, after.Chroma, after.Hues, after.Missing));
    }

    private static byte[] Small(SKImage image)
    {
        var info = new SKImageInfo(96, 54, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var surface = SKSurface.Create(info);
        surface.Canvas.DrawImage(image, SKRect.Create(info.Width, info.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var pixels = SKBitmap.FromImage(surface.Snapshot());
        return pixels.Bytes;
    }
}
