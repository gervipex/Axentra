using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Los discos que están de verdad en el PC. Google Drive y otros se ponen una letra y dicen ser un disco fijo, pero lo suyo está en internet.</summary>
public static class LocalDisks
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateFileW(string path, uint access, uint share, nint security, uint how, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(nint device, uint what, nint give, int giveSize, [Out] byte[] take, int takeSize, out int used, nint later);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);

    public static List<DriveInfo> All() => DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true, TotalSize: > 0 } && IsReal(d)).ToList();

    private static bool IsReal(DriveInfo drive)
    {
        if (!OperatingSystem.IsWindows() || drive.Name.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase)) return true;
        try { return !IsCloudName(drive.VolumeLabel) && HasDisk(drive.Name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool IsCloudName(string label) => label.StartsWith("Google Drive", StringComparison.OrdinalIgnoreCase);

    /// <summary>Se le pregunta en qué discos físicos está; una letra inventada no sabe contestar. No necesita permiso de administrador.</summary>
    private static bool HasDisk(string root)
    {
        const uint shareAll = 7, existing = 3, whichDisks = 0x560000;
        const int more = 234; // está repartido en varios
        var handle = CreateFileW($@"\\.\{root.TrimEnd('\\')}", 0, shareAll, 0, existing, 0, 0);
        if (handle == -1) return false;
        var answer = new byte[256];
        var knows = DeviceIoControl(handle, whichDisks, 0, 0, answer, answer.Length, out _, 0) || Marshal.GetLastPInvokeError() == more;
        CloseHandle(handle);
        return knows;
    }
}
