namespace Axentra.Core;

/// <summary>Registro local de lo que Axentra cambia. No sale del equipo.</summary>
public sealed class ActivityLog(string file)
{
    private readonly Lock _lock = new();
    public string FilePath => file;

    public void Write(string message)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // el registro nunca debe frenar una acción
    }
}
