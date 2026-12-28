using System.Runtime.InteropServices;
using System.Text;

namespace Axentra.Core;

/// <summary>
/// Los programas de fondos animados (Wallpaper Engine, Lively…) cuelgan su ventana del escritorio. Windows no lo sabe y sigue diciendo que el fondo es la imagen de antes.
/// </summary>
public static class LiveWallpaper
{
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    private delegate bool Visit(nint window, nint param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit, nint param);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, Visit visit, nint param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder text, int size);

    private static bool IsDesktop(nint window)
    {
        var text = new StringBuilder(32);
        GetClassNameW(window, text, text.Capacity);
        return text.ToString() is "Progman" or "WorkerW";
    }

    /// <summary>La ventana que pinta el fondo de esa pantalla, o 0 si lo pinta Windows.</summary>
    public static nint On(ScreenRect screen)
    {
        nint found = 0;
        var shell = OpenWindows.ProcessOf(GetShellWindow());
        EnumWindows((top, _) =>
        {
            if (IsDesktop(top)) EnumChildWindows(top, (child, _) =>
            {
                if (OpenWindows.ProcessOf(child) is var owner && owner != shell && owner != Environment.ProcessId && IsWindowVisible(child) && OpenWindows.AreaOf(child) is { } area && Fills(area, screen)) found = child;
                return found == 0;
            }, 0);
            return found == 0;
        }, 0);
        return found;
    }

    /// <summary>Casi toda la pantalla: algunos dejan fuera un borde.</summary>
    public static bool Fills(ScreenRect area, ScreenRect screen)
    {
        double width = Math.Min(area.Right, screen.Right) - Math.Max(area.Left, screen.Left), height = Math.Min(area.Bottom, screen.Bottom) - Math.Max(area.Top, screen.Top);
        return width > 0 && height > 0 && width * height >= 0.9 * screen.Width * screen.Height;
    }

    private const int Points = 24;

    private static nint WindowAt(ScreenRect strip, int point)
    {
        const uint root = 2;
        return GetAncestor(WindowFromPoint(new() { X = strip.Left + (int)((point + 0.5) * strip.Width / Points), Y = (strip.Top + strip.Bottom) / 2 }), root);
    }

    // Los puntos de la franja donde no hay ninguna ventana encima.
    private static List<int> Free(ScreenRect strip) => [.. Enumerable.Range(0, Points).Where(i => IsDesktop(WindowAt(strip, i)))];

    /// <summary>En cuántos puntos de esa franja se ve una ventana de otro programa, y en cuántos una de Axentra.</summary>
    public static (int Windows, int Own) Over(ScreenRect strip)
    {
        var over = Enumerable.Range(0, Points).Select(i => WindowAt(strip, i)).Where(w => w != 0 && !IsDesktop(w)).ToList();
        var own = over.Count(w => OpenWindows.ProcessOf(w) == Environment.ProcessId);
        return (over.Count - own, own);
    }

    /// <summary>El fondo se ve en toda esa franja, sin ventanas encima.</summary>
    public static bool IsInSight(ScreenRect strip) => Free(strip).Count == Points;

    /// <summary>Claridad del fondo que se ve en esa franja, de 0 a 1; null si lo tapan las ventanas.</summary>
    public static double? Light(ScreenRect strip)
    {
        var free = Free(strip);
        // Leer la pantalla con un juego delante podría darle un tirón: antes se mira si hay algo que leer.
        if (free.Count < 4 || ScreenPicture.Read(strip, Points, 1) is not { } pixels) return null;
        return free.Average(i => (0.11 * pixels[i * 4] + 0.59 * pixels[i * 4 + 1] + 0.3 * pixels[i * 4 + 2]) / 255);
    }
}
