using System.Runtime.InteropServices;
using System.Text;

namespace Axentra.Core;

/// <summary>Lo que se ha visto de una tecla F: qué manda sola, qué manda con Fn y qué dibujo tiene.</summary>
/// <param name="Plain">Una acción de <see cref="KeyActions"/>, <see cref="KeyAction.Original"/> si manda su tecla F, o una de las constantes.</param>
/// <param name="WithFn">Lo mismo con Fn pulsada; null si el teclado no tiene Fn.</param>
public sealed record KeyReading(string Plain, string? WithFn, string Icon)
{
    /// <summary>No llega nada a Windows: el teclado se la guarda.</summary>
    public const string Silent = "no-llega";
    /// <summary>Algo que Axentra no sabe hacer, como el modo avión o la luz del teclado.</summary>
    public const string Other = "otra";

    /// <summary>Tecla de Windows que manda sola cuando el teclado ya le da una función, como la de subir el volumen; null si manda F1 a F12, nada o una combinación.</summary>
    public int? OwnKey => Plain != KeyAction.Original && KeyActions.Find(Plain).Keys is [var key] ? key : null;

    /// <summary>A Windows le llega una tecla suelta: su F, con Fn o sin ella, o la de su función. Si no, cambiarla solo sirve cuando el teclado pasa a otro modo.</summary>
    public bool Arrives => Plain == KeyAction.Original || WithFn == KeyAction.Original || OwnKey is not null;

    /// <summary>Lo que conviene que haga: su dibujo, salvo que el teclado ya lo haga por su cuenta sin Fn.</summary>
    public KeyAction Suggested => (Plain == KeyAction.Original || !Arrives) && Icon != Other ? new(Icon) : KeyAction.Keep;
}

public sealed record KeyTemplate(string Id, string Name, params string[] Icons);

public static class KeyTemplates
{
    public static IReadOnlyList<KeyTemplate> All { get; } =
    [
        new("ninguna", "Ninguna"),
        // Tabla de https://www.asus.com/support/faq/1044480
        new("asus", "Portátil ASUS", "silenciar", "bajar-volumen", "subir-volumen", "bajar-brillo", "subir-brillo", "panel-tactil",
            KeyReading.Other, "proyectar", "bloquear", KeyReading.Other, "recortar", KeyReading.Other),
        new("perilla", "Teclado 75 % con perilla", "bajar-brillo", "subir-brillo", "ventanas", "escritorio", KeyReading.Other, KeyReading.Other,
            "anterior", "reproducir", "siguiente", "silenciar", "bajar-volumen", "subir-volumen"),
    ];

    public static KeyTemplate For(ComputerInfo computer) =>
        All.First(t => t.Id == (computer.IsLaptop && computer.Brand == "ASUS" ? "asus" : "ninguna"));
}

public enum PressKind { Ignored, Cancel, WrongKey, Reading }

/// <summary>Convierte lo que llega del teclado en una sola lectura por pulsación, sin tocar Windows.</summary>
public sealed class KeyReader
{
    private const int Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Win = 0x5B, Escape = 0x1B, Tab = 0x09, Unnamed = 0xFF;
    private readonly Dictionary<int, long> _held = [];
    private readonly HashSet<int> _blocked = [];

    // El gancho del teclado distingue izquierda y derecha.
    private static int Normalize(int key) => key switch { 0xA0 or 0xA1 => Shift, 0xA2 or 0xA3 => Ctrl, 0xA4 or 0xA5 => Alt, 0x5C => Win, _ => key };

    /// <param name="function">Tecla que se ha pedido, de F1 a F12.</param>
    /// <returns>Si Windows no debe recibirla, y qué ha sido.</returns>
    public (bool Block, PressKind Kind, string? Reading) Handle(int raw, bool down, int function, long milliseconds)
    {
        var key = Normalize(raw);
        if (!down)
        {
            _held.Remove(key);
            return (_blocked.Remove(raw), PressKind.Ignored, null);
        }
        // Mantenerla pulsada la repite. Algunas teclas de marca nunca avisan de que se sueltan: pasado un rato cuentan como nuevas.
        var repeated = _held.TryGetValue(key, out var last) && milliseconds - last < 900;
        _held[key] = milliseconds;
        if (key is Shift or Ctrl or Alt) return (false, PressKind.Ignored, null);
        var with = _held.Where(h => h.Key is Shift or Ctrl or Alt or Win && h.Key != key && milliseconds - h.Value < 5000).Select(h => h.Key).ToHashSet();
        if (key == Tab && with.Contains(Alt)) return (false, PressKind.Ignored, null); // cambiar de ventana
        _blocked.Add(raw);
        if (repeated || key is Win or Unnamed) return (true, PressKind.Ignored, null);
        if (with.Count == 0 && key == Escape) return (true, PressKind.Cancel, null);
        if (with.Count == 0 && key == function) return (true, PressKind.Reading, KeyAction.Original);
        if (KeyActions.Identify(key, with) is { } action) return (true, PressKind.Reading, action);
        // Letras, flechas y las demás teclas F: se ha pulsado otra sin querer.
        if (!with.Contains(Win) && (!KeySettings.CanAdd(key) || with.Count > 0)) return (true, PressKind.WrongKey, null);
        return (true, PressKind.Reading, KeyReading.Other);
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
