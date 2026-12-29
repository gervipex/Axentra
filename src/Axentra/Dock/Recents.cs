using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Los programas usados hace poco, para todos los docks. Se leen una vez y solo se guardan si cambian.</summary>
public static class Recents
{
    private static IReadOnlyList<RecentApp>? _known;

    private static IReadOnlyList<RecentApp> Known => _known ??= [.. SharedFile.Load<RecentApps>(Services.RecentFile).Items.Where(IsThere)];

    // Los de la tienda no son un archivo.
    private static bool IsThere(RecentApp app) => app.Store is not null ? Directory.Exists(app.Store) : app.Path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal) || File.Exists(app.Path);

    public static IReadOnlyList<RecentApp> Note(IReadOnlyList<RecentApp> open, IReadOnlySet<string> pinned) => Keep(RecentApps.Note(Known, open, pinned));

    public static void Forget(string key) => Keep([.. Known.Where(a => !a.Key.Equals(key, StringComparison.OrdinalIgnoreCase))]);

    private static IReadOnlyList<RecentApp> Keep(IReadOnlyList<RecentApp> next)
    {
        if (ReferenceEquals(next, _known)) return next;
        _known = next;
        _ = Task.Run(() =>
        {
            try { SharedFile.Change<RecentApps>(Services.RecentFile, s => s.Items = [.. next]); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Write($"No se han podido guardar las apps recientes: {e.Message}"); }
        });
        return next;
    }
}
