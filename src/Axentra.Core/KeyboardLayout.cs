using System.Runtime.InteropServices;
using System.Text;

namespace Axentra.Core;

/// <param name="Icons">Acciones de F1 a F12, según los dibujos de ese teclado.</param>
public sealed record KeyTemplate(string Name, params string[] Icons);

public static class KeyTemplates
{
    private const string Keep = KeyAction.Original;

    public static IReadOnlyList<KeyTemplate> All { get; } =
    [
        new("Teclado 75 % con rueda", "bajar-brillo", "subir-brillo", "ventanas", "escritorio", Keep, Keep,
            "anterior", "reproducir", "siguiente", "silenciar", "bajar-volumen", "subir-volumen"),
        // Tabla de https://www.asus.com/support/faq/1044480
        new("Portátil ASUS", "silenciar", "bajar-volumen", "subir-volumen", "bajar-brillo", "subir-brillo", "panel-tactil",
            Keep, "proyectar", "bloquear", Keep, "recortar", Keep),
    ];
}

/// <summary>Una tecla del teclado dibujado, con el sitio y el ancho en teclas normales.</summary>
public sealed record BoardKey(int Key, string Name, double X, int Row, double Width);

/// <summary>El teclado dibujado. Las letras y los signos son los que tenga puestos Windows.</summary>
public static class Board
{
    public const double Columns = 16;
    public const int Rows = 6;

    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint kind);

    public static IReadOnlyList<BoardKey> Keys { get; } = Build();

    private static List<BoardKey> Build()
    {
        var keys = new List<BoardKey>();
        var (row, x) = (0, 0.0);
        void Add(int key, string name, double width = 1) { keys.Add(new(key, name, x, row, width)); x += width; }
        void Scan(int first, int last) { for (var i = first; i <= last; i++) { var (key, name) = Printed(i); Add(key, name); } }
        void Next() => (row, x) = (row + 1, 0);

        Add(0x1B, "Esc"); x += 0.4;
        for (var i = 0; i < 12; i++) { Add(KeySettings.F1 + i, $"F{i + 1}"); if (i % 4 == 3) x += i == 11 ? 0 : 0.3; }
        Add(0x2D, "Ins"); Add(0x2E, "Supr"); Next();
        Scan(0x29, 0x29); Scan(0x02, 0x0D); Add(0x08, "⌫", 2); Add(0x24, "Inicio"); Next();
        Add(0x09, "Tab", 1.5); Scan(0x10, 0x1B); var (last, sign) = Printed(0x2B); Add(last, sign, 1.5); Add(0x21, "Re Pág"); Next();
        Add(0x14, "Bloq Mayús", 1.75); Scan(0x1E, 0x28); Add(0x0D, "Intro", 2.25); Add(0x22, "Av Pág"); Next();
        Add(0xA0, "Mayús", 2.25); Scan(0x2C, 0x35); Add(0xA1, "Mayús", 1.75); Add(0x26, "↑"); Add(0x23, "Fin"); Next();
        Add(0xA2, "Ctrl", 1.25); Add(0x5B, "Win", 1.25); Add(0xA4, "Alt", 1.25); Add(0x20, "", 6.25); Add(0xA5, "Alt Gr"); Add(0, "Fn"); Add(0xA3, "Ctrl");
        Add(0x25, "←"); Add(0x28, "↓"); Add(0x27, "→");
        return keys;
    }

    private static (int Key, string Name) Printed(int scan)
    {
        const uint toKey = 1, toLetter = 2;
        var key = MapVirtualKeyW((uint)scan, toKey);
        var letter = (char)(MapVirtualKeyW(key, toLetter) & 0x7FFF); // el bit alto marca los acentos
        return ((int)key, letter > ' ' ? letter.ToString() : "");
    }
}

/// <param name="Brand">Marca como la escribe la gente; vacía si Windows no la sabe.</param>
public sealed record ComputerInfo(bool IsLaptop, string Brand)
{
    [DllImport("powrprof.dll")] private static extern int PowerDeterminePlatformRoleEx(uint version);

    public static ComputerInfo Read(IRegistryStore registry)
    {
        const int mobile = 2, slate = 8;
        var maker = registry.Get(Hive.Machine, @"HARDWARE\DESCRIPTION\System\BIOS", "SystemManufacturer") as string ?? "";
        return new(PowerDeterminePlatformRoleEx(2) is mobile or slate, BrandOf(maker));
    }

    public static string BrandOf(string maker)
    {
        var name = maker.Trim();
        foreach (var (start, brand) in new[] { ("ASUS", "ASUS"), ("Hewlett", "HP"), ("HP", "HP"), ("Dell", "Dell"), ("Micro-Star", "MSI"), ("LENOVO", "Lenovo"),
            ("Acer", "Acer"), ("SAMSUNG", "Samsung"), ("HUAWEI", "Huawei"), ("Microsoft", "Microsoft"), ("GIGABYTE", "Gigabyte"), ("LG", "LG") })
            if (name.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return brand;
        // Lo que ponen las placas sin marca.
        return name.Contains("O.E.M.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("System", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Default", StringComparison.OrdinalIgnoreCase) ? "" : name;
    }
}

public static class ConnectedKeyboards
{
    [StructLayout(LayoutKind.Sequential)] private struct Device { public nint Handle; public uint Type; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetRawInputDeviceList([Out] Device[]? devices, ref uint count, uint size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint GetRawInputDeviceInfoW(nint device, uint what, [Out] char[]? data, ref uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("hid.dll")] private static extern bool HidD_GetProductString(Microsoft.Win32.SafeHandles.SafeFileHandle device, byte[] text, int size);

    /// <summary>Nombres de los teclados externos. Un receptor inalámbrico puede ser también el del ratón: Windows no los distingue.</summary>
    public static IReadOnlyList<string> External()
    {
        var paths = Paths().Where(IsExternal).ToList();
        return paths.DistinctBy(Identity).Select(p => Product(p) is { Length: > 0 } name ? name : "Teclado externo").Distinct().ToList();
    }

    private static IEnumerable<string> Paths()
    {
        const uint keyboard = 1, deviceName = 0x20000007;
        var size = (uint)Marshal.SizeOf<Device>();
        uint count = 0;
        if (GetRawInputDeviceList(null, ref count, size) != 0 || count == 0) yield break;
        var devices = new Device[count];
        var read = GetRawInputDeviceList(devices, ref count, size);
        if (read == uint.MaxValue) yield break;
        foreach (var device in devices.Take((int)read).Where(d => d.Type == keyboard))
        {
            uint length = 0;
            GetRawInputDeviceInfoW(device.Handle, deviceName, null, ref length);
            var name = new char[length + 1];
            if (length > 0 && GetRawInputDeviceInfoW(device.Handle, deviceName, name, ref length) is not (0 or uint.MaxValue)) yield return new string(name).TrimEnd('\0');
        }
    }

    /// <summary>Los de un portátil van por ACPI o I2C; los externos se anuncian con fabricante y modelo USB o Bluetooth.</summary>
    public static bool IsExternal(string path) => path.Contains("VID", StringComparison.OrdinalIgnoreCase) && path.Contains("HID#", StringComparison.OrdinalIgnoreCase);

    /// <summary>Un mismo teclado aparece varias veces, una por cada grupo de teclas.</summary>
    public static string Identity(string path)
    {
        var id = path.Split('#').ElementAtOrDefault(1) ?? path;
        var end = id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase);
        if (end < 0) end = id.IndexOf("&Col", StringComparison.OrdinalIgnoreCase);
        return (end < 0 ? id : id[..end]).ToUpperInvariant();
    }

    private static string Product(string path)
    {
        using var device = CreateFileW(path, 0, 3, 0, 3, 0, 0);
        var text = new byte[254];
        return !device.IsInvalid && HidD_GetProductString(device, text, text.Length) ? Encoding.Unicode.GetString(text).Split('\0')[0].Trim() : "";
    }
}
