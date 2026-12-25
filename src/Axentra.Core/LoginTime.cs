using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Cuánto tardó en salir el dock la última vez que se entró en Windows. Se queda en este PC.</summary>
public sealed class LoginTime
{
    public DateTime At { get; set; }
    /// <summary>Segundos desde que se entró en Windows hasta que el dock estaba a la vista.</summary>
    public double Total { get; set; }
    /// <summary>De ellos, los que son de Axentra; el resto es lo que tardó Windows en abrirla.</summary>
    public double Own { get; set; }

    [DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformationW(nint server, int session, int what, out nint data, out int size);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint data);

    /// <summary>null si no se sabe cuándo se entró, o si hace tanto que no era el arranque.</summary>
    public static LoginTime? Of(DateTime? login, DateTime opened, DateTime shown)
    {
        if (login is not { } start || start > opened || shown < opened || shown - start > TimeSpan.FromMinutes(10)) return null;
        return new() { At = shown.ToLocalTime(), Total = (shown - start).TotalSeconds, Own = (shown - opened).TotalSeconds };
    }

    public static LoginTime? Now()
    {
        using var self = Process.GetCurrentProcess();
        return Of(SessionStart(), self.StartTime.ToUniversalTime(), DateTime.UtcNow);
    }

    public string Describe()
    {
        var windows = Math.Max(0, Total - Own);
        return $"La última vez, el dock salió {Total:0.0} s después de entrar en Windows: {windows:0.0} s tardó Windows en abrirlo y {Own:0.0} s Axentra en mostrarlo.";
    }

    private static DateTime? SessionStart()
    {
        // WTSINFOW: la hora de entrada va detrás de los contadores y los nombres.
        const int currentSession = -1, sessionInfo = 24, loginAt = 200;
        if (!WTSQuerySessionInformationW(0, currentSession, sessionInfo, out var data, out var size)) return null;
        try { return size >= loginAt + 8 && Marshal.ReadInt64(data, loginAt) is > 0 and var time ? DateTime.FromFileTimeUtc(time) : null; }
        finally { WTSFreeMemory(data); }
    }
}
