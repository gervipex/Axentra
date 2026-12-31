using System.Diagnostics;
using Axentra.Core;

namespace Axentra;

public static class Services
{
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Axentra");

    public static IRegistryStore Registry { get; } = new WindowsRegistryStore();
    public static ActivityLog Log { get; } = new(Path.Combine(DataFolder, "registro.txt"));
    public static TweakService Tweaks { get; } = new(Registry, Path.Combine(DataFolder, "valores-originales.json"));
    public static TweakRunner Runner { get; } = new(Registry, Tweaks, new WindowsTaskStore(), new WindowsServiceControl(),
        Path.Combine(DataFolder, "tareas-originales.json"), LiveSettings.Notify);
    private static readonly Lazy<Task<HardwareInfo>> HardwareReader = new(() => HardwareInfo.ReadAsync(Registry, Path.Combine(DataFolder, "equipo.json")));
    /// <summary>Piezas del PC. Se leen una vez, porque no cambian mientras está encendido.</summary>
    public static Task<HardwareInfo> Hardware => HardwareReader.Value;
    public static StartupService Startup { get; } = StartupService.ForThisPc(Registry);
    public static ProgramService Programs { get; } = new(Registry);

    public static string DockFile { get; } = Path.Combine(DataFolder, "dock.json");
    public static string RecentFile { get; } = Path.Combine(DataFolder, "recientes.json");
    public static string LauncherFile { get; } = Path.Combine(DataFolder, "lanzador.json");
    public static string ShortcutsFile { get; } = Path.Combine(DataFolder, "atajos.json");
    public static string MissionFile { get; } = Path.Combine(DataFolder, "mission.json");
    public static string SpotlightFile { get; } = Path.Combine(DataFolder, "spotlight.json");
    public static string KeysFile { get; } = Path.Combine(DataFolder, "teclado.json");
    public static string LoginFile { get; } = Path.Combine(DataFolder, "arranque.json");
    public static string ReviewFile { get; } = Path.Combine(DataFolder, "revisado.json");
    public static string RemindersFile { get; } = Path.Combine(DataFolder, "recordatorios.json");
    public static string BannersFile { get; } = Path.Combine(DataFolder, "carteles.json");
    public static string NoticesFile { get; } = Path.Combine(DataFolder, "avisos.json");
    public static string OldFramesFile { get; } = Path.Combine(DataFolder, "juegos.json");
    public static string CleanFile { get; } = Path.Combine(DataFolder, "limpieza.json");
    public static string CalmFile { get; } = Path.Combine(DataFolder, "calma.json");
    public static string DelayedFile { get; } = Path.Combine(DataFolder, "turnos.json");
    public static string SlowFile { get; } = Path.Combine(DataFolder, "lento.json");
    public static string ColorFile { get; } = Path.Combine(DataFolder, "color.json");
    public static string DisksFile { get; } = Path.Combine(DataFolder, "discos.json");
    public static string WidgetFile { get; } = Path.Combine(DataFolder, "fecha.json");
    /// <summary>La copia de la letra Anurati de este PC, si la tiene.</summary>
    public static string LogoFile { get; } = Path.Combine(DataFolder, "logo-barra");
    public static string LettersFile { get; } = Path.Combine(DataFolder, "letras", "anurati.otf");
    private static readonly string SettingsFile = Path.Combine(DataFolder, "ajustes.json");
    public static AppSettings Settings { get; } = AppSettings.Load(SettingsFile);

    public static string UseFile { get; } = Path.Combine(DataFolder, "uso.json");

    /// <summary>Abre una app y lo apunta para enseñar delante las que más se usan.</summary>
    public static void Open(LaunchItem item, bool asAdmin = false)
    {
        var (front, before) = (OpenWindows.Foreground, OpenWindows.List().Select(w => w.Handle).ToHashSet());
        Launcher.Open(item, asAdmin);
        _ = Task.Run(() => OpenWindows.RaiseNew(before, front));
        try { SharedFile.Change<AppUse>(UseFile, u => u.Add(item.Path, DateTime.UtcNow)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // contar no puede estorbar a abrir
    }

    /// <summary>Abre un archivo o una carpeta con su programa. No cuenta como app usada.</summary>
    public static void OpenFile(string path) => Task.Run(() =>
    {
        try
        {
            var (front, before) = (OpenWindows.Foreground, OpenWindows.List().Select(w => w.Handle).ToHashSet());
            Launcher.Open(Launcher.FromPath(path));
            OpenWindows.RaiseNew(before, front);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { Log.Write($"Error al abrir un archivo: {e.Message}"); }
    });

    /// <summary>La parte en segundo plano vuelve a leer lo que se ha cambiado desde la ventana.</summary>
    public static void ReloadLook()
    {
        var saved = AppSettings.Load(SettingsFile);
        (Settings.Glass, Settings.Theme, Settings.MacFont, Settings.Accent) = (saved.Glass, saved.Theme, saved.MacFont, saved.Accent);
    }

    /// <summary>Devuelve el motivo si no se han podido guardar.</summary>
    public static string? SaveSettings()
    {
        try { Settings.Save(SettingsFile); return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"No se han podido guardar los ajustes: {e.Message}"; }
    }

    /// <summary>Abre otra copia con permisos de administrador. Devuelve false si se cancela el aviso de Windows.</summary>
    public static bool RestartAsAdmin(string page = "inicio")
    {
        if (Resident.Show(page)) return true; // ya hay una con permiso
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--page {page}") { UseShellExecute = true, Verb = "runas" })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
