using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Axentra.Core;

/// <summary>Cuánto le queda a la batería de lo que guardaba al salir de fábrica.</summary>
/// <param name="Full">Lo que guarda ahora cargada del todo, en mWh.</param>
/// <param name="Design">Lo que guardaba nueva, en mWh.</param>
/// <param name="Cycles">Cargas completas que lleva; 0 si el portátil no lo dice.</param>
public sealed record BatteryHealth(long Full, long Design, int Cycles)
{
    /// <summary>Salud en tanto por ciento. Recién estrenada puede pasar un poco de lo que promete: se queda en 100.</summary>
    public int Percent => (int)Math.Round(Math.Min(100, 100.0 * Full / Design));

    private static readonly Guid BatteryClass = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");

    [StructLayout(LayoutKind.Sequential)] private struct DeviceInterface { public int Size; public Guid Class; public int Flags; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct Question { public uint Tag; public int Level, AtRate; }
    [StructLayout(LayoutKind.Sequential)] public struct Information { public uint Capabilities, Kind, Chemistry, Designed, Full, Alert1, Alert2, Bias, Cycles; }

    [DllImport("setupapi.dll")] private static extern nint SetupDiGetClassDevsW(in Guid type, nint enumerator, nint parent, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(nint set, nint device, in Guid type, uint index, ref DeviceInterface found);
    [DllImport("setupapi.dll")] private static extern bool SetupDiGetDeviceInterfaceDetailW(nint set, in DeviceInterface found, nint detail, int size, out int needed, nint device);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(nint set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint how, uint flags, nint template);
    [DllImport("kernel32.dll")] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, in uint input, int inputSize, out uint output, int outputSize, out int written, nint overlapped);
    [DllImport("kernel32.dll")] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, in Question input, int inputSize, out Information output, int outputSize, out int written, nint overlapped);

    /// <summary>null si el PC no tiene batería propia o no dice cuánto guarda.</summary>
    public static BatteryHealth? Read() => OperatingSystem.IsWindows() ? Sum(ReadAll()) : null;

    /// <summary>Solo cuentan las del propio PC: un SAI también se presenta como batería, pero de las que duran unos minutos.</summary>
    public static BatteryHealth? Sum(IEnumerable<Information> all)
    {
        const uint system = 0x80000000, relative = 0x40000000, shortTerm = 0x20000000, unknown = 0xFFFFFFFF;
        var own = all.Where(b => (b.Capabilities & system) != 0 && (b.Capabilities & (relative | shortTerm)) == 0 && b.Designed is > 0 and not unknown && b.Full is > 0 and not unknown).ToList();
        return own.Count == 0 ? null : new(own.Sum(b => (long)b.Full), own.Sum(b => (long)b.Designed), own.Max(b => b.Cycles is < 20000 ? (int)b.Cycles : 0));
    }

    private static List<Information> ReadAll()
    {
        const uint presentInterfaces = 0x12;
        var all = new List<Information>();
        var set = SetupDiGetClassDevsW(BatteryClass, 0, 0, presentInterfaces);
        if (set is 0 or -1) return all;
        try
        {
            for (uint i = 0; i < 8; i++)
            {
                var found = new DeviceInterface { Size = Marshal.SizeOf<DeviceInterface>() };
                if (!SetupDiEnumDeviceInterfaces(set, 0, BatteryClass, i, ref found)) break;
                if (PathOf(set, found) is { } path && ReadOne(path) is { } battery) all.Add(battery);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return all;
    }

    private static string? PathOf(nint set, in DeviceInterface found)
    {
        const int header = 8, textAt = 4; // el tamaño que espera Windows en 64 bits
        SetupDiGetDeviceInterfaceDetailW(set, found, 0, 0, out var size, 0);
        if (size <= textAt) return null;
        var detail = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(detail, header);
            return SetupDiGetDeviceInterfaceDetailW(set, found, detail, size, out _, 0) ? Marshal.PtrToStringUni(detail + textAt) : null;
        }
        finally { Marshal.FreeHGlobal(detail); }
    }

    private static Information? ReadOne(string path)
    {
        const uint readWrite = 0xC0000000, shared = 3, existing = 3, askTag = 0x294040, askInformation = 0x294044;
        using var device = CreateFileW(path, readWrite, shared, 0, existing, 0, 0);
        if (device.IsInvalid || !DeviceIoControl(device, askTag, 0u, 4, out var tag, 4, out _, 0) || tag == 0) return null;
        return DeviceIoControl(device, askInformation, new Question { Tag = tag }, Marshal.SizeOf<Question>(), out var information, Marshal.SizeOf<Information>(), out _, 0) ? information : null;
    }
}
