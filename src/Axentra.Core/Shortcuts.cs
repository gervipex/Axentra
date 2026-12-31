namespace Axentra.Core;

/// <summary>Una combinación de teclas, con el código de Windows de la principal.</summary>
public sealed record Chord(int Key, bool Ctrl = false, bool Alt = false, bool Shift = false, bool Win = false)
{
    private static readonly Dictionary<int, string> Named = new()
    {
        [0x20] = "Espacio", [0x25] = "←", [0x26] = "↑", [0x27] = "→", [0x28] = "↓", [0x21] = "Re Pág", [0x22] = "Av Pág", [0x23] = "Fin", [0x24] = "Inicio", [0x2D] = "Insert", [0x09] = "Tab", [0x0D] = "Intro",
    };

    [System.Text.Json.Serialization.JsonIgnore] public bool IsFunction => Key is >= 0x70 and <= 0x87;
    private string KeyName => IsFunction ? $"F{Key - 0x6F}" : Key is >= '0' and <= '9' or >= 'A' and <= 'Z' ? ((char)Key).ToString() : Named.GetValueOrDefault(Key, "");
    [System.Text.Json.Serialization.JsonIgnore] public string Name => string.Join(" + ", new[] { Win ? "Windows" : "", Ctrl ? "Ctrl" : "", Alt ? "Alt" : "", Shift ? "Mayús" : "", KeyName }.Where(p => p.Length > 0));

    /// <summary>Por qué no puede usarse; null si vale.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Problem
    {
        get
        {
            if (KeyName.Length == 0) return "Esa tecla no se puede usar.";
            if (!Ctrl && !Alt && !Win && !IsFunction) return "Añade Ctrl, Alt o Windows, o usa una tecla F.";
            var isTaken = this switch
            {
                { Ctrl: true, Alt: false, Win: false, Shift: false, Key: 'A' or 'C' or 'F' or 'N' or 'O' or 'P' or 'S' or 'T' or 'V' or 'W' or 'X' or 'Y' or 'Z' or 0x09 or 0x0D } => true,
                { Alt: true, Key: 0x09 or 0x73 } or { Win: true, Key: 'L' or 'D' or 'E' or 'R' or 'V' or 0x09 } or { Ctrl: true, Win: true, Key: 0x25 or 0x27 or 0x73 or 'D' } => true,
                _ => false,
            };
            return isTaken ? $"{Name} ya lo usan Windows y casi todos los programas." : null;
        }
    }
}

/// <param name="IsOn">Viene puesto.</param>
public sealed record ShortcutInfo(string Id, string Name, string Detail, Chord Keys, bool IsOn);

public sealed class SavedShortcut
{
    public bool IsOn { get; set; }
    public Chord? Keys { get; set; }
}

/// <summary>Los atajos de las pantallas de Axentra, todos juntos. Solo se guarda lo que se cambia.</summary>
public sealed class ShortcutSettings
{
    public const string Spotlight = "spotlight", Launchpad = "launchpad", Mission = "mission", MissionToo = "mission2", DesktopLeft = "izquierda", DesktopRight = "derecha";

    public static IReadOnlyList<ShortcutInfo> All { get; } =
    [
        new(Spotlight, "Buscador", "Busca programas, archivos y ajustes, y hace cuentas.", new(0x20, Alt: true), true),
        new(Launchpad, "Todas las apps", "Se abre con esto, además de con la tecla Windows.", new(0x73), false),
        new(Mission, "Ventanas y escritorios", "Todas las ventanas a la vez y tus escritorios.", new(0x26, Ctrl: true), true),
        new(MissionToo, "Ventanas y escritorios, otra tecla", "Por si prefieres una sola, como en el Mac.", new(0x72), false),
        new(DesktopLeft, "Escritorio de la izquierda", "Pasa al escritorio de Windows de al lado.", new(0x25, Ctrl: true), false),
        new(DesktopRight, "Escritorio de la derecha", "En los textos, Ctrl + flecha salta de palabra: por eso viene apagado.", new(0x27, Ctrl: true), false),
    ];

    public Dictionary<string, SavedShortcut> Items { get; set; } = [];

    public Chord KeysOf(ShortcutInfo info) => Items.GetValueOrDefault(info.Id)?.Keys ?? info.Keys;
    public bool IsOn(ShortcutInfo info) => Items.GetValueOrDefault(info.Id)?.IsOn ?? info.IsOn;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsAny => All.Any(IsOn);

    /// <summary>Qué hay que hacer con esa pulsación; null si nada.</summary>
    public string? Find(Chord pressed) => All.FirstOrDefault(i => IsOn(i) && KeysOf(i) == pressed)?.Id;

    /// <summary>Lo cambia, o dice por qué no se puede.</summary>
    public string? Set(ShortcutInfo info, Chord keys, bool isOn)
    {
        if (keys.Problem is { } problem) return problem;
        if (isOn && All.FirstOrDefault(o => o.Id != info.Id && IsOn(o) && KeysOf(o) == keys) is { } other) return $"{keys.Name} ya abre {other.Name}.";
        Items[info.Id] = new() { IsOn = isOn, Keys = keys };
        return null;
    }
}
