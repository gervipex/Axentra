using System.Text;
using System.Text.Json;

namespace Axentra.Core;

/// <summary>
/// Opciones en JSON que usan a la vez la ventana de Axentra y su parte en segundo plano, que es otro proceso.
/// Un archivo que no se puede leer nunca se cambia por uno con los valores normales: se espera, se usa la copia o se avisa.
/// </summary>
public static class SharedFile
{
    private const string CopyEnding = ".copia", DamagedEnding = ".dañado";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Si no hay nada guardado, o no se puede leer, se usan los valores normales.</summary>
    public static T Load<T>(string file) where T : class, new()
    {
        try { return Read<T>(file) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>Lee, cambia y guarda de una vez, para no pisar lo que haya escrito el otro proceso.</summary>
    public static T Change<T>(string file, Action<T> change) where T : class, new()
    {
        using var turn = Enter();
        try
        {
            T settings;
            try { settings = Read<T>(file) ?? new(); }
            catch (JsonException)
            {
                // Ni el archivo ni su copia sirven: se aparta, por si se puede recuperar algo a mano.
                File.Move(file, file + DamagedEnding, overwrite: true);
                settings = new();
            }
            change(settings);
            Write(file, JsonSerializer.Serialize(settings, Options));
            return settings;
        }
        finally { turn.ReleaseMutex(); }
    }

    /// <summary>
    /// Lo guardado, o lo de la copia si el archivo falta o está dañado; null si nunca se ha guardado nada.
    /// Falla si otro programa lo tiene ocupado o si tampoco sirve la copia.
    /// </summary>
    public static T? Read<T>(string file) where T : class
    {
        try { if (Parse<T>(file) is { } saved) return saved; }
        catch (JsonException)
        {
            try { if (Parse<T>(file + CopyEnding) is { } older) return older; } catch (JsonException) { }
            throw;
        }
        return Parse<T>(file + CopyEnding);
    }

    private static T? Parse<T>(string file) where T : class =>
        Patiently(() => File.Exists(file) ? File.ReadAllText(file) : null) is { } text
            ? JsonSerializer.Deserialize<T>(text) ?? throw new JsonException("El archivo está vacío.") : null;

    /// <summary>Guarda sin dejar nunca el archivo a medias, y conserva lo que había como copia.</summary>
    public static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var stream = new FileStream(file + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true); // si se va la luz, no queda un archivo lleno de ceros
        }
        if (IsHealthy(file))
            try { File.Copy(file, file + CopyEnding, overwrite: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // la copia anterior también vale
        Patiently<object?>(() => { File.Move(file + ".tmp", file, overwrite: true); return null; });
    }

    private static bool IsHealthy(string file)
    {
        try { using var saved = JsonDocument.Parse(File.ReadAllText(file)); return saved.RootElement.ValueKind != JsonValueKind.Null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    // El antivirus y las copias de seguridad ocupan un archivo unos instantes justo después de cambiarlo.
    private static TResult Patiently<TResult>(Func<TResult> action)
    {
        for (var i = 0; ; i++)
            try { return action(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 15) { Thread.Sleep(40); }
    }

    private static Mutex Enter()
    {
        for (var i = 0; ; i++)
            try
            {
                var turn = new Mutex(false, "Axentra.Dock.Ajustes");
                try
                {
                    if (turn.WaitOne(3000)) return turn;
                }
                catch (AbandonedMutexException) { return turn; } // el otro proceso se cerró a medias; el turno ya es nuestro
                turn.Dispose();
                throw new IOException("Los ajustes están ocupados. Vuelve a intentarlo.");
            }
            catch (UnauthorizedAccessException) when (i < 50) { Thread.Sleep(40); } // lo tiene la ventana abierta como administrador
    }
}
