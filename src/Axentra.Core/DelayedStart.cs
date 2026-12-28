using System.ComponentModel;
using System.Diagnostics;

namespace Axentra.Core;

/// <summary>Programas de inicio que esperan un poco. En la lista de Windows están apagados y los abre Axentra.</summary>
public sealed class DelayedStart
{
    /// <summary>Lo que esperan todos, y lo que pasa entre uno y otro para que no vuelvan a juntarse.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(2), Gap = TimeSpan.FromSeconds(8);
    public List<string> Waiting { get; set; } = [];

    public static string KeyOf(StartupEntry entry) => $"{entry.Source}|{entry.Name}";
    public bool Has(StartupEntry entry) => Waiting.Contains(KeyOf(entry), StringComparer.OrdinalIgnoreCase);

    /// <summary>Los que toca abrir: siguen en la lista de Windows y nadie los ha vuelto a encender allí.</summary>
    public IReadOnlyList<StartupEntry> Due(IEnumerable<StartupEntry> entries) => entries.Where(e => !e.Enabled && Has(e)).ToList();

    /// <summary>Hace esperar a un programa, o lo devuelve a Windows tal como estaba.</summary>
    public static void Set(string file, StartupService startup, StartupEntry entry, bool waits)
    {
        // Primero se apunta y después se apaga: si algo falla a medias, el programa se abre de todas formas.
        if (waits)
        {
            SharedFile.Change<DelayedStart>(file, d => { if (!d.Has(entry)) d.Waiting.Add(KeyOf(entry)); });
            startup.SetEnabled(entry, false);
        }
        else
        {
            startup.SetEnabled(entry, true);
            Forget(file, entry);
        }
    }

    public static void Forget(string file, StartupEntry entry) =>
        SharedFile.Change<DelayedStart>(file, d => d.Waiting.RemoveAll(k => k.Equals(KeyOf(entry), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Al desinstalar, o si Axentra deja de abrirse con Windows, todos vuelven a abrirse solos como antes. Devuelve los que no se han podido devolver.</summary>
    public static IReadOnlyList<StartupEntry> GiveBack(string file, StartupService startup)
    {
        var left = new List<StartupEntry>();
        foreach (var entry in SharedFile.Load<DelayedStart>(file).Due(startup.List()))
            try { Set(file, startup, entry, false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { left.Add(entry); }
        return left;
    }

    /// <summary>Lo abre como lo haría Windows. false si no se ha podido.</summary>
    public static bool Open(StartupEntry entry)
    {
        var isFile = entry.Source is StartupSource.UserFolder or StartupSource.CommonFolder;
        var command = isFile ? new ParsedCommand(entry.Command, "") : ProgramService.ParseCommand(entry.Command);
        // Puede que ya se haya abierto a mano mientras tanto.
        var program = isFile && entry.Command.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShellLink.Resolve(entry.Command) : command.File;
        // Los de Windows, como cmd, abren muchas cosas: que haya uno abierto no dice nada.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\";
        if (program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !program.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && ProcessService.Paths().Any(p => p.Path.Equals(program, StringComparison.OrdinalIgnoreCase))) return true;
        try
        {
            Process.Start(new ProcessStartInfo(command.File, command.Arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(command.File) ?? "" })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException) { return false; }
    }
}
