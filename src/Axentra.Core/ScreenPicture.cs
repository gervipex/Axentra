using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Copia un trozo de la pantalla, reducido. Solo vive en memoria: es lo que se ve detrás de un cristal.</summary>
public static class ScreenPicture
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, XPerMeter, YPerMeter, Used, Important; }

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("user32.dll")] private static extern uint GetSysColor(int index);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref Header info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, int fromWidth, int fromHeight, uint operation);

    /// <summary>Color liso del escritorio, como 0xRRGGBB.</summary>
    public static uint DesktopColor => GetSysColor(1) is var c ? (c & 0xFF) << 16 | c & 0xFF00 | c >> 16 & 0xFF : 0;

    /// <summary>Lo que dibuja una ventana aunque esté tapada; null si no se deja o sale en negro.</summary>
    public static (byte[] Pixels, int Width, int Height)? ReadWindow(nint window)
    {
        const uint withGraphics = 2;
        if (OpenWindows.AreaOf(window) is not { Width: > 0, Height: > 0 } area) return null;
        var screen = GetDC(0);
        if (screen == 0) return null;
        var memory = CreateCompatibleDC(screen);
        var info = new Header { Size = Marshal.SizeOf<Header>(), Width = area.Width, Height = -area.Height, Planes = 1, Bits = 32 };
        var picture = CreateDIBSection(memory, ref info, 0, out var bits, 0, 0);
        try
        {
            if (picture == 0) return null;
            var before = SelectObject(memory, picture);
            var pixels = new byte[area.Width * area.Height * 4];
            var done = PrintWindow(window, memory, withGraphics);
            if (done) Marshal.Copy(bits, pixels, 0, pixels.Length);
            SelectObject(memory, before);
            if (!done) return null;
            for (var i = 0; i < pixels.Length; i += 4 * 997)
                if (pixels[i] + pixels[i + 1] + pixels[i + 2] > 24) return (pixels, area.Width, area.Height);
            return null;
        }
        finally
        {
            if (picture != 0) DeleteObject(picture);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>Píxeles BGRA de arriba abajo, o null si Windows no deja leer la pantalla.</summary>
    public static byte[]? Read(ScreenRect area, int width, int height)
    {
        const int averaged = 4;
        const uint copy = 0x00CC0020;
        var screen = GetDC(0);
        if (screen == 0) return null;
        var memory = CreateCompatibleDC(screen);
        var info = new Header { Size = Marshal.SizeOf<Header>(), Width = width, Height = -height, Planes = 1, Bits = 32 };
        var picture = CreateDIBSection(memory, ref info, 0, out var bits, 0, 0);
        try
        {
            if (picture == 0) return null;
            var before = SelectObject(memory, picture);
            SetStretchBltMode(memory, averaged);
            var done = StretchBlt(memory, 0, 0, width, height, screen, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, copy);
            var pixels = new byte[width * height * 4];
            if (done) Marshal.Copy(bits, pixels, 0, pixels.Length);
            SelectObject(memory, before);
            return done ? pixels : null;
        }
        finally
        {
            if (picture != 0) DeleteObject(picture);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }
}
