using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Axentra.Core;

public sealed record InstalledProgram(string Name, string Publisher, string Version, DateOnly? Installed, long? Bytes,
    string UninstallCommand, string InstallLocation, Hive Hive, string KeyPath, string Icon = "");

public sealed record ParsedCommand(string File, string Arguments);

public sealed partial class ProgramService(IRegistryStore registry)
{
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Uninstall32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public IReadOnlyList<InstalledProgram> List()
    {
        var programs = new List<InstalledProgram>();
        foreach (var (hive, root) in new[] { (Hive.Machine, Uninstall), (Hive.Machine, Uninstall32), (Hive.User, Uninstall) })
            foreach (var sub in registry.SubKeys(hive, root))
            {
                var path = $@"{root}\{sub}";
                string Text(string name) => (registry.Get(hive, path, name) as string)?.Trim() ?? "";
                var (name, command) = (Text("DisplayName"), Text("UninstallString"));
                if (name.Length == 0 || command.Length == 0) continue;
                // Componentes internos y parches: Windows tampoco los enseña en su lista.
                if (registry.Get(hive, path, "SystemComponent") is 1 || Text("ParentKeyName").Length > 0) continue;
                programs.Add(new(name, Text("Publisher"), Text("DisplayVersion"), ParseDate(Text("InstallDate")),
                    registry.Get(hive, path, "EstimatedSize") is int kb && kb > 0 ? kb * 1024L : null,
                    command, Text("InstallLocation").Trim('"'), hive, path, Text("DisplayIcon")));
            }
        return programs.DistinctBy(p => (p.Name, p.Version, p.UninstallCommand)).ToList();
    }

    public bool IsInstalled(InstalledProgram program) => registry.KeyExists(program.Hive, program.KeyPath);

    /// <summary>El programa instalado al que pertenece un acceso directo, o null si no se sabe: antes que ofrecer otro, no se ofrece ninguno.</summary>
    public static InstalledProgram? Owner(string name, LinkInfo link, IReadOnlyList<InstalledProgram> programs)
    {
        const string webApp = "--app-id=", steam = "steam://rungameid/";
        InstalledProgram? Named() => programs.FirstOrDefault(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        // Una página instalada como app se abre con el navegador, y no es el navegador lo que se quiere quitar.
        if (link.Arguments.IndexOf(webApp, StringComparison.OrdinalIgnoreCase) is >= 0 and var at)
        {
            var id = link.Arguments[(at + webApp.Length)..].Split(' ', '"')[0];
            return id.Length == 0 ? null : programs.FirstOrDefault(p => p.UninstallCommand.Contains(id, StringComparison.OrdinalIgnoreCase));
        }
        if (link.Target.StartsWith(steam, StringComparison.OrdinalIgnoreCase)) return programs.FirstOrDefault(p => p.KeyPath.EndsWith($@"\Steam App {link.Target[steam.Length..].Trim('/')}", StringComparison.OrdinalIgnoreCase)) ?? Named();
        if (Named() is { } same) return same;
        if (!link.Target.Contains('\\')) return null;
        bool Holds(string folder) => folder.Trim('"', ' ').TrimEnd('\\') is { Length: > 3 } clean && link.Target.StartsWith(clean + @"\", StringComparison.OrdinalIgnoreCase);
        // El icono de su ficha suele ser el propio programa.
        if (programs.FirstOrDefault(p => p.Icon.Trim('"').StartsWith(link.Target, StringComparison.OrdinalIgnoreCase)) is { } drawn) return drawn;
        if (programs.Where(p => Holds(p.InstallLocation)).MaxBy(p => p.InstallLocation.Length) is { } placed) return placed;
        // O su desinstalador está en su misma carpeta.
        return programs.FirstOrDefault(p => ParseCommand(p.UninstallCommand, _ => false).File is var file && file.LastIndexOf('\\') is > 3 and var end && Holds(file[..end]) && !file.Contains(@"\Windows\", StringComparison.OrdinalIgnoreCase) && !file.Contains(@"\Package Cache\", StringComparison.OrdinalIgnoreCase));
    }

    public static DateOnly? ParseDate(string text) =>
        DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>Separa el programa de sus argumentos, incluso si la ruta lleva espacios y no lleva comillas.</summary>
    public static ParsedCommand ParseCommand(string command, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        command = Environment.ExpandEnvironmentVariables(command.Trim());

        var msi = MsiPattern().Match(command);
        if (msi.Success) return new("msiexec.exe", "/X" + msi.Groups[1].Value); // muchos registran /I, que repara en vez de quitar

        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            if (end > 0) return new(command[1..end], command[(end + 1)..].Trim());
        }

        ParsedCommand? first = null;
        foreach (Match match in ExePattern().Matches(command))
        {
            var end = match.Index + match.Length;
            var candidate = new ParsedCommand(command[..end], command[end..].Trim());
            if (fileExists(candidate.File)) return candidate;
            first ??= candidate;
        }
        return first ?? new(command, "");
    }

    [GeneratedRegex(@"^""?(?:[^""]*\\)?msiexec(?:\.exe)?""?\s+/[ix]\s*(\{[0-9a-f-]{36}\})", RegexOptions.IgnoreCase)]
    private static partial Regex MsiPattern();
    [GeneratedRegex(@"\.exe(?=\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ExePattern();
}

/// <summary>Busca carpetas que deja un programa ya desinstalado. Solo propone; nunca borra.</summary>
public sealed partial class LeftoverFinder(IReadOnlyList<string> roots)
{
    private static readonly HashSet<string> Generic =
    [
        "microsoft", "windows", "windowsapps", "commonfiles", "packages", "temp", "programs", "google", "mozilla", "apple",
        "adobe", "intel", "nvidia", "amd", "hp", "dell", "lenovo", "asus", "packagecache", "microsoftshared", "internetexplorer",
        "setup", "update", "updater", "installer", "launcher", "system", "data", "users", "desktop", "documents", "startmenu", "axentra",
    ];

    public static LeftoverFinder ForThisPc()
    {
        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        return new(new[]
        {
            Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86),
            Folder(Environment.SpecialFolder.CommonApplicationData), Folder(Environment.SpecialFolder.ApplicationData),
            local, local.Length == 0 ? "" : Path.Combine(local, "Programs"),
        }.Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    public IReadOnlyList<string> Find(InstalledProgram removed, IEnumerable<InstalledProgram> stillInstalled)
    {
        var others = stillInstalled.ToList();
        var name = Normalize(removed.Name);
        var publisher = Normalize(removed.Publisher);
        var found = new List<string>();

        if (removed.InstallLocation.Length > 0 && IsInsideRoot(removed.InstallLocation)) found.Add(removed.InstallLocation);

        // Otra versión del mismo programa sigue instalada: sus carpetas no son restos.
        var usable = name.Length >= 3 && !Generic.Contains(name) && others.All(o => Normalize(o.Name) != name);
        if (usable)
            foreach (var root in roots)
                foreach (var folder in Children(root))
                {
                    var folderName = Normalize(folder.Name);
                    if (folderName == name) found.Add(folder.FullName);
                    else if (publisher.Length >= 2 && (folderName == publisher || publisher.StartsWith(folderName) && folderName.Length >= 4))
                        found.AddRange(Children(folder.FullName).Where(c => Normalize(c.Name) == name).Select(c => c.FullName));
                }

        return found.Select(Clean).Where(Directory.Exists)
            .Where(f => !others.Any(o => o.InstallLocation.Length > 0 && Overlaps(f, Clean(o.InstallLocation))))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"Mi App 2.1.0 (64-bit)" pasa a "miapp".</summary>
    public static string Normalize(string text)
    {
        text = ParenthesesPattern().Replace(text, " ");
        text = VersionPattern().Replace(text, " ");
        text = ArchPattern().Replace(text, " ");
        var result = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    private static string Clean(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool Overlaps(string a, string b) => IsSameOrInside(a, b) || IsSameOrInside(b, a);

    private static bool IsSameOrInside(string path, string parent) =>
        path.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // La ruta la escribe el instalador de cada programa, así que no se confía en ella a ciegas.
    private bool IsInsideRoot(string location)
    {
        if (!Path.IsPathFullyQualified(location)) return false;
        var path = Clean(location);
        if (Generic.Contains(Normalize(Path.GetFileName(path)))) return false;
        return roots.Any(r => IsSameOrInside(path, Clean(r)) && !path.Equals(Clean(r), StringComparison.OrdinalIgnoreCase))
            && !roots.Any(r => IsSameOrInside(Clean(r), path))
            && !path.Contains(Path.DirectorySeparatorChar + "WindowsApps", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<DirectoryInfo> Children(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    [GeneratedRegex(@"\([^)]*\)")] private static partial Regex ParenthesesPattern();
    [GeneratedRegex(@"\b(?:v|version\s*|versión\s*)?\d+(?:\.\d+)+\b", RegexOptions.IgnoreCase)] private static partial Regex VersionPattern();
    [GeneratedRegex(@"\b(?:x64|x86|64-bit|32-bit|64 bits|32 bits)\b", RegexOptions.IgnoreCase)] private static partial Regex ArchPattern();
}
