using System.Runtime.InteropServices;
using System.Text;

namespace Axentra.Core;

/// <param name="Board">Dibujo que le corresponde.</param>
/// <param name="Icons">Acciones de F1 a F12, según los dibujos de ese teclado.</param>
public sealed record KeyTemplate(string Name, string Board, params string[] Icons);

public static class KeyTemplates
{
    private const string Keep = KeyAction.Original;

    public static IReadOnlyList<KeyTemplate> All { get; } =
    [
        new("Teclado 75 % con rueda", Board.Compact, "bajar-brillo", "subir-brillo", "ventanas", "escritorio", Keep, Keep,
            "anterior", "reproducir", "siguiente", "silenciar", "bajar-volumen", "subir-volumen"),
        // Dibujos de un Vivobook. F7 no lleva ninguno.
        new("Portátil ASUS", Board.Asus, "silenciar", "bajar-volumen", "subir-volumen", "bajar-brillo", "subir-brillo", "panel-tactil",
            Keep, "proyectar", "microfono", "camara", "recortar", "myasus"),
    ];

    /// <summary>El de este equipo; null en un portátil del que no se conocen los dibujos.</summary>
    public static KeyTemplate? For(ComputerInfo computer) =>
        computer.IsLaptop && !computer.IsAsusLaptop ? null : All.First(t => t.Board == Board.IdFor(computer));
}

public enum KeyHeight { Full, Upper, Lower }

/// <summary>Una tecla del teclado dibujado, con el sitio y el ancho en teclas normales. Las flechas de un portátil ocupan media fila.</summary>
public sealed record BoardKey(int Key, string Name, double X, int Row, double Width, KeyHeight Height = KeyHeight.Full);

/// <summary>El teclado dibujado. Las letras y los signos son los que tenga puestos Windows.</summary>
public sealed record Board(string Id, double Columns, IReadOnlyList<BoardKey> Keys)
{
    public const string Compact = "compacto", Asus = "asus";
    public const int Rows = 6;

    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint kind);

    public static string IdFor(ComputerInfo computer) => computer.IsAsusLaptop ? Asus : Compact;

    /// <summary>El que corresponde a este equipo.</summary>
    public static Board For(ComputerInfo computer) => computer.IsAsusLaptop ? AsusLaptop() : SeventyFive();

    private sealed class Sheet
    {
        public List<BoardKey> Keys { get; } = [];
        private int _row;
        public double X { get; set; }
        public void Add(int key, string name, double width = 1, KeyHeight height = KeyHeight.Full) { Keys.Add(new(key, name, X, _row, width, height)); X += width; }
        public void Scan(int first, int last) { for (var i = first; i <= last; i++) { var (key, name) = Printed(i); Add(key, name); } }
        public void Next() => (_row, X) = (_row + 1, 0);
    }

    public static Board SeventyFive()
    {
        var b = new Sheet();
        b.Add(0x1B, "Esc"); b.X += 0.4;
        for (var i = 0; i < 12; i++) { b.Add(KeySettings.F1 + i, $"F{i + 1}"); if (i % 4 == 3) b.X += i == 11 ? 0 : 0.3; }
        b.X = 14; b.Add(0x2D, "Ins"); b.Add(0x2E, "Supr"); b.Next();
        b.Scan(0x29, 0x29); b.Scan(0x02, 0x0D); b.Add(0x08, "⌫", 2); b.Add(0x24, "Inicio"); b.Next();
        b.Add(0x09, "Tab", 1.5); b.Scan(0x10, 0x1B); var (last, sign) = Printed(0x2B); b.Add(last, sign, 1.5); b.Add(0x21, "Re Pág"); b.Next();
        b.Add(0x14, "Bloq Mayús", 1.75); b.Scan(0x1E, 0x28); b.Add(0x0D, "Intro", 2.25); b.Add(0x22, "Av Pág"); b.Next();
        b.Add(0xA0, "Mayús", 2.25); b.Scan(0x2C, 0x35); b.Add(0xA1, "Mayús", 1.75); b.Add(0x26, "↑"); b.Add(0x23, "Fin"); b.Next();
        b.Add(0xA2, "Ctrl", 1.25); b.Add(0x5B, "Win", 1.25); b.Add(0xA4, "Alt", 1.25); b.Add(0x20, "", 6.25); b.Add(0xA5, "Alt Gr"); b.Add(0, "Fn"); b.Add(0xA3, "Ctrl");
        b.Add(0x25, "←"); b.Add(0x28, "↓"); b.Add(0x27, "→");
        return new(Compact, 16, b.Keys);
    }

    /// <summary>Vivobook con números a la derecha: tecla &lt; junto a Mayús, flechas de media altura y la fila de arriba sin huecos.</summary>
    public static Board AsusLaptop()
    {
        const double main = 14.5, all = 17.5, top = all / 19;
        var b = new Sheet();
        b.Add(0x1B, "Esc", top);
        for (var i = 0; i < 12; i++) b.Add(KeySettings.F1 + i, $"F{i + 1}", top);
        foreach (var (key, name) in new[] { (0x2C, "Imp pant"), (0x2D, "Insert"), (0x2E, "Supr"), (0x6A, "*"), (0x6F, "/"), (0, "⏻") }) b.Add(key, name, top);
        b.Next();
        var (corner, mark) = Printed(0x29); b.Add(corner, mark, 0.8); b.Scan(0x02, 0x0D); b.Add(0x08, "⌫", main - b.X); b.Add(0x6B, "+"); b.Add(0x6D, "-"); b.Add(0x90, "Bloq Num"); b.Next();
        b.Add(0x09, "Tab", 1.3); b.Scan(0x10, 0x1B); var (last, sign) = Printed(0x2B); b.Add(last, sign, main - b.X); b.Add(0x67, "7"); b.Add(0x68, "8"); b.Add(0x69, "9"); b.Next();
        b.Add(0x14, "Bloq Mayús", 1.5); b.Scan(0x1E, 0x28); b.Add(0x0D, "Intro", main - b.X); b.Add(0x64, "4"); b.Add(0x65, "5"); b.Add(0x66, "6"); b.Next();
        b.Add(0xA0, "Mayús", 1.1); b.Scan(0x56, 0x56); b.Scan(0x2C, 0x35); b.Add(0xA1, "Mayús", main - b.X); b.Add(0x61, "1"); b.Add(0x62, "2"); b.Add(0x63, "3"); b.Next();
        b.Add(0xA2, "Ctrl", 1.1); b.Add(0, "Fn"); b.Add(0x5B, "Win"); b.Add(0xA4, "Alt"); b.Add(0x20, "", main - 5 - b.X); b.Add(0xA5, "Alt Gr"); b.Add(0xA3, "Ctrl");
        b.Add(0x25, "←", 1, KeyHeight.Lower); b.Add(0x26, "↑", 1, KeyHeight.Upper); b.X -= 1; b.Add(0x28, "↓", 1, KeyHeight.Lower); b.Add(0x27, "→", 1, KeyHeight.Lower);
        b.Add(0x60, "0"); b.Add(0x6E, "."); b.Add(0, "Intro");
        return new(Asus, all, b.Keys);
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
    public bool IsAsusLaptop => IsLaptop && Brand == "ASUS";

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

    /// <summary>Nombres de los teclados externos, uno por teclado. Un receptor inalámbrico puede ser también el del ratón: Windows no los distingue.</summary>
    public static IReadOnlyList<string> External()
    {
        return Paths().Where(IsExternal).DistinctBy(Identity).Select(p => Product(p) is { Length: > 0 } name ? name : "Teclado externo").ToList();
    }

    /// <summary>Dos teclados iguales salen como uno solo con su número.</summary>
    public static IReadOnlyList<string> Grouped(IEnumerable<string> names) =>
        names.GroupBy(n => n).Select(g => g.Count() > 1 ? $"{g.Key} ({g.Count()})" : g.Key).ToList();

    /// <summary>Cambia al conectar o quitar un teclado. No abre ninguno, así que se puede mirar a menudo.</summary>
    public static string Mark() => string.Join('|', Paths().Where(IsExternal).Order(StringComparer.Ordinal));

    /// <summary>Lo que se le cuenta a la persona; vacío si no ha cambiado nada.</summary>
    public static string Change(IReadOnlyList<string> before, IReadOnlyList<string> now)
    {
        var (added, gone) = (Extra(now, before), Extra(before, now));
        var told = new List<string>();
        if (gone.Count > 0) told.Add($"Teclado desconectado: {string.Join(", ", gone)}");
        if (added.Count > 0) told.Add($"Teclado conectado: {string.Join(", ", added)}");
        return string.Join(". ", told);

        static List<string> Extra(IReadOnlyList<string> from, IReadOnlyList<string> other)
        {
            var left = from.ToList();
            foreach (var name in other) left.Remove(name);
            return left;
        }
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
