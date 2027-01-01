using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>
/// Espera al siguiente fotograma de una pantalla concreta. El aviso general de Windows sigue a la pantalla principal: con dos de distinta frecuencia,
/// lo que se mueve en la rápida iría al paso de la lenta.
/// </summary>
public sealed class ScreenBeat : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Info { public int Size; public ScreenRect Area, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [StructLayout(LayoutKind.Sequential)] private struct Opened { public nint Dc; public uint Adapter; public uint IdLow; public int IdHigh; public uint Source; }
    [StructLayout(LayoutKind.Sequential)] private struct Beat { public uint Adapter, Device, Source; }

    [DllImport("user32.dll")] private static extern nint MonitorFromRect(in ScreenRect area, uint how);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor, ref Info info);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateDCW(string? driver, string device, string? output, nint mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromHdc(ref Opened opened);
    [DllImport("gdi32.dll")] private static extern int D3DKMTWaitForVerticalBlankEvent(in Beat beat);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(in uint adapter);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    private Beat _beat;
    private int _short;

    /// <summary>Sigue a su pantalla; si no, al aviso general de Windows.</summary>
    public bool IsOwn => _beat.Adapter != 0;

    /// <param name="area">Dónde se va a mover: cuenta la pantalla en la que está casi toda.</param>
    public ScreenBeat(ScreenRect area)
    {
        const uint nearest = 2;
        try
        {
            var info = new Info { Size = Marshal.SizeOf<Info>(), Device = "" };
            if (!GetMonitorInfoW(MonitorFromRect(area, nearest), ref info) || CreateDCW(null, info.Device, null, 0) is not (not 0 and var dc)) return;
            var opened = new Opened { Dc = dc };
            if (D3DKMTOpenAdapterFromHdc(ref opened) == 0) _beat = new() { Adapter = opened.Adapter, Source = opened.Source };
            DeleteDC(dc);
        }
        catch (EntryPointNotFoundException) { }
    }

    /// <summary>Vuelve cuando esa pantalla empieza un fotograma nuevo.</summary>
    public void Wait()
    {
        if (IsOwn)
        {
            const double least = 1; // ninguna pantalla va tan deprisa: es que no espera
            const int most = 3;
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            var isDone = D3DKMTWaitForVerticalBlankEvent(_beat) == 0;
            _short = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds < least ? _short + 1 : 0;
            if (isDone && _short < most) return;
            Dispose();
        }
        WaitWindows();
    }

    /// <summary>Vuelve cuando Windows ha juntado otra imagen de todo lo que hay en la pantalla.</summary>
    public static void WaitWindows() { if (DwmFlush() != 0) Thread.Sleep(8); }

    public void Dispose()
    {
        if (IsOwn) D3DKMTCloseAdapter(_beat.Adapter);
        _beat = default;
    }
}
