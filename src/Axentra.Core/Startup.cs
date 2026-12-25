namespace Axentra.Core;

public enum StartupSource { UserRun, MachineRun, MachineRun32, UserFolder, CommonFolder }

public sealed record StartupEntry(string Name, string Command, StartupSource Source, bool Enabled)
{
    public bool NeedsAdmin => Source is not (StartupSource.UserRun or StartupSource.UserFolder);
}

/// <summary>Activa o desactiva programas de inicio igual que el Administrador de tareas, sin borrar nada.</summary>
public sealed class StartupService(IRegistryStore registry, string userFolder, string commonFolder)
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static StartupService ForThisPc(IRegistryStore registry) => new(registry,
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));

    public IReadOnlyList<StartupEntry> List()
    {
        var entries = new List<StartupEntry>();
        AddRun(entries, Hive.User, Run, StartupSource.UserRun);
        AddRun(entries, Hive.Machine, Run, StartupSource.MachineRun);
        AddRun(entries, Hive.Machine, Run32, StartupSource.MachineRun32);
        AddFolder(entries, userFolder, StartupSource.UserFolder);
        AddFolder(entries, commonFolder, StartupSource.CommonFolder);
        return entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public void SetEnabled(StartupEntry entry, bool enabled)
    {
        var (hive, path) = ApprovedKey(entry.Source);
        registry.Set(hive, path, entry.Name, Encode(enabled, DateTime.UtcNow));
    }

    // 12 bytes: estado en el primero (par = activado) y, al desactivar, la fecha en formato FILETIME.
    public static byte[] Encode(bool enabled, DateTime utcNow)
    {
        var data = new byte[12];
        data[0] = enabled ? (byte)2 : (byte)3;
        if (!enabled) BitConverter.GetBytes(utcNow.ToFileTimeUtc()).CopyTo(data, 4);
        return data;
    }

    public static bool IsEnabled(object? approved) =>
        approved is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;

    private static (Hive, string) ApprovedKey(StartupSource source) => source switch
    {
        StartupSource.UserRun => (Hive.User, Approved + "Run"),
        StartupSource.MachineRun => (Hive.Machine, Approved + "Run"),
        StartupSource.MachineRun32 => (Hive.Machine, Approved + "Run32"),
        StartupSource.UserFolder => (Hive.User, Approved + "StartupFolder"),
        _ => (Hive.Machine, Approved + "StartupFolder"),
    };

    private bool ReadEnabled(StartupSource source, string name)
    {
        var (hive, path) = ApprovedKey(source);
        return IsEnabled(registry.Get(hive, path, name));
    }

    private void AddRun(List<StartupEntry> entries, Hive hive, string path, StartupSource source)
    {
        foreach (var name in registry.ValueNames(hive, path))
        {
            if (name.Length == 0 || registry.Get(hive, path, name) is not string { Length: > 0 } command) continue;
            entries.Add(new(name, command, source, ReadEnabled(source, name)));
        }
    }

    private void AddFolder(List<StartupEntry> entries, string folder, StartupSource source)
    {
        if (folder.Length == 0 || !Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            entries.Add(new(name, file, source, ReadEnabled(source, name)));
        }
    }
}
