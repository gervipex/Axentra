namespace Axentra.Core;

/// <summary>
/// Reconoce si hay un juego abierto, para apartarse de él: los antitrampas miran con malos ojos a los programas que escuchan el teclado,
/// fotografían su ventana o abren su proceso. Aquí solo se mira qué ventana hay delante y dónde está su archivo.
/// </summary>
public static class Games
{
    // Donde las tiendas guardan los juegos.
    private static readonly string[] Folders = [@"\steamapps\common\", @"\Epic Games\", @"\EA Games\", @"\Origin Games\", @"\Riot Games\", @"\XboxGames\", @"\Ubisoft Game Launcher\games\", @"\GOG Galaxy\Games\", @"\GOG Games\"];
    // Están en las mismas carpetas y no son juegos.
    private static readonly string[] Others = [@"\Epic Games\Launcher\", @"\Epic Games\Epic Online Services\", @"\Riot Games\Riot Client\", @"\steamapps\common\wallpaper_engine\"];
    private static readonly string[] Guards = ["anticheat", "anti-cheat", "BEService", "BattlEye", "vgc", "vgtray"];

    // Lo que se suele poner a pantalla completa sin ser un juego.
    private static readonly HashSet<string> Known = new(
        ["chrome", "msedge", "msedgewebview2", "firefox", "brave", "opera", "opera_gx", "vivaldi", "vlc", "mpc-hc", "mpc-hc64", "mpc-be64", "mpv", "PotPlayerMini64", "wmplayer", "Microsoft.Media.Player", "Video.UI",
         "Spotify", "Stremio", "Photos", "Microsoft.Photos", "POWERPNT", "WINWORD", "EXCEL", "Acrobat", "AcroRd32", "mstsc", "msrdc", "AnyDesk", "TeamViewer", "parsecd", "vmware", "VirtualBoxVM", "vmconnect", "Zoom", "Teams", "ms-teams",
         "Discord", "WhatsApp", "obs64", "Code", "devenv", "powershell", "pwsh", "WindowsTerminal", "conhost", "OpenConsole", "cmd", "notepad", "Taskmgr", "explorer", "ApplicationFrameHost", "ShellExperienceHost", "StartMenuExperienceHost",
         "SearchHost", "TextInputHost", "LockApp", "LogonUI", "SnippingTool", "ScreenClippingHost", "Rainmeter", "wallpaper32", "wallpaper64", "Lively", "steam", "steamwebhelper", "EpicGamesLauncher", "EADesktop", "Playnite.FullscreenApp", "Axentra"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>El archivo está en la carpeta de juegos de una tienda.</summary>
    public static bool IsInLibrary(string path) =>
        Folders.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase)) && !Others.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase));

    /// <summary>El nombre es de un antitrampas.</summary>
    public static bool IsGuard(string name) => Guards.Any(g => name.StartsWith(g, StringComparison.OrdinalIgnoreCase) || g.Length > 6 && name.Contains(g, StringComparison.OrdinalIgnoreCase));

    /// <param name="path">null si Windows no deja verla, como hacen algunos antitrampas.</param>
    /// <param name="fillsScreen">Ocupa una pantalla entera, sin marco.</param>
    public static bool IsGame(string? path, bool fillsScreen)
    {
        if (path is null) return fillsScreen;
        if (IsInLibrary(path)) return true;
        return fillsScreen && !path.EndsWith(".scr", StringComparison.OrdinalIgnoreCase) && !Known.Contains(NameOf(path));
    }

    // Las rutas son de Windows también cuando las pruebas se pasan en otro sistema.
    private static string NameOf(string path)
    {
        var name = path[(path.LastIndexOf('\\') + 1)..];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    private static bool FillsScreen(nint window) => Monitor.All().Any(m => OpenWindows.CoversScreen(window, m.Area));

    public static bool IsGame(nint window) =>
        window != 0 && OpenWindows.ProcessOf(window) is var id && id != 0 && id != Environment.ProcessId && !OpenWindows.IsDesktop(window) && IsGame(ProcessService.PathOf(id), FillsScreen(window));

    /// <summary>Recuerda el juego mientras siga a la vista, aunque se esté usando otra pantalla.</summary>
    public sealed class Watch
    {
        private nint _game, _seen;
        private int _process;
        private bool _isInLibrary;
        private ScreenRect? _area;

        /// <summary>Se pregunta cada poco: solo se mira a fondo una ventana si es otra o ha cambiado de tamaño, y al juego ya no se le vuelve a preguntar.</summary>
        public bool IsPlaying()
        {
            if (_game != 0)
            {
                if (OpenWindows.IsOnScreen(_game) && OpenWindows.ProcessOf(_game) == _process && (_isInLibrary || FillsScreen(_game))) return true;
                (_game, _seen) = (0, 0);
            }
            var front = OpenWindows.Foreground;
            var area = OpenWindows.AreaOf(front);
            if (front == _seen && Nullable.Equals(area, _area)) return false;
            (_seen, _area) = (front, area);
            if (!IsGame(front)) return false;
            (_game, _process) = (front, OpenWindows.ProcessOf(front));
            _isInLibrary = ProcessService.PathOf(_process) is { } path && IsInLibrary(path);
            return true;
        }
    }
}
