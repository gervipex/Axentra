using System.Text.Json;

namespace Axentra.Core;

/// <summary>Opciones en JSON que usan a la vez la ventana de Axentra y su parte en segundo plano, que es otro proceso.</summary>
public static class SharedFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Si el archivo no existe o está dañado se usan los valores normales.</summary>
    public static T Load<T>(string file) where T : new()
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>Lee, cambia y guarda de una vez, para no pisar lo que haya escrito el otro proceso.</summary>
    public static T Change<T>(string file, Action<T> change) where T : new()
    {
        using var turn = new Mutex(false, "Axentra.Dock.Ajustes");
        try { turn.WaitOne(3000); } catch (AbandonedMutexException) { }
        try
        {
            var settings = Load<T>(file);
            change(settings);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(settings, Options));
            File.Move(file + ".tmp", file, overwrite: true);
            return settings;
        }
        finally { turn.ReleaseMutex(); }
    }
}
