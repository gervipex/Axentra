namespace Axentra.Core;

/// <summary>Que una app se abra al iniciar Windows, como en su carpeta de Inicio. Al quitarla se apaga, no se borra.</summary>
public sealed class StartsWith(StartupService startup, string folder)
{
    public static StartsWith ForThisPc(IRegistryStore registry) => new(StartupService.ForThisPc(registry), Environment.GetFolderPath(Environment.SpecialFolder.Startup));

    /// <summary>Las líneas de inicio de esa app.</summary>
    public IReadOnlyList<StartupEntry> Of(LaunchItem item)
    {
        var target = Apps.TargetOf(item.Path);
        bool IsSame(StartupEntry entry) => entry.Source is StartupSource.UserFolder or StartupSource.CommonFolder
            ? entry.Name.Equals(FileOf(item), StringComparison.OrdinalIgnoreCase) || IsProgram(target) && Apps.TargetOf(entry.Command).Equals(target, StringComparison.OrdinalIgnoreCase)
            : IsProgram(target) && ProgramService.ParseCommand(entry.Command).File.Equals(target, StringComparison.OrdinalIgnoreCase);
        return startup.List().Where(IsSame).ToList();
    }

    private static bool IsProgram(string path) => path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    public bool Has(LaunchItem item) => Of(item).Any(e => e.Enabled);

    public void Set(LaunchItem item, bool starts)
    {
        var entries = Of(item);
        if (!starts) { foreach (var entry in entries.Where(e => e.Enabled)) startup.SetEnabled(entry, false); return; }
        if (entries.OrderBy(e => e.NeedsAdmin).FirstOrDefault() is { } old) { startup.SetEnabled(old, true); return; }
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, FileOf(item));
        if (item.Path.StartsWith(StoreApps.Prefix, StringComparison.OrdinalIgnoreCase)) ShellLink.Create(file, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{item.Path}\"");
        else if (Path.GetExtension(item.Path) is var end && !end.Equals(".exe", StringComparison.OrdinalIgnoreCase)) File.Copy(item.Path, file, overwrite: true);
        else ShellLink.Create(file, item.Path);
    }

    private static string FileOf(LaunchItem item)
    {
        var end = Path.GetExtension(item.Path);
        var name = string.Concat(item.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is ':' or '/' or '\\' or '?' or '*' or '"' or '<' or '>' or '|' ? '-' : c));
        return name + (end.Equals(".url", StringComparison.OrdinalIgnoreCase) ? ".url" : ".lnk");
    }
}
