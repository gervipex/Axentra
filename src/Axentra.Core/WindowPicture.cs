using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Una foto pequeña de una ventana, aunque la tape otra. Los colores van en orden azul, verde, rojo y opacidad.</summary>
public sealed record WindowPicture(int Width, int Height, byte[] Pixels)
{
    [StructLayout(LayoutKind.Sequential)] private struct Header { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important; }
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint dc, uint how);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in Header header, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, int fromWidth, int fromHeight, uint how);
    [DllImport("gdi32.dll")] private static extern int StretchDIBits(nint dc, int x, int y, int width, int height, int fromX, int fromY, int fromWidth, int fromHeight, nint pixels, nint header, uint usage, uint how);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out ScreenRect value, int size);

    /// <summary>Dónde empiezan los puntos de una imagen copiada, tras su cabecera y sus colores. null si no es de las corrientes o le falta un trozo.</summary>
    public static int? PixelsAt(int header, int width, int height, int bits, int compression, int colors, long size)
    {
        const int plain = 0, masks = 3, old = 40, few = 8, longest = 100_000;
        if (header is < old or > 1024 || width is <= 0 or > longest || height is 0 or < -longest or > longest || bits is not (1 or 4 or 8 or 16 or 24 or 32) || compression is not (plain or masks) || colors is < 0 or > 256) return null;
        var start = header + 4 * (colors > 0 ? colors : bits <= few ? 1 << bits : 0) + (compression == masks && header == old ? 12 : 0);
        return start + ((long)width * bits + 31) / 32 * 4 * Math.Abs((long)height) <= size ? start : null;
    }

    /// <summary>Una muestra pequeña de una imagen copiada, con su forma.</summary>
    public static WindowPicture? FromImage(nint image, long size, int most)
    {
        const int halftone = 4;
        const uint copy = 0xCC0020;
        var header = Marshal.PtrToStructure<Header>(image);
        if (PixelsAt(header.Size, header.Width, header.Height, header.Bits, header.Compression, header.Used, size) is not { } start) return null;
        var tall = Math.Abs(header.Height);
        var scale = Math.Min(1, (double)most / Math.Max(header.Width, tall));
        var (width, height) = (Math.Max(1, (int)(header.Width * scale)), Math.Max(1, (int)(tall * scale)));
        var screen = GetDC(0);
        var small = CreateCompatibleDC(screen);
        var reduced = CreateDIBSection(screen, new Header { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 }, 0, out var bits, 0, 0);
        try
        {
            if (reduced == 0) return null;
            var old = SelectObject(small, reduced);
            SetStretchBltMode(small, halftone);
            var lines = StretchDIBits(small, 0, 0, width, height, 0, 0, header.Width, tall, image + start, image, 0, copy);
            SelectObject(small, old);
            if (lines == 0) return null;
            var pixels = new byte[width * height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return new(width, height, pixels);
        }
        finally
        {
            DeleteDC(small);
            DeleteObject(reduced);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>Copia ya un trozo de la pantalla, y devuelve cómo reducirlo después sin hacer esperar a nadie.</summary>
    public static Func<WindowPicture?> Grab(ScreenRect area, int mostWidth, int mostHeight)
    {
        const int halftone = 4;
        const uint copy = 0xCC0020;
        var screen = GetDC(0);
        var large = CreateCompatibleDC(screen);
        var picture = CreateCompatibleBitmap(screen, area.Width, area.Height);
        var old = SelectObject(large, picture);
        var isDone = picture != 0 && StretchBlt(large, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, area.Width, area.Height, copy);
        SelectObject(large, old);
        DeleteDC(large);
        ReleaseDC(0, screen);
        return () =>
        {
            var scale = Math.Min(1, Math.Min((double)mostWidth / area.Width, (double)mostHeight / area.Height));
            var (width, height) = (Math.Max(1, (int)(area.Width * scale)), Math.Max(1, (int)(area.Height * scale)));
            var (from, to) = (CreateCompatibleDC(0), CreateCompatibleDC(0));
            var reduced = CreateDIBSection(to, new Header { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 }, 0, out var bits, 0, 0);
            try
            {
                if (!isDone || reduced == 0) return null;
                var (oldFrom, oldTo) = (SelectObject(from, picture), SelectObject(to, reduced));
                SetStretchBltMode(to, halftone);
                isDone = StretchBlt(to, 0, 0, width, height, from, 0, 0, area.Width, area.Height, copy);
                SelectObject(from, oldFrom);
                SelectObject(to, oldTo);
                if (!isDone) return null;
                var pixels = new byte[width * height * 4];
                Marshal.Copy(bits, pixels, 0, pixels.Length);
                var isEmpty = true;
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    isEmpty = isEmpty && (pixels[i] | pixels[i + 1] | pixels[i + 2]) == 0;
                    pixels[i + 3] = 255;
                }
                return isEmpty ? null : new(width, height, pixels);
            }
            finally
            {
                DeleteDC(from);
                DeleteDC(to);
                DeleteObject(picture);
                DeleteObject(reduced);
            }
        };
    }

    /// <summary>Tarda lo que tarde el programa en dibujarse: hay que llamarlo fuera del hilo de la ventana. null si está minimizada, no se deja o es un juego.</summary>
    public static WindowPicture? Take(nint window, int mostWidth, int mostHeight)
    {
        if (IsIconic(window) || IsHungAppWindow(window) || Games.IsGame(window) || OpenWindows.AreaOf(window) is not { Width: > 0, Height: > 0 } whole) return null;
        const int visibleFrame = 9, halftone = 4;
        const uint everything = 2, copy = 0xCC0020;
        // Windows deja un borde invisible alrededor de casi todas.
        var seen = DwmGetWindowAttribute(window, visibleFrame, out var frame, 16) == 0 && frame.Width > 0 && frame.Height > 0 ? frame : whole;
        var scale = Math.Min(1, Math.Min((double)mostWidth / seen.Width, (double)mostHeight / seen.Height));
        var (width, height) = (Math.Max(1, (int)(seen.Width * scale)), Math.Max(1, (int)(seen.Height * scale)));
        var screen = GetDC(0);
        var (large, small) = (CreateCompatibleDC(screen), CreateCompatibleDC(screen));
        var picture = CreateCompatibleBitmap(screen, whole.Width, whole.Height);
        var reduced = CreateDIBSection(screen, new Header { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 }, 0, out var bits, 0, 0);
        try
        {
            if (picture == 0 || reduced == 0) return null;
            var (oldLarge, oldSmall) = (SelectObject(large, picture), SelectObject(small, reduced));
            var isDone = PrintWindow(window, large, everything);
            SetStretchBltMode(small, halftone);
            isDone = isDone && StretchBlt(small, 0, 0, width, height, large, seen.Left - whole.Left, seen.Top - whole.Top, seen.Width, seen.Height, copy);
            SelectObject(large, oldLarge);
            SelectObject(small, oldSmall);
            if (!isDone) return null;
            var pixels = new byte[width * height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            // Todo negro es que el programa no se deja fotografiar.
            var isEmpty = true;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                isEmpty = isEmpty && (pixels[i] | pixels[i + 1] | pixels[i + 2]) == 0;
                pixels[i + 3] = 255;
            }
            return isEmpty ? null : new(width, height, pixels);
        }
        finally
        {
            DeleteDC(large);
            DeleteDC(small);
            DeleteObject(picture);
            DeleteObject(reduced);
            ReleaseDC(0, screen);
        }
    }
}
