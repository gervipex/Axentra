using Axentra.Core;
using Axentra.Dock;

namespace Axentra;

/// <summary>Lo que Axentra hace cuando se ha puesto con el instalador (instalador.iss).</summary>
public static class Installation
{
    public const string UninstallArgument = "--desinstalar";
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Axentra_is1";

    /// <summary>Al actualizarse sola, la versión que enseña Windows en «Aplicaciones instaladas» se quedaría vieja.</summary>
    public static void RefreshVersion()
    {
        if (Services.Registry.Get(Hive.User, Key, "InstallLocation") is not string folder ||
            !Path.TrimEndingDirectorySeparator(folder).Equals(Path.GetDirectoryName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase)) return;
        var version = typeof(Installation).Assembly.GetName().Version!.ToString(3);
        if (Services.Registry.Get(Hive.User, Key, "DisplayVersion") as string == version) return;
        Services.Registry.Set(Hive.User, Key, "DisplayVersion", version);
    }

    /// <summary>Quita el dock y devuelve la barra de Windows antes de que se borre el programa.</summary>
    public static async void PrepareUninstall(Action done)
    {
        try
        {
            await DockControl.StopAsync();
            DockSettings.Change(Services.DockFile, s => s.Enabled = false);
            DockControl.OpensWithWindows = false;
        }
        catch (Exception e) { Services.Log.Write($"Error al preparar la desinstalación: {e.Message}"); }
        done();
    }
}
