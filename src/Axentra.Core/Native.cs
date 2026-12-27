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

public static class NativeInfo
{
    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int kind, nint buffer, int size, out int needed);

    /// <summary>Archivo de un proceso sin abrirlo: así Windows también da el de los que son del sistema. Null si ya no está.</summary>
    public static string? ImageOf(int id)
    {
        if (!OperatingSystem.IsWindows()) return null;
        const int processImage = 88, header = 24, size = 32000;
        var buffer = Marshal.AllocHGlobal(header + size);
        try
        {
            // El número del proceso y un texto: lo que ocupa, lo que cabe y dónde está.
            Marshal.WriteInt64(buffer, id);
            Marshal.WriteInt16(buffer, 8, 0);
            Marshal.WriteInt16(buffer, 10, size);
            Marshal.WriteIntPtr(buffer, 16, buffer + header);
            if (NtQuerySystemInformation(processImage, buffer, header, out _) != 0) return null;
            // Los del propio núcleo, como «Registry», no tienen archivo.
            if (Marshal.ReadIntPtr(buffer, 16) is not (not 0 and var text)) return null;
            var path = Marshal.PtrToStringUni(text, (ushort)Marshal.ReadInt16(buffer, 8) / 2);
            return WithLetter(path, Drives.Value);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>De «\Device\HarddiskVolume3\carpeta\app.exe» a «C:\carpeta\app.exe». Null si no está en un disco con letra.</summary>
    public static string? WithLetter(string path, IEnumerable<(string Letter, string Device)> drives) =>
        drives.Where(d => path.StartsWith(d.Device + @"\", StringComparison.OrdinalIgnoreCase)).Select(d => d.Letter + path[d.Device.Length..]).FirstOrDefault();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateFileW(string path, uint access, uint share, nint security, uint how, uint flags, nint template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetFinalPathNameByHandleW(nint file, [Out] char[] path, int size, uint flags);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);

    // Los discos fijos no cambian mientras está abierto.
    private static readonly Lazy<(string Letter, string Device)[]> Drives = new(() => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => (d.Name[..2], DeviceOf(d.Name))).Where(d => d.Item2.Length > 0).ToArray());

    // QueryDosDevice sería más directo, pero sin permiso de administrador puede no contestar.
    private static string DeviceOf(string root)
    {
        const uint shareAll = 7, existing = 3, folder = 0x02000000, asDevice = 2;
        var handle = CreateFileW(root, 0, shareAll, 0, existing, folder, 0);
        if (handle == -1) return "";
        var path = new char[1024];
        var length = (int)GetFinalPathNameByHandleW(handle, path, path.Length, asDevice);
        CloseHandle(handle);
        return length < path.Length ? new string(path, 0, length).TrimEnd('\\') : "";
    }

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
