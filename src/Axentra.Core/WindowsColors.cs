namespace Axentra.Core;

/// <summary>Modo claro u oscuro y color de énfasis de Windows: lo mismo que Configuración, Personalización, Colores.</summary>
public sealed class WindowsColors(IRegistryStore registry, string backupFile, Action announce)
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", Dwm = @"Software\Microsoft\Windows\DWM",
        Accent = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", DesktopKey = @"Control Panel\Desktop";

    private static readonly (string Path, string Name)[] Touched =
    [
        (Personalize, "AppsUseLightTheme"), (Personalize, "SystemUsesLightTheme"), (Personalize, "ColorPrevalence"), (Dwm, "ColorPrevalence"), (Dwm, "AccentColor"),
        (Dwm, "ColorizationColor"), (Dwm, "ColorizationAfterglow"), (Accent, "AccentColorMenu"), (Accent, "StartColorMenu"), (Accent, "AccentPalette"), (DesktopKey, "AutoColorization"),
    ];

    /// <summary>Colores que ofrece Windows, en rojo, verde y azul.</summary>
    public static IReadOnlyList<(string Name, int Color)> Accents { get; } =
    [
        ("Azul", 0x0078D4), ("Turquesa", 0x038387), ("Verde", 0x107C10), ("Amarillo", 0xCA8A04), ("Naranja", 0xCA5010), ("Rojo", 0xD13438),
        ("Rosa", 0xBF0077), ("Morado", 0x744DA9), ("Índigo", 0x4F46B8), ("Gris", 0x5D5A58),
    ];

    public sealed class Saved { public Dictionary<string, string?>? Values { get; set; } }

    public bool HasBackup => SharedFile.Load<Saved>(backupFile).Values is not null;
    public bool AppsAreDark => registry.Get(Hive.User, Personalize, "AppsUseLightTheme") is 0;
    public bool SystemIsDark => registry.Get(Hive.User, Personalize, "SystemUsesLightTheme") is 0;
    /// <summary>Usa el color en Inicio y la barra. Windows solo lo admite con el modo oscuro.</summary>
    public bool ColorsTaskbar => registry.Get(Hive.User, Personalize, "ColorPrevalence") is 1;
    public bool ColorsTitles => registry.Get(Hive.User, Dwm, "ColorPrevalence") is 1;
    public bool IsAutomatic => registry.Get(Hive.User, DesktopKey, "AutoColorization") is 1;
    public int? Color => registry.Get(Hive.User, Dwm, "AccentColor") is int stored ? Swap(stored) & 0xFFFFFF : null;

    public void SetAppsDark(bool dark) => Change(() => registry.Set(Hive.User, Personalize, "AppsUseLightTheme", dark ? 0 : 1));

    public void SetSystemDark(bool dark) => Change(() =>
    {
        registry.Set(Hive.User, Personalize, "SystemUsesLightTheme", dark ? 0 : 1);
        if (!dark) registry.Set(Hive.User, Personalize, "ColorPrevalence", 0);
    });

    public void SetColorsTaskbar(bool on) => Change(() => registry.Set(Hive.User, Personalize, "ColorPrevalence", on ? 1 : 0));
    public void SetColorsTitles(bool on) => Change(() => registry.Set(Hive.User, Dwm, "ColorPrevalence", on ? 1 : 0));

    public void SetAutomatic() => Change(() => registry.Set(Hive.User, DesktopKey, "AutoColorization", 1));

    public void SetColor(int color) => Change(() =>
    {
        registry.Set(Hive.User, DesktopKey, "AutoColorization", 0);
        registry.Set(Hive.User, Accent, "AccentPalette", Palette(color));
        registry.Set(Hive.User, Accent, "AccentColorMenu", Swap(color));
        registry.Set(Hive.User, Accent, "StartColorMenu", Swap(Mix(color, 0, 0.2)));
        registry.Set(Hive.User, Dwm, "AccentColor", Swap(color));
        var solid = unchecked((int)0xC4000000) | color;
        registry.Set(Hive.User, Dwm, "ColorizationColor", solid);
        registry.Set(Hive.User, Dwm, "ColorizationAfterglow", solid);
    });

    /// <summary>Deja todo como estaba antes del primer cambio hecho desde Axentra.</summary>
    public void Restore()
    {
        if (SharedFile.Load<Saved>(backupFile).Values is not { } values) return;
        foreach (var (path, name) in Touched)
        {
            var text = values.GetValueOrDefault($@"{path}\{name}");
            if (text is null) registry.Delete(Hive.User, path, name);
            else registry.Set(Hive.User, path, name, text.StartsWith("n:", StringComparison.Ordinal) ? int.Parse(text[2..]) : Convert.FromBase64String(text[2..]));
        }
        SharedFile.Change<Saved>(backupFile, s => s.Values = null);
        announce();
    }

    private void Change(Action write)
    {
        SharedFile.Change<Saved>(backupFile, s => s.Values ??= Touched.ToDictionary(t => $@"{t.Path}\{t.Name}", t => registry.Get(Hive.User, t.Path, t.Name) switch
        {
            int number => $"n:{number}", byte[] bytes => $"b:{Convert.ToBase64String(bytes)}", _ => (string?)null,
        }));
        write();
        announce();
    }

    // Windows guarda el color opaco y con el azul delante.
    private static int Swap(int color) => unchecked((int)0xFF000000) | (color & 0xFF) << 16 | color & 0xFF00 | color >> 16 & 0xFF;

    private static int Mix(int color, int with, double amount)
    {
        int Channel(int shift) => (int)Math.Round((color >> shift & 0xFF) * (1 - amount) + (with >> shift & 0xFF) * amount) << shift;
        return Channel(16) | Channel(8) | Channel(0);
    }

    /// <summary>De más clara a más oscura, con el color elegido en el centro y uno de contraste al final.</summary>
    public static byte[] Palette(int color)
    {
        int[] shades = [Mix(color, 0xFFFFFF, 0.65), Mix(color, 0xFFFFFF, 0.45), Mix(color, 0xFFFFFF, 0.2), color, Mix(color, 0, 0.2), Mix(color, 0, 0.4), Mix(color, 0, 0.6), 0x881798];
        return shades.SelectMany((c, i) => new[] { (byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(i == 7 ? 0 : 0xFF) }).ToArray();
    }
}
