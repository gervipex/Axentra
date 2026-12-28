namespace Axentra.Core;

/// <summary>Registro local de lo que Axentra cambia. No sale del equipo.</summary>
public sealed class ActivityLog(string file)
{
    private readonly Lock _lock = new();
    private const long Most = 1 << 20;
    private string? _last;
    private long _lastAt;
    public string FilePath => file;

    public void Write(string message)
    {
        try
        {
            lock (_lock)
            {
                // Un error que se repite varias veces por segundo se apunta una.
                const int soon = 10_000;
                if (message == _last && Environment.TickCount64 - _lastAt < soon) return;
                (_last, _lastAt) = (message, Environment.TickCount64);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (new FileInfo(file) is { Exists: true, Length: > Most }) Shorten();
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // el registro nunca debe frenar una acción
    }

    // Se queda la mitad más nueva.
    private void Shorten()
    {
        var lines = File.ReadAllLines(file);
        File.WriteAllLines(file, lines[(lines.Length / 2)..]);
    }
}
