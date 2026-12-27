using System.Runtime.InteropServices;

namespace Axentra.Core;

public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInfo { public uint Size; public long Bytes; public long Items; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? root, ref QueryInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(nint window, string? root, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref FileOperation operation);

    public static (long Bytes, long Items) Query()
    {
        var info = new QueryInfo { Size = (uint)Marshal.SizeOf<QueryInfo>() };
        return SHQueryRecycleBinW(null, ref info) == 0 ? (info.Bytes, info.Items) : (0, 0);
    }

    // Sin confirmación, progreso ni sonido: Axentra ya ha preguntado.
    public static void Empty() => SHEmptyRecycleBinW(0, null, 1 | 2 | 4);

    /// <summary>Envía una carpeta a la papelera. Devuelve false si sigue en su sitio.</summary>
    public static bool MoveFolder(string path) => Move([path]);

    /// <summary>Envía archivos y carpetas a la papelera. Si alguno no cabe en ella, Windows avisa antes de borrarlo. Devuelve false si queda alguno.</summary>
    public static bool Move(IReadOnlyList<string> paths)
    {
        const uint delete = 3;
        const ushort allowUndo = 0x40, noConfirmation = 0x10, warnIfPermanent = 0x4000;
        var op = new FileOperation { Function = delete, From = string.Join('\0', paths) + "\0", Flags = allowUndo | noConfirmation | warnIfPermanent };
        return SHFileOperationW(ref op) == 0 && !op.Aborted && !paths.Any(Path.Exists);
    }
}

internal static class NativeInfo
{
    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int kind, nint buffer, int size, out int needed);

    /// <summary>Lee una tabla del sistema; el tamaño cambia entre llamadas, así que se reintenta con más sitio.</summary>
    public static void Read(int kind, Action<nint, int> use, int firstSize = 1 << 19)
    {
        const int tooSmall = unchecked((int)0xC0000004);
        for (var size = firstSize; size <= 1 << 26; size *= 2)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var status = NtQuerySystemInformation(kind, buffer, size, out var used);
                if (status == tooSmall) continue;
                if (status == 0) use(buffer, used);
                return;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }
}

public sealed record MemoryStatus(long TotalBytes, long UsedBytes)
{
    public double Percent => TotalBytes == 0 ? 0 : 100.0 * UsedBytes / TotalBytes;
}

public sealed class SystemMonitor
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    private long _idle, _total;

    public SystemMonitor() => CpuPercent();

    /// <summary>Uso medio de CPU desde la llamada anterior.</summary>
    public double CpuPercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var total = kernel + user; // el tiempo de kernel ya incluye el inactivo
        var (idleDelta, totalDelta) = (idle - _idle, total - _total);
        (_idle, _total) = (idle, total);
        return totalDelta <= 0 ? 0 : Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
    }

    public static MemoryStatus Memory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status)
            ? new((long)status.TotalPhys, (long)(status.TotalPhys - status.AvailPhys))
            : new(0, 0);
    }
}

/// <summary>Trabajo largo que no puede molestar: Windows le da procesador y disco solo cuando sobran.</summary>
public static class Quiet
{
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern bool SetThreadPriority(nint thread, int priority);

    public static Task<T> RunAsync<T>(Func<T> work)
    {
        const int background = 0x10000;
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            if (OperatingSystem.IsWindows()) SetThreadPriority(GetCurrentThread(), background);
            try { done.SetResult(work()); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true }.Start();
        return done.Task;
    }
}
