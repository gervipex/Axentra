using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Axentra.Core;

/// <summary>Uso de cada núcleo lógico desde la llamada anterior.</summary>
public sealed class CoreMeter
{
    private (long Idle, long Total)[] _previous = [];

    public IReadOnlyList<double> Sample()
    {
        const int processorPerformance = 8, size = 48; // cinco LARGE_INTEGER y un contador, alineados a 8 bytes
        var now = new (long Idle, long Total)[0];
        NativeInfo.Read(processorPerformance, (data, used) => now = Enumerable.Range(0, used / size).Select(i =>
            (Marshal.ReadInt64(data, i * size), Marshal.ReadInt64(data, i * size + 8) + Marshal.ReadInt64(data, i * size + 16))).ToArray(),
            size * Environment.ProcessorCount); // Windows solo acepta un múltiplo exacto
        var usage = now.Select((n, i) =>
        {
            if (i >= _previous.Length || n.Total <= _previous[i].Total) return 0;
            double total = n.Total - _previous[i].Total;
            return Math.Clamp(100 * (total - (n.Idle - _previous[i].Idle)) / total, 0, 100);
        }).ToArray();
        _previous = now;
        return usage;
    }
}

/// <summary>Convierte un contador que solo sube en una velocidad por segundo.</summary>
public sealed class RateMeter
{
    private long _value = -1, _stamp;

    public double Next(long value) => Next(value, Stopwatch.GetTimestamp());

    public double Next(long value, long stamp)
    {
        var seconds = Stopwatch.GetElapsedTime(_stamp, stamp).TotalSeconds;
        var rate = _value < 0 || seconds <= 0 ? 0 : Math.Max(0, value - _value) / seconds;
        (_value, _stamp) = (value, stamp);
        return rate;
    }
}

public sealed class NetworkMeter
{
    private readonly RateMeter _down = new(), _up = new();

    /// <summary>Bytes por segundo de todas las conexiones.</summary>
    public (double Down, double Up) Sample()
    {
        long down = 0, up = 0;
        NetworkInterface[] networks;
        try { networks = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return (0, 0); }
        foreach (var network in networks)
        {
            // Los túneles y la conexión interna repetirían un tráfico que ya cuenta la tarjeta de red.
            if (network.OperationalStatus != OperationalStatus.Up ||
                network.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var statistics = network.GetIPStatistics();
                down += statistics.BytesReceived;
                up += statistics.BytesSent;
            }
            catch (NetworkInformationException) { } // se ha desconectado mientras se leía
        }
        return (_down.Next(down), _up.Next(up));
    }
}

public sealed class DiskMeter(string drive)
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll")]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, nint input, int inputSize, byte[] output, int outputSize, out int returned, nint overlapped);

    private readonly RateMeter _read = new(), _write = new();

    /// <summary>Bytes por segundo, o null si Windows no los da para esta unidad.</summary>
    public (double Read, double Write)? Sample() => Ask() is { } data ? (_read.Next(BitConverter.ToInt64(data, 0)), _write.Next(BitConverter.ToInt64(data, 8))) : null;

    private long _idle, _asked;

    /// <summary>Qué parte del tiempo ha estado ocupado desde la llamada anterior, de 0 a 100; null si Windows no lo da.</summary>
    public double? Busy()
    {
        const int idleTime = 32, queryTime = 56; // en DISK_PERFORMANCE
        if (Ask() is not { } data) return null;
        var (idle, asked) = (BitConverter.ToInt64(data, idleTime), BitConverter.ToInt64(data, queryTime));
        var (quiet, passed, isFirst) = (idle - _idle, asked - _asked, _asked == 0);
        (_idle, _asked) = (idle, asked);
        return isFirst || passed <= 0 ? 0 : Math.Clamp(100 - 100.0 * quiet / passed, 0, 100);
    }

    private byte[]? Ask()
    {
        const uint shareAll = 7, openExisting = 3, diskPerformance = 0x70020;
        using var device = CreateFileW($@"\\.\{drive.TrimEnd('\\')}", 0, shareAll, 0, openExisting, 0, 0);
        var data = new byte[256];
        return device.IsInvalid || !DeviceIoControl(device, diskPerformance, 0, 0, data, data.Length, out _, 0) ? null : data;
    }
}

public sealed record SystemTotals(long Committed, long CommitLimit, long Cache, long Paged, long NonPaged, long Handles, long Processes, long Threads)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInfo
    {
        public uint Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonPaged, PageSize;
        public uint Handles, Processes, Threads;
    }

    [DllImport("kernel32.dll")]
    private static extern bool K32GetPerformanceInfo(out PerformanceInfo info, int size);

    public static SystemTotals Read()
    {
        K32GetPerformanceInfo(out var i, Marshal.SizeOf<PerformanceInfo>());
        long Bytes(nuint pages) => (long)(pages * i.PageSize);
        return new(Bytes(i.CommitTotal), Bytes(i.CommitLimit), Bytes(i.SystemCache), Bytes(i.KernelPaged), Bytes(i.KernelNonPaged), i.Handles, i.Processes, i.Threads);
    }
}
