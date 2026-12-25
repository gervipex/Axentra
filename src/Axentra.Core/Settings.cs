using System.Text.Json;

namespace Axentra.Core;

public sealed class AppSettings
{
    public string Theme { get; set; } = "sistema";
    public bool CheckUpdatesOnStart { get; set; } = true;
    /// <summary>Fondo translúcido en las ventanas de Axentra.</summary>
    public bool Glass { get; set; } = true;
    public List<string> Pinned { get; set; } = [];

    /// <summary>Si el archivo no existe o está dañado se usan los valores normales.</summary>
    public static AppSettings Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(file + ".tmp", file, overwrite: true);
    }
}
