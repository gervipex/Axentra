using System.Diagnostics;

namespace Axentra.Core;

/// <summary>Hasta la 0.8.13 Axentra enseñaba los FPS en los juegos. Aquí solo queda deshacer lo que cambió en Windows para poder leerlos.</summary>
public sealed class OldFrames
{
    private const string Group = "S-1-5-32-559"; // Usuarios del registro de rendimiento

    /// <summary>Axentra metió a esta persona en el grupo de Windows que deja leerlos.</summary>
    public bool HasPermission { get; set; }

    /// <summary>Saca a la persona del grupo y borra las opciones. Sin permisos de administrador espera a que Axentra los tenga. Devuelve true si ya no queda nada.</summary>
    public static bool Clean(string file)
    {
        if (SharedFile.Load<OldFrames>(file).HasPermission && (!Shell.IsAdmin || !Leave())) return false;
        foreach (var gone in Directory.GetFiles(Path.GetDirectoryName(file)!, Path.GetFileName(file) + "*")) File.Delete(gone);
        return true;
    }

    private static bool Leave()
    {
        var user = $@"{Environment.UserDomainName}\{Environment.UserName}".Replace("'", "''");
        var command = $"try {{ Remove-LocalGroupMember -SID {Group} -Member '{user}' -ErrorAction Stop }} catch {{ if ($_.FullyQualifiedErrorId -notlike 'MemberNotFound*') {{ exit 1 }} }}; exit 0";
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoProfile -NonInteractive -EncodedCommand {Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command))}") { CreateNoWindow = true, UseShellExecute = false });
        return process is not null && process.WaitForExit(30000) && process.ExitCode == 0;
    }
}
