using Axentra.Core;

namespace Axentra;

public static class RestorePoints
{
    /// <summary>Devuelve el texto que hay que enseñar.</summary>
    public static async Task<string> CreateAsync()
    {
        if (!Shell.IsAdmin) return "Reinicia Axentra con permisos para crear un punto de restauración.";
        // Windows no crea más de un punto cada 24 horas y no avisa con un error: se comprueba si aparece uno nuevo.
        var result = await Shell.PowerShellAsync(
            "$m=(@(Get-ComputerRestorePoint)|Measure-Object SequenceNumber -Maximum).Maximum;" +
            "Checkpoint-Computer -Description 'Axentra' -RestorePointType MODIFY_SETTINGS -WarningAction SilentlyContinue;" +
            "$n=(@(Get-ComputerRestorePoint)|Measure-Object SequenceNumber -Maximum).Maximum;if($n -gt $m){'NUEVO'}else{'RECIENTE'}", 300);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("Windows no ha podido crearlo. Comprueba que la protección del sistema esté activada en la unidad C:.");
        if (!result.Output.Contains("NUEVO"))
            return "Ya había un punto de restauración de las últimas 24 horas y Windows no ha creado otro.";
        Services.Log.Write("Punto de restauración creado");
        return "Punto de restauración creado.";
    }
}
