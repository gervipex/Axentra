namespace Axentra.Core;

public static class Format
{
    public static string Count(int n, string singular, string plural) => $"{n} {(n == 1 ? singular : plural)}";

    public static string Bytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{value:0} B" : value >= 100 ? $"{value:0} {units[unit]}" : $"{value:0.0} {units[unit]}";
    }

    public static string ByteRate(double? bytesPerSecond) => bytesPerSecond is >= 1 ? $"{Bytes((long)bytesPerSecond)}/s" : "—";

    /// <summary>Velocidad de red en bits, como la anuncian los proveedores.</summary>
    public static string BitRate(double bytesPerSecond)
    {
        var bits = Math.Max(0, bytesPerSecond) * 8;
        return bits >= 1e9 ? $"{bits / 1e9:0.0} Gbps" : bits >= 1e6 ? $"{bits / 1e6:0.0} Mbps" : $"{bits / 1e3:0} Kbps";
    }

    public static string Uptime()
    {
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        return up.TotalDays >= 1 ? $"{(int)up.TotalDays} d {up.Hours} h" : $"{up.Hours} h {up.Minutes} min";
    }
}
