using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <param name="Pixels">BGRA con alfa premultiplicado.</param>
public sealed record IconImage(int Size, byte[] Pixels);

public static class IconReader
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoData
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ColorsUsed, ColorsImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfoW(string path, uint attributes, ref FileInfoData info, uint size, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string file, int index, out nint large, nint small, uint count);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, uint step, nint brush, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapHeader header, uint usage, out nint bits, nint section, uint offset);

    /// <summary>Icono que el Explorador enseña para un archivo o carpeta.</summary>
    public static IconImage? ForPath(string path)
    {
        const uint icon = 0x100, large = 0;
        var info = new FileInfoData();
        return SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<FileInfoData>(), icon | large) == 0 ? null : Convert(info.Icon);
    }

    /// <summary>Icono de una entrada "DisplayIcon", con formato "archivo" o "archivo,número".</summary>
    public static IconImage? ForDisplayIcon(string value)
    {
        var (file, index) = ParseDisplayIcon(value);
        // Una ruta de red haría esperar a toda la lista.
        if (file.Length == 0 || file.StartsWith(@"\\") || !File.Exists(file)) return null;
        ExtractIconExW(file, index, out var handle, 0, 1);
        return Convert(handle);
    }

    public static (string File, int Index) ParseDisplayIcon(string value)
    {
        value = Environment.ExpandEnvironmentVariables(value.Trim());
        var comma = value.LastIndexOf(',');
        return comma > 0 && int.TryParse(value[(comma + 1)..], out var index)
            ? (value[..comma].Trim().Trim('"'), index)
            : (value.Trim('"'), 0);
    }

    private static IconImage? Convert(nint icon)
    {
        if (icon == 0) return null;
        const int size = 32;
        var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = size, Height = -size, Planes = 1, BitCount = 32 };
        var dc = CreateCompatibleDC(0);
        var bitmap = CreateDIBSection(dc, ref header, 0, out var bits, 0, 0);
        try
        {
            if (bitmap == 0) return null;
            var previous = SelectObject(dc, bitmap);
            var drawn = DrawIconEx(dc, 0, 0, icon, size, size, 0, 0, 3);
            var pixels = new byte[size * size * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            SelectObject(dc, previous);
            // Los iconos antiguos no tienen transparencia: todo lo pintado se da por opaco.
            if (Enumerable.Range(0, size * size).All(i => pixels[i * 4 + 3] == 0))
                for (var i = 0; i < pixels.Length; i += 4)
                    if ((pixels[i] | pixels[i + 1] | pixels[i + 2]) != 0) pixels[i + 3] = 255;
            return drawn ? new(size, pixels) : null;
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
            DestroyIcon(icon);
        }
    }
}
