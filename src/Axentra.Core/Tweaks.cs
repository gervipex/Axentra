using System.Text.Json;

namespace Axentra.Core;

/// <param name="Value">Valor cuando el ajuste está activado (int o string).</param>
/// <param name="WindowsDefault">Valor de fábrica; null significa que el valor no existe.</param>
public sealed record RegSetting(Hive Hive, string Path, string Name, object Value, object? WindowsDefault = null);

/// <param name="Service">Servicio que hay que parar al activarlo; su inicio se guarda en Settings.</param>
/// <param name="Tasks">Tareas programadas que se desactivan.</param>
public sealed record Tweak(string Id, string Title, string Description, IReadOnlyList<RegSetting> Settings,
    bool RequiresAdmin = false, bool NeedsSignOut = false, string Group = "", bool Recommended = true,
    string? Service = null, string[]? Tasks = null)
{
    public bool NeedsAdmin => RequiresAdmin || Settings.Any(s => s.Hive == Hive.Machine);
}

/// <summary>Aplica ajustes del registro guardando antes el valor original de cada uno.</summary>
public sealed class TweakService(IRegistryStore registry, string backupFile)
{
    private sealed record Saved(string Kind, string? Value);

    private static string Key(RegSetting s) => $"{s.Hive}|{s.Path}|{s.Name}";

    public bool IsApplied(Tweak tweak) =>
        tweak.Settings.All(s => Equals(registry.Get(s.Hive, s.Path, s.Name), s.Value));

    public bool HasBackup(Tweak tweak)
    {
        var backup = Load();
        return tweak.Settings.Any(s => backup.ContainsKey(Key(s)));
    }

    public void Apply(Tweak tweak)
    {
        var backup = Load();
        foreach (var s in tweak.Settings)
            backup.TryAdd(Key(s), ToSaved(registry.Get(s.Hive, s.Path, s.Name)));
        // La copia se escribe en disco antes de cambiar nada.
        Save(backup);

        var done = new List<(RegSetting Setting, object? Before)>();
        try
        {
            foreach (var s in tweak.Settings)
            {
                var before = registry.Get(s.Hive, s.Path, s.Name);
                registry.Set(s.Hive, s.Path, s.Name, s.Value);
                done.Add((s, before));
            }
        }
        catch
        {
            foreach (var (s, before) in done) Write(s, before);
            throw;
        }
    }

    /// <summary>Vuelve al valor guardado o, si no lo cambió Axentra, al de fábrica.</summary>
    public void Revert(Tweak tweak)
    {
        var backup = Load();
        var originals = tweak.Settings.Select(s => backup.TryGetValue(Key(s), out var saved) ? FromSaved(saved) : s.WindowsDefault).ToList();
        // Si lo guardado ya era el ajuste activado, volver a ello no apagaría nada: se usa el valor de fábrica.
        if (tweak.Settings.Zip(originals).All(p => Equals(p.First.Value, p.Second))) originals = tweak.Settings.Select(s => s.WindowsDefault).ToList();
        foreach (var (s, original) in tweak.Settings.Zip(originals)) Write(s, original);
        foreach (var s in tweak.Settings) backup.Remove(Key(s));
        Save(backup);
    }

    private void Write(RegSetting s, object? value)
    {
        if (value is null) registry.Delete(s.Hive, s.Path, s.Name);
        else registry.Set(s.Hive, s.Path, s.Name, value);
    }

    private static Saved ToSaved(object? value) => value switch
    {
        null => new("none", null),
        int i => new("int", i.ToString()),
        string t => new("string", t),
        _ => throw new NotSupportedException("El valor actual tiene un formato inesperado y no se ha cambiado."),
    };

    private static object? FromSaved(Saved s) => s.Kind switch
    {
        "none" => null,
        "int" => int.Parse(s.Value!),
        "string" => s.Value,
        _ => throw new InvalidDataException($"Copia de seguridad no reconocida: {s.Kind}"),
    };

    // Si el archivo está dañado se deja fallar: seguir adelante perdería los valores originales.
    private Dictionary<string, Saved> Load() =>
        File.Exists(backupFile)
            ? JsonSerializer.Deserialize<Dictionary<string, Saved>>(File.ReadAllText(backupFile)) ?? []
            : [];

    private void Save(Dictionary<string, Saved> backup)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(backupFile)!);
        var temp = backupFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, backupFile, overwrite: true);
    }
}
