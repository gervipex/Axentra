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
    public static StartupService Startup { get; } = StartupService.ForThisPc(Registry);
    public static ProgramService Programs { get; } = new(Registry);

    private static readonly string SettingsFile = Path.Combine(DataFolder, "ajustes.json");
    public static AppSettings Settings { get; } = AppSettings.Load(SettingsFile);

    /// <summary>Devuelve el motivo si no se han podido guardar.</summary>
    public static string? SaveSettings()
    {
        try { Settings.Save(SettingsFile); return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"No se han podido guardar los ajustes: {e.Message}"; }
    }

    /// <summary>Abre otra copia con permisos de administrador. Devuelve false si se cancela el aviso de Windows.</summary>
    public static bool RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
