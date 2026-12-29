using System.Runtime.InteropServices;

namespace Axentra.Core;

public sealed record ScreenMode(int Width, int Height, int Rate)
{
    public string Size => $"{Width} × {Height}";
    public string Speed => $"{Rate} Hz";
}

/// <summary>Qué pantallas se usan, con los mismos nombres que Windows + P.</summary>
public enum Projection { OnlyFirst = 1, Duplicate = 2, Extend = 4, OnlySecond = 8 }

/// <summary>La resolución, la frecuencia y el reparto de las pantallas, con las funciones públicas de Windows.</summary>
public static class Displays
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string device, int mode, ref Mode found);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string device, ref Mode mode, nint window, uint how, nint more);
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint what, out int paths, out int modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint what, ref int paths, byte[] path, ref int modes, byte[] mode, out Projection now);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint what, ref int paths, byte[] path, ref int modes, byte[] mode, nint none);
    [DllImport("user32.dll")] private static extern int SetDisplayConfig(int paths, nint path, int modes, nint mode, uint how);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public ushort Version, DriverVersion, Size, Extra;
        public uint Fields;
        public int X, Y;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, Resolution, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public ushort LogPixels;
        public uint Bits, Width, Height, Flags, Rate, IcmMethod, IcmIntent, MediaType, Dither, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    private static Mode Blank() => new() { Size = (ushort)Marshal.SizeOf<Mode>() };

    /// <summary>Cómo está ahora esa pantalla y todo lo que admite; null si Windows no lo dice.</summary>
    public static (ScreenMode Now, IReadOnlyList<ScreenMode> All)? Read(string device)
    {
        const int current = -1;
        var now = Blank();
        if (device.Length == 0 || !EnumDisplaySettingsW(device, current, ref now)) return null;
        var (all, mode) = (new List<ScreenMode>(), Blank());
        for (var i = 0; EnumDisplaySettingsW(device, i, ref mode); i++)
            if (mode.Bits == now.Bits) all.Add(new((int)mode.Width, (int)mode.Height, (int)mode.Rate));
        return (new((int)now.Width, (int)now.Height, (int)now.Rate), all);
    }

    /// <summary>Los tamaños que se pueden elegir, del mayor al menor. Los más bajos que 720 no dejan sitio a las ventanas.</summary>
    public static IReadOnlyList<ScreenMode> Sizes(ScreenMode now, IEnumerable<ScreenMode> all)
    {
        const int least = 720, most = 6;
        var sizes = all.Where(m => m.Height >= least && m.Width > m.Height == now.Width > now.Height).GroupBy(m => (m.Width, m.Height))
            // Al cambiar de tamaño se queda con la frecuencia de ahora, si puede.
            .Select(g => g.FirstOrDefault(m => m.Rate == now.Rate) ?? g.MaxBy(m => m.Rate)!)
            .OrderByDescending(m => (long)m.Width * m.Height).ToList();
        // Primero las de la misma forma que la mayor: las demás saldrían estiradas o con bandas.
        if (sizes.Count > most && sizes[0] is var native)
            sizes = [.. sizes.OrderBy(m => m == now ? 0 : Math.Abs((double)m.Width / m.Height - (double)native.Width / native.Height) < 0.02 ? 1 : 2).Take(most).OrderByDescending(m => (long)m.Width * m.Height)];
        return sizes;
    }

    /// <summary>Las frecuencias del tamaño de ahora, de la más alta a la más baja. 59 y 60 son la misma.</summary>
    public static IReadOnlyList<ScreenMode> Rates(ScreenMode now, IEnumerable<ScreenMode> all)
    {
        const int least = 48;
        var rates = new List<ScreenMode>();
        foreach (var mode in all.Where(m => m.Width == now.Width && m.Height == now.Height && m.Rate >= least).Distinct().OrderByDescending(m => m.Rate))
        {
            if (rates.Count > 0 && rates[^1].Rate - mode.Rate <= 1) { if (mode == now) rates[^1] = mode; continue; }
            rates.Add(mode);
        }
        return rates;
    }

    /// <summary>Lo cambia si la pantalla lo admite.</summary>
    public static bool Set(string device, ScreenMode wanted)
    {
        const uint width = 0x80000, height = 0x100000, rate = 0x400000, test = 2, remember = 1;
        var mode = Blank();
        if (!EnumDisplaySettingsW(device, -1, ref mode)) return false;
        (mode.Width, mode.Height, mode.Rate, mode.Fields) = ((uint)wanted.Width, (uint)wanted.Height, (uint)wanted.Rate, width | height | rate);
        return ChangeDisplaySettingsExW(device, ref mode, 0, test, 0) == 0 && ChangeDisplaySettingsExW(device, ref mode, 0, remember, 0) == 0;
    }

    private const int PathSize = 72, ModeSize = 64;

    /// <summary>Cuántas pantallas hay enchufadas, aunque alguna no se esté usando.</summary>
    public static int Connected
    {
        get
        {
            const uint all = 1;
            try
            {
                if (GetDisplayConfigBufferSizes(all, out var paths, out var modes) != 0) return 1;
                var (path, mode) = (new byte[paths * PathSize], new byte[modes * ModeSize]);
                return QueryDisplayConfig(all, ref paths, path, ref modes, mode, 0) == 0 ? CountTargets(path.AsSpan(0, paths * PathSize)) : 1;
            }
            catch (EntryPointNotFoundException) { return 1; }
        }
    }

    /// <summary>Cada pantalla sale una vez por cada salida de la tarjeta gráfica que podría llevarla.</summary>
    public static int CountTargets(ReadOnlySpan<byte> paths)
    {
        const int target = 20, isThere = 60;
        var found = new HashSet<(long, int)>();
        for (; paths.Length >= PathSize; paths = paths[PathSize..])
            if (MemoryMarshal.Read<int>(paths[isThere..]) != 0) found.Add((MemoryMarshal.Read<long>(paths[target..]), MemoryMarshal.Read<int>(paths[(target + 8)..])));
        return found.Count;
    }

    /// <summary>null si Windows no lo tiene guardado con uno de esos nombres.</summary>
    public static Projection? Now
    {
        get
        {
            const uint saved = 4;
            try
            {
                if (GetDisplayConfigBufferSizes(saved, out var paths, out var modes) != 0) return null;
                return QueryDisplayConfig(saved, ref paths, new byte[paths * PathSize], ref modes, new byte[modes * ModeSize], out Projection now) == 0 && Enum.IsDefined(now) ? now : null;
            }
            catch (EntryPointNotFoundException) { return null; }
        }
    }

    public static bool Use(Projection wanted)
    {
        const uint apply = 0x80;
        return SetDisplayConfig(0, 0, 0, 0, (uint)wanted | apply) == 0;
    }
}

/// <summary>
/// El ahorro de energía. Windows no deja encenderlo desde otro programa, pero sí decir con cuánta batería se enciende solo: con el 100 % se enciende ya.
/// Al apagarlo se deja la cantidad que había. Enchufado no se enciende.
/// </summary>
public static class EnergySaver
{
    private static readonly Guid Group = new("de830923-a562-41af-a086-e3a2c6bad2da"), Threshold = new("e69653ca-cf7f-4f05-aa73-cb833fa90ad4");
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, in Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid group, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(nint root, in Guid scheme, in Guid group, in Guid setting, uint value);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
    [StructLayout(LayoutKind.Sequential)] private struct PowerStatus { public byte Line, Flag, Percent, Saver; public int Life, FullLife; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);

    public const int Always = 100;
    public static bool IsOn => GetSystemPowerStatus(out var status) && status.Saver == 1;

    private static Guid? Scheme()
    {
        if (PowerGetActiveScheme(0, out var found) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(found); } finally { LocalFree(found); }
    }

    /// <summary>Con cuánta batería se enciende solo.</summary>
    public static int? StartsAt() => Scheme() is { } scheme && PowerReadDCValueIndex(0, scheme, Group, Threshold, out var value) == 0 ? (int)value : null;

    /// <returns>false si Windows no lo permite.</returns>
    public static bool StartAt(int percent) => Scheme() is { } scheme && PowerWriteDCValueIndex(0, scheme, Group, Threshold, (uint)Math.Clamp(percent, 0, Always)) == 0 && PowerSetActiveScheme(0, scheme) == 0;
}
