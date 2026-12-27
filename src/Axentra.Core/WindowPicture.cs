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
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out ScreenRect value, int size);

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
