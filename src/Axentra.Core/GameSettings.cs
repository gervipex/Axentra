namespace Axentra.Core;

/// <summary>Los números que salen encima del juego.</summary>
public sealed class GameSettings
{
    public const int Designs = 4;

    public bool Enabled { get; set; }
    /// <summary>1, solo los FPS; 2, texto; 3, línea; 4, número grande con gráfica.</summary>
    public int Design { get; set; } = 2;
    /// <summary>Sitio en la pantalla, de 0 a 8: por filas, de arriba a la izquierda a abajo a la derecha.</summary>
    public int Place { get; set; }
    /// <summary>Tamaño en tanto por ciento.</summary>
    public int Size { get; set; } = 100;
    /// <summary>También sale en juegos que no ocupan toda la pantalla.</summary>
    public bool InWindows { get; set; }

    /// <summary>Ya se dio el permiso de Windows, que vale desde la siguiente entrada.</summary>
    public bool HasPermission { get; set; }

    public static GameSettings Load(string file) => SharedFile.Load<GameSettings>(file);

    // Los navegadores y los reproductores también dibujan a pantalla completa y no son juegos.
    private static readonly string[] NotGames =
        ["axentra", "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "vlc", "mpc-hc64", "mpv", "wmplayer", "explorer", "applicationframehost", "searchhost", "startmenuexperiencehost",
         "shellexperiencehost", "lockapp", "dwm", "netflix", "spotify", "teams", "ms-teams", "discord", "slack", "code", "devenv", "windowsterminal", "powerpnt", "obs64", "whatsapp", "claude", "photos", "video.ui", "microsoft.media.player"];

    public static bool IsGame(string? path) => path is not null && !NotGames.Contains(FileNameOf(path), StringComparer.OrdinalIgnoreCase);

    private static string FileNameOf(string path) => Path.GetFileNameWithoutExtension(path.Replace('\\', Path.DirectorySeparatorChar));

    /// <summary>Esquina superior izquierda de los números dentro de la zona del juego.</summary>
    public static (double X, double Y) Corner(int place, double width, double height, double boxWidth, double boxHeight, double margin)
    {
        static double At(int step, double all, double box, double margin) => step switch { 0 => margin, 1 => (all - box) / 2, _ => all - box - margin };
        place = Math.Clamp(place, 0, 8);
        return (At(place % 3, width, boxWidth, margin), At(place / 3, height, boxHeight, margin));
    }
}

/// <summary>Cuenta los fotogramas de un programa a partir del momento en que dibujó cada uno.</summary>
public sealed class FrameMeter
{
    private const int Kept = 1024;
    private readonly Queue<double> _times = new();
    private readonly Lock _gate = new();

    /// <param name="milliseconds">Momento del fotograma.</param>
    public void Add(double milliseconds)
    {
        lock (_gate)
        {
            _times.Enqueue(milliseconds);
            while (_times.Count > Kept) _times.Dequeue();
        }
    }

    public void Clear() { lock (_gate) _times.Clear(); }

    /// <summary>FPS y tiempo por fotograma del último segundo, y los últimos tiempos para la gráfica. null si no hay bastante.</summary>
    public FrameReading? Read()
    {
        double[] times;
        lock (_gate) times = [.. _times.Order()];
        if (times.Length < 3) return null;
        var recent = times.SkipWhile(t => t < times[^1] - 1000).ToArray();
        if (recent.Length < 3) return null;
        var average = (recent[^1] - recent[0]) / (recent.Length - 1);
        if (average <= 0) return null;
        const int shown = 90;
        var steps = times.Skip(Math.Max(0, times.Length - shown - 1)).ToArray();
        return new((int)Math.Round(1000 / average), average, steps.Zip(steps.Skip(1), (a, b) => b - a).ToArray(), times[^1]);
    }
}

public sealed record FrameReading(int Fps, double Milliseconds, IReadOnlyList<double> History, double Last);
