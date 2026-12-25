using System.Diagnostics;

namespace Axentra.Core;

/// <param name="MinAge">Solo se borran archivos sin modificar desde hace este tiempo.</param>
/// <param name="BlockedBy">Procesos que deben estar cerrados.</param>
/// <param name="Service">Servicio de Windows que hay que parar mientras se limpia.</param>
public sealed record CleanTarget(string Id, string Title, string Description, Func<IEnumerable<string>> Folders,
    TimeSpan MinAge, bool NeedsAdmin = false, bool SelectedByDefault = true,
    string FilePattern = "*", bool Recursive = true, string[]? BlockedBy = null, string? Service = null,
    bool IsRecycleBin = false, string Group = "Sistema");

public sealed record CleanResult(long Bytes, int Files, int Skipped);

public static class Cleaner
{
    public static CleanResult Scan(CleanTarget target, CancellationToken token = default)
    {
        if (target.IsRecycleBin)
        {
            var (size, count) = RecycleBin.Query();
            return new(size, (int)Math.Min(count, int.MaxValue), 0);
        }
        long bytes = 0;
        var files = 0;
        foreach (var file in Candidates(target, token))
        {
            try { bytes += file.Length; files++; }
            catch (IOException) { }
        }
        return new(bytes, files, 0);
    }

    public static CleanResult Clean(CleanTarget target, CancellationToken token = default)
    {
        if (target.IsRecycleBin)
        {
            var before = Scan(target, token);
            RecycleBin.Empty();
            var after = Scan(target, token);
            return new(before.Bytes - after.Bytes, before.Files - after.Files, after.Files);
        }

        long bytes = 0;
        int files = 0, skipped = 0;
        foreach (var file in Candidates(target, token).ToList())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var length = file.Length;
                if (file.IsReadOnly) file.IsReadOnly = false;
                file.Delete();
                bytes += length;
                files++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
        }
        if (target.Recursive)
            foreach (var root in Roots(target)) RemoveEmptyFolders(root, DateTime.UtcNow - target.MinAge, token);
        return new(bytes, files, skipped);
    }

    public static string? RunningBlocker(CleanTarget target) =>
        target.BlockedBy?.FirstOrDefault(name =>
        {
            var found = Process.GetProcessesByName(name);
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        });

    private static IEnumerable<DirectoryInfo> Roots(CleanTarget target) =>
        target.Folders().Where(f => f.Length > 0).Select(f => new DirectoryInfo(f)).Where(d => d.Exists && !IsLink(d));

    private static IEnumerable<FileInfo> Candidates(CleanTarget target, CancellationToken token)
    {
        var limit = DateTime.UtcNow - target.MinAge;
        foreach (var root in Roots(target))
            foreach (var file in Walk(root, target.FilePattern, target.Recursive, token))
                if (file.LastWriteTimeUtc <= limit && file.CreationTimeUtc <= limit) yield return file;
    }

    // Nunca se siguen enlaces ni uniones: apuntan a carpetas fuera de la zona que se limpia.
    private static IEnumerable<FileInfo> Walk(DirectoryInfo root, string pattern, bool recursive, CancellationToken token)
    {
        var pending = new Stack<DirectoryInfo>([root]);
        while (pending.TryPop(out var folder))
        {
            token.ThrowIfCancellationRequested();
            FileInfo[] files;
            DirectoryInfo[] folders;
            try
            {
                files = folder.GetFiles(pattern);
                folders = recursive ? folder.GetDirectories() : [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files) if (!IsLink(file)) yield return file;
            foreach (var child in folders) if (!IsLink(child) && !IsProtected(child)) pending.Push(child);
        }
    }

    private static void RemoveEmptyFolders(DirectoryInfo folder, DateTime limit, CancellationToken token)
    {
        DirectoryInfo[] children;
        try { children = folder.GetDirectories(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var child in children)
        {
            token.ThrowIfCancellationRequested();
            if (IsLink(child) || IsProtected(child)) continue;
            RemoveEmptyFolders(child, limit, token);
            try
            {
                if (child.CreationTimeUtc <= limit && !child.EnumerateFileSystemInfos().Any()) child.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsLink(FileSystemInfo info) => (info.Attributes & FileAttributes.ReparsePoint) != 0;

    // Las apps .NET de un solo archivo (Axentra incluida) guardan ahí sus componentes mientras funcionan.
    // Outlook clásico guarda en Content.Outlook los adjuntos que se están editando.
    private static bool IsProtected(DirectoryInfo folder) =>
        folder.Name.Equals(".net", StringComparison.OrdinalIgnoreCase) || folder.Name.Equals("Content.Outlook", StringComparison.OrdinalIgnoreCase);
}

public static class CleanCatalog
{
    private static string Folder(Environment.SpecialFolder folder, string child)
    {
        var root = Environment.GetFolderPath(folder);
        return root.Length == 0 ? "" : Path.Combine(root, child);
    }
    private static string Local(string child) => Folder(Environment.SpecialFolder.LocalApplicationData, child);
    private static string Windows(string child) => Folder(Environment.SpecialFolder.Windows, child);

    private static IEnumerable<string> ProfileCaches(string root, params string[] caches)
    {
        if (root.Length == 0 || !Directory.Exists(root)) return [];
        return Directory.GetDirectories(root).SelectMany(p => caches.Select(c => Path.Combine(p, c))).Where(Directory.Exists);
    }

    private static readonly string[] ChromiumCaches = ["Cache", "Code Cache", "GPUCache"];

    public static IReadOnlyList<CleanTarget> All { get; } =
    [
        new("temp", "Archivos temporales", "Restos que dejan los programas. Se respetan los de las últimas 24 horas.",
            () => [Local("Temp")], TimeSpan.FromDays(1)),
        new("crash", "Informes de errores", "Volcados e informes que se guardan cuando un programa falla.",
            () => [Local("CrashDumps"), Local(@"Microsoft\Windows\WER")], TimeSpan.FromDays(1)),
        new("chrome", "Caché de Google Chrome", "No borra contraseñas, historial ni sesiones.",
            () => ProfileCaches(Local(@"Google\Chrome\User Data"), ChromiumCaches), TimeSpan.Zero, BlockedBy: ["chrome"], Group: "Navegadores"),
        new("edge", "Caché de Microsoft Edge", "No borra contraseñas, historial ni sesiones.",
            () => ProfileCaches(Local(@"Microsoft\Edge\User Data"), ChromiumCaches), TimeSpan.Zero, BlockedBy: ["msedge"], Group: "Navegadores"),
        new("firefox", "Caché de Firefox", "No borra contraseñas, historial ni sesiones.",
            () => ProfileCaches(Local(@"Mozilla\Firefox\Profiles"), "cache2"), TimeSpan.Zero, BlockedBy: ["firefox"], Group: "Navegadores"),
        new("thumbs", "Miniaturas", "Windows las vuelve a crear cuando abres una carpeta con fotos o vídeos.",
            () => [Local(@"Microsoft\Windows\Explorer")], TimeSpan.Zero, SelectedByDefault: false,
            FilePattern: "thumbcache_*.db", Recursive: false),
        new("win-temp", "Temporales de Windows", "Archivos temporales del sistema con más de 24 horas.",
            () => [Windows("Temp")], TimeSpan.FromDays(1), NeedsAdmin: true),
        new("wu", "Descargas de Windows Update", "Instaladores de actualizaciones. Si hace falta alguno, Windows lo vuelve a descargar.",
            () => [Windows(@"SoftwareDistribution\Download")], TimeSpan.FromDays(1), NeedsAdmin: true,
            SelectedByDefault: false, Service: "wuauserv"),
        new("delivery", "Caché de optimización de distribución", "Copias de actualizaciones que Windows guarda para compartir con otros equipos.",
            () => [Windows(@"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")],
            TimeSpan.Zero, NeedsAdmin: true, Service: "DoSvc"),
        new("inet", "Caché web de Windows", "Restos de páginas que guardan Windows y Office. Se respetan los de las últimas 24 horas.",
            () => [Local(@"Microsoft\Windows\INetCache")], TimeSpan.FromDays(1)),
        new("bin", "Papelera de reciclaje", "Borra para siempre lo que hay en la papelera.",
            () => [], TimeSpan.Zero, SelectedByDefault: false, IsRecycleBin: true),
    ];
}
