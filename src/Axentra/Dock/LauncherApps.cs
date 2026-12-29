using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Las apps que hay y las que salen en el lanzador con el filtro puesto. Lo usan el lanzador y la página de Axentra, para que enseñen lo mismo.</summary>
public sealed class LauncherApps
{
    private readonly AppRanking _ranking = new(Services.Registry, SharedFile.Load<AppUse>(Services.UseFile), DateTime.UtcNow);
    public IReadOnlyList<LaunchItem> All { get; } = Launcher.AllApps(SharedFile.Load<LauncherSettings>(Services.LauncherFile).Added);

    /// <summary>Tarda: lee todos los accesos directos.</summary>
    public LauncherApps() { }

    /// <summary>Las del filtro guardado, sin quitar las ocultas con el botón derecho.</summary>
    public IReadOnlyList<LaunchItem> Select()
    {
        var settings = SharedFile.Load<LauncherSettings>(Services.LauncherFile);
        var favorites = Services.Settings.Pinned.Select(AppUse.KeyOf).ToHashSet();
        var added = settings.Added.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inDock = (DockSettings.Load(Services.DockFile).Pinned ?? []).Select(AppUse.KeyOf).ToHashSet();
        return LauncherSettings.Select(settings.Mode, All, settings.Chosen, _ranking.Of, i => favorites.Contains(AppUse.KeyOf(i.Path)) || added.Contains(i.Path), i => inDock.Contains(AppUse.KeyOf(i.Path)));
    }

    /// <summary>Las que se ven al abrirlo, por nombre.</summary>
    public IReadOnlyList<LaunchItem> Shown()
    {
        var hidden = SharedFile.Load<LauncherSettings>(Services.LauncherFile).Hidden.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Select().Where(i => !hidden.Contains(i.Path)).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
