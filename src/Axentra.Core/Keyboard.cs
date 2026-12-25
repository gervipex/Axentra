namespace Axentra.Core;

/// <param name="Code">Código de la tecla; los de teclas extendidas empiezan por 0xE0.</param>
public sealed record KeyInfo(string Name, ushort Code);

/// <summary>Cambia teclas con "Scancode Map", el mecanismo propio de Windows. Se aplica al reiniciar.</summary>
public sealed class KeyMapService(IRegistryStore registry)
{
    private const string Path = @"SYSTEM\CurrentControlSet\Control\Keyboard Layout";
    private const string Name = "Scancode Map";

    public const ushort Disabled = 0;
    public const ushort CapsLock = 0x3A, LeftCtrl = 0x1D, Escape = 0x01, Backspace = 0x0E;

    /// <summary>Teclas que suelen molestar. Ninguna impide escribir ni iniciar sesión si se desactiva.</summary>
    public static IReadOnlyList<KeyInfo> Keys { get; } =
    [
        new("Bloq Mayús", CapsLock), new("Insertar", 0xE052), new("Windows izquierda", 0xE05B),
        new("Windows derecha", 0xE05C), new("F1", 0x3B), new("Bloq Despl", 0x46),
    ];

    public static IReadOnlyList<KeyInfo> Targets { get; } =
        [new("Desactivada", Disabled), new("Control", LeftCtrl), new("Escape", Escape), new("Retroceso", Backspace)];

    public IReadOnlyDictionary<ushort, ushort> Read() => Decode(registry.Get(Hive.Machine, Path, Name) as byte[]);

    /// <summary>Cambia una tecla y respeta los cambios que haya hecho otro programa. target null la deja normal.</summary>
    public void Set(ushort key, ushort? target)
    {
        var map = new Dictionary<ushort, ushort>(Read());
        if (target is { } value) map[key] = value;
        else map.Remove(key);
        if (map.Count == 0) registry.Delete(Hive.Machine, Path, Name);
        else registry.Set(Hive.Machine, Path, Name, Encode(map));
    }

    // Cabecera de 8 bytes a cero, número de entradas (con la final) y pares destino-origen.
    public static byte[] Encode(IReadOnlyDictionary<ushort, ushort> map)
    {
        var data = new byte[12 + 4 * (map.Count + 1)];
        BitConverter.GetBytes(map.Count + 1).CopyTo(data, 8);
        var at = 12;
        foreach (var (key, target) in map.OrderBy(p => p.Key))
        {
            BitConverter.GetBytes(target).CopyTo(data, at);
            BitConverter.GetBytes(key).CopyTo(data, at + 2);
            at += 4;
        }
        return data;
    }

    public static IReadOnlyDictionary<ushort, ushort> Decode(byte[]? data)
    {
        var map = new Dictionary<ushort, ushort>();
        if (data is null || data.Length < 16) return map;
        var count = Math.Min(BitConverter.ToInt32(data, 8) - 1, (data.Length - 12) / 4);
        for (var i = 0; i < count; i++)
            map[BitConverter.ToUInt16(data, 14 + 4 * i)] = BitConverter.ToUInt16(data, 12 + 4 * i);
        return map;
    }
}
