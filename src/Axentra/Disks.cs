using Axentra.Core;

namespace Axentra;

/// <summary>Pregunta a los discos cómo están y lo apunta. La parte en segundo plano lo hace una vez por semana, y solo dice algo si alguno ha empeorado.</summary>
public static class Disks
{
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    public static async Task<(IReadOnlyList<DiskHealth> Now, IReadOnlyList<DiskHealth> Worse)> LookAsync()
    {
        var now = await DiskHealth.ReadAsync();
        IReadOnlyList<DiskHealth> worse = [];
        SharedFile.Change<DiskNotes>(Services.DisksFile, n => { worse = n.Note(now, DateTime.UtcNow); n.IsFull = Shell.IsAdmin; });
        foreach (var disk in worse) Services.Log.Write($"{disk.Title}: {disk.StateText}");
        return (now, worse);
    }

    /// <summary>El aviso si alguno ha empeorado; null si todo sigue igual o aún no toca mirar.</summary>
    public static async Task<Notice?> CheckAsync()
    {
        if (DateTime.UtcNow - SharedFile.Load<DiskNotes>(Services.DisksFile).Read is var ago && ago >= TimeSpan.Zero && ago < Week) return null;
        return (await LookAsync()).Worse is [var disk, ..] ? new Notice(Notice.Own, "", "Axentra", $"{disk.Title}: {disk.StateText.ToLowerInvariant()}", disk.Advice ?? "Míralo en Rendimiento.", DateTime.Now, "", "", "", false) : null;
    }
}
