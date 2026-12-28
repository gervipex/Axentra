using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Una cosa que se ha mirado.</summary>
/// <param name="Page">Página de Configuración donde se cambia, si la hay.</param>
/// <param name="Help">Cómo se arregla cuando no se puede desde Windows.</param>
public sealed record PcFinding(string Title, string Detail, bool IsFine, string? Page = null, string? Help = null);

/// <summary>Busca cosas mal puestas que frenan el PC. Solo mira: no cambia nada.</summary>
public static class PcCheck
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevicesW(string? device, uint index, ref Device found, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string device, int mode, ref Mode found);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public uint State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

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

    /// <summary>A cuánto va cada pantalla y a cuánto puede ir sin cambiar de resolución.</summary>
    public static IReadOnlyList<(int Now, int Most)> Screens()
    {
        const uint inUse = 1;
        const int current = -1;
        var screens = new List<(int, int)>();
        var device = new Device { Size = Marshal.SizeOf<Device>() };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref device, 0); i++)
        {
            var now = new Mode { Size = (ushort)Marshal.SizeOf<Mode>() };
            if ((device.State & inUse) == 0 || !EnumDisplaySettingsW(device.Name, current, ref now)) continue;
            var (most, mode) = (now.Rate, now);
            for (var m = 0; EnumDisplaySettingsW(device.Name, m, ref mode); m++)
                if (mode.Width == now.Width && mode.Height == now.Height && mode.Bits == now.Bits) most = Math.Max(most, mode.Rate);
            screens.Add(((int)now.Rate, (int)most));
        }
        return screens;
    }

    public static IReadOnlyList<PcFinding> Screens(IReadOnlyList<(int Now, int Most)> screens)
    {
        const int rounding = 1; // 59 y 60, o 143 y 144, son lo mismo
        const int unknown = 1; // Windows dice 0 o 1 cuando la pantalla usa la que trae
        return screens.Where(s => s.Now > unknown).Select((s, i) =>
        {
            var title = screens.Count > 1 ? $"Pantalla {i + 1}" : "Pantalla";
            return s.Most - s.Now > rounding
                ? new PcFinding(title, $"Va a {s.Now} Hz y puede ir a {s.Most} Hz con la misma resolución: todo se movería más fluido.", false, "ms-settings:display-advanced")
                : new PcFinding(title, $"Va a {s.Now} Hz, lo máximo con esta resolución.", true);
        }).ToList();
    }

    /// <param name="modules">Tipo según la especificación SMBIOS y velocidad de cada módulo.</param>
    public static PcFinding? Memory(IReadOnlyList<(int Type, int Speed)> modules, bool isLaptop)
    {
        const int ddr4 = 26, ddr5 = 34, plain4 = 2666, plain5 = 4800;
        // En los portátiles la velocidad y los módulos vienen puestos de fábrica.
        if (modules.Count == 0 || isLaptop || modules[0] is not { Type: ddr4 or ddr5, Speed: > 0 } first) return null;
        var name = first.Type == ddr4 ? "DDR4" : "DDR5";
        if (first.Speed <= (first.Type == ddr4 ? plain4 : plain5))
            return new("Memoria", $"{name} a {first.Speed} MT/s, la velocidad básica. Puede que la tuya dé más.", false, Help:
                "Muchas memorias rápidas arrancan a la velocidad básica hasta que se activa la suya.\n\n1. Mira en la etiqueta de la memoria, o en la factura, qué velocidad trae. Si es la misma que ves aquí, está bien así.\n2. Si es más alta, entra en la BIOS al encender el PC, con Supr o F2.\n3. Activa XMP, EXPO o DOCP, guarda y sal.\n\nSi el PC se vuelve inestable, se quita en el mismo sitio.");
        if (modules.Count == 1)
            return new("Memoria", $"{name} a {first.Speed} MT/s, con un solo módulo. Con dos iguales iría más rápida.", false, Help:
                "Con dos módulos iguales, el procesador lee de los dos a la vez. Se nota sobre todo en los juegos. Para saber cuál comprar, busca el modelo exacto del que ya tienes y ponlo en la ranura que diga el manual de tu placa.");
        return new("Memoria", $"{name} a {first.Speed} MT/s, con {modules.Count} módulos.", true);
    }

    public static PcFinding Disk(long free, long total)
    {
        const long little = 20L << 30;
        const double part = 0.1;
        return free < Math.Min(little, total * part)
            ? new("Disco de Windows", $"Solo le quedan {Format.Bytes(free)}. Muy lleno, Windows y los programas van más lentos.", false, "ms-settings:storagesense")
            : new("Disco de Windows", $"Le quedan {Format.Bytes(free)} de {Format.Bytes(total)}.", true);
    }

    public static PcFinding? Power(PowerPlan? active, bool isLaptop)
    {
        var saver = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a");
        if (active is null) return null;
        return active.Id == saver && !isLaptop
            ? new("Plan de energía", "Está en ahorro: el procesador va más lento a propósito. Elige el equilibrado más abajo.", false)
            : new("Plan de energía", $"{active.Name}.", true);
    }

    public static PcFinding Uptime(TimeSpan on)
    {
        const int many = 10;
        return on.TotalDays >= many
            ? new("Último reinicio", $"Hace {(int)on.TotalDays} días. Reiniciar cierra lo que se ha ido quedando abierto.", false, Help: "Usa Reiniciar en el menú de apagado. Apagar y encender no es lo mismo: Windows guarda parte de lo que tenía para encender antes.")
            : new("Último reinicio", on.TotalDays < 1 ? "Hace menos de un día." : $"Hace {Format.Count((int)on.TotalDays, "día", "días")}.", true);
    }
}
