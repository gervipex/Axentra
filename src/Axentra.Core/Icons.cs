using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <param name="Pixels">BGRA con alfa premultiplicado.</param>
public sealed record IconImage(int Size, byte[] Pixels)
{
    /// <summary>Reducido a ese tamaño: cada píxel es la media de los que cubre, y así los bordes salen suaves.</summary>
    public IconImage Shrink(int size)
    {
        if (size >= Size || size < 1) return this;
        var pixels = new byte[size * size * 4];
        var step = (double)Size / size;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var (sum, all) = (new double[4], 0.0);
                for (var v = (int)(y * step); v < Math.Min(Size, (y + 1) * step); v++)
                    for (var u = (int)(x * step); u < Math.Min(Size, (x + 1) * step); u++)
                    {
                        var part = (Math.Min(v + 1, (y + 1) * step) - Math.Max(v, y * step)) * (Math.Min(u + 1, (x + 1) * step) - Math.Max(u, x * step));
                        all += part;
                        for (var i = 0; i < 4; i++) sum[i] += part * Pixels[(v * Size + u) * 4 + i];
                    }
                for (var i = 0; i < 4; i++) pixels[(y * size + x) * 4 + i] = (byte)Math.Round(sum[i] / all);
            }
        return new(size, pixels);
    }
}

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

    // SHGetFileInfo falla a veces si se le llama desde varios hilos a la vez.
    private static readonly Lock Gate = new();

    private static bool Read(string path, ref FileInfoData info, uint flags)
    {
        lock (Gate) return SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<FileInfoData>(), flags) != 0;
    }

    /// <summary>Icono que el Explorador enseña para un archivo o carpeta.</summary>
    public static IconImage? ForPath(string path)
    {
        const uint icon = 0x100, large = 0;
        var info = new FileInfoData();
        return Read(path, ref info, icon | large) ? Convert(info.Icon) : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StockIcon
    {
        public int Size;
        public nint Icon;
        public int Index, Number;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
    }

    [DllImport("shell32.dll")] private static extern int SHGetStockIconInfo(uint id, uint flags, ref StockIcon info);
    [DllImport("shell32.dll")] private static extern int SHGetImageList(int kind, in Guid type, out nint list);
    [DllImport("comctl32.dll")] private static extern nint ImageList_GetIcon(nint list, int index, uint flags);

    /// <summary>Icono grande, para verlo ampliado. Sin huge es de 48 píxeles y ocupa mucha menos memoria.</summary>
    public static IconImage? LargeForPath(string path, bool huge = true)
    {
        const uint systemIndex = 0x4000;
        var info = new FileInfoData();
        return Read(path, ref info, systemIndex) ? FromSystemList(info.Index, huge) : null;
    }

    /// <summary>El programa trae icono propio. Si no, Windows enseña uno en blanco igual para todos.</summary>
    public static bool HasOwn(string file) => ExtractIconExW(file, -1, 0, 0, 0) is > 0 and < uint.MaxValue;
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconExW(string file, int index, nint large, nint small, uint count);

    public static IconImage? RecycleBin(bool full)
    {
        const uint systemIndex = 0x4000;
        var info = new StockIcon { Size = Marshal.SizeOf<StockIcon>() };
        return SHGetStockIconInfo(full ? 32u : 31u, systemIndex, ref info) == 0 ? FromSystemList(info.Index) : null;
    }

    private static IconImage? FromSystemList(int index, bool huge = true)
    {
        const int extraLarge = 2, jumbo = 4; // 48 y 256 píxeles
        IconImage? At(int kind, int size) =>
            SHGetImageList(kind, new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), out var list) == 0 ? Convert(ImageList_GetIcon(list, index, 1), size) : null;
        // Si el programa no trae icono de 256, Windows deja el pequeño en una esquina.
        return huge && At(jumbo, 256) is { } big && Enumerable.Range(0, 256 * 256).Any(i => (i % 256 >= 64 || i / 256 >= 64) && big.Pixels[i * 4 + 3] != 0)
            ? big : At(extraLarge, 48);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageFactory { [PreserveSig] int GetImage(long size, int flags, out nint bitmap); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid type, [MarshalAs(UnmanagedType.Interface)] out IImageFactory? item);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, ref BitmapHeader header, uint usage);

    /// <summary>Icono de cualquier cosa que el Explorador sepa enseñar, también las apps de la tienda.</summary>
    public static IconImage? ForShellItem(string path, int size)
    {
        const int iconOnly = 4, scaleUp = 0x100; // sin esto, los iconos pequeños salen dentro de un marco
        if (SHCreateItemFromParsingName(path, 0, typeof(IImageFactory).GUID, out var item) != 0 || item is null ||
            item.GetImage((long)size << 32 | (uint)size, iconOnly | scaleUp, out var bitmap) != 0) return null;
        var dc = CreateCompatibleDC(0);
        try
        {
            var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = size, Height = -size, Planes = 1, BitCount = 32 };
            var pixels = new byte[size * size * 4];
            return GetDIBits(dc, bitmap, 0, (uint)size, pixels, ref header, 0) == size ? new(size, MakeOpaque(pixels)) : null;
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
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

    // Los iconos antiguos no tienen transparencia: todo lo pintado se da por opaco.
    private static byte[] MakeOpaque(byte[] pixels)
    {
        if (Enumerable.Range(0, pixels.Length / 4).All(i => pixels[i * 4 + 3] == 0))
            for (var i = 0; i < pixels.Length; i += 4)
                if ((pixels[i] | pixels[i + 1] | pixels[i + 2]) != 0) pixels[i + 3] = 255;
        return pixels;
    }

    private static IconImage? Convert(nint icon, int size = 32)
    {
        if (icon == 0) return null;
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
            return drawn ? new(size, MakeOpaque(pixels)) : null;
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
            DestroyIcon(icon);
        }
    }
}
