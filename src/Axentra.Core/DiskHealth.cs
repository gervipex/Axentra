using System.Text.Json;

namespace Axentra.Core;

public enum DiskState { Fine, Look, Bad }

/// <summary>Lo que dice un disco de sí mismo. Null en lo que no dice.</summary>
public sealed class DiskHealth
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>3 es disco duro y 4, SSD.</summary>
    public int Media { get; set; }
    public long Size { get; set; }
    /// <summary>Lo que opina Windows: 0 bien, 1 aviso, 2 va a fallar.</summary>
    public int Health { get; set; }
    /// <summary>Las letras de sus unidades, juntas.</summary>
    public string Letters { get; set; } = "";
    /// <summary>Vida gastada, en %. Solo tiene sentido en un SSD.</summary>
    public int? Wear { get; set; }
    public int? Temperature { get; set; }
    public long? Hours { get; set; }
    /// <summary>Datos que no se han podido leer o escribir ni reintentando.</summary>
    public long? Errors { get; set; }

    private const int Ssd = 4, Hdd = 3;
    private const int Little = 20, VeryLittle = 5, Hot = 70;

    /// <summary>Vida que le queda, en %. Null en un disco duro o si no lo dice.</summary>
    public int? Left => Media != Hdd && Wear is >= 0 and <= 255 ? Math.Max(0, 100 - Wear.Value) : null;
    public bool IsHot => Temperature >= Hot;

    public DiskState State => Health == 2 || Left <= VeryLittle ? DiskState.Bad : Health == 1 || Left <= Little || Errors > 0 || IsHot ? DiskState.Look : DiskState.Fine;

    public string StateText => Health == 2 ? "Va a fallar" : Left <= Little ? "Le queda poco" : Health == 1 ? "Windows avisa" : Errors > 0 ? "Ha dado errores" : IsHot ? "Muy caliente" : "Bien";

    /// <summary>Qué hacer, o null si está bien.</summary>
    public string? Advice => State switch
    {
        DiskState.Bad => "Copia ya lo importante en otro sitio y piensa en cambiarlo.",
        DiskState.Look when IsHot && Health == 0 && Left is null or > Little && Errors is null or 0 => "Mira que el PC tenga aire y que los ventiladores no estén tapados.",
        DiskState.Look => "Sigue funcionando. Ten una copia de lo importante en otro sitio.",
        _ => null,
    };

    public string Title => Letters.Length switch { 0 => "Disco sin letra", 1 => $"Disco {Letters}", _ => $"Discos {string.Join(" y ", Letters.ToCharArray())}" };
    public string Kind => $"{(Media switch { Ssd => "SSD", Hdd => "Disco duro", _ => "Disco" })} de {Format.Bytes(Size)}, {Name}{(HasWindows ? ", donde está Windows" : "")}";
    private bool HasWindows => OperatingSystem.IsWindows() && Letters.Contains(char.ToUpperInvariant(Environment.SystemDirectory[0]));

    private const string Silent = "No lo dice";
    public string WearText => Media == Hdd ? "No se gasta" : Left is { } left ? $"{100 - left} %" : Silent;
    public string TemperatureText => Temperature is > 0 ? $"{Temperature} °C" : Silent;
    public string HoursText => Hours switch { null => Silent, < 48 => Format.Count((int)Hours.Value, "hora", "horas"), _ => Format.Count((int)(Hours.Value / 24), "día", "días") };
    public string ErrorsText => Errors switch { null => Silent, 0 => "Ninguno", _ => Errors.Value.ToString("N0") };

    // Los contadores solo se los da Windows a quien tiene permisos de administrador; lo demás, a cualquiera.
    private const string Script = """
        $ErrorActionPreference = 'SilentlyContinue'
        $letters = @{}
        Get-Partition | Where-Object { $_.DriveLetter } | ForEach-Object { $letters["$($_.DiskNumber)"] += [string]$_.DriveLetter }
        ConvertTo-Json -Compress -Depth 3 -InputObject @(Get-PhysicalDisk | Where-Object { $_.Size -gt 0 } | ForEach-Object {
          $c = $_ | Get-StorageReliabilityCounter
          $errors = @($c.ReadErrorsUncorrected, $c.WriteErrorsUncorrected | Where-Object { $_ -ne $null })
          @{ Id = "$($_.UniqueId)"; Name = "$($_.FriendlyName)".Trim(); Media = [int]$_.CimInstanceProperties['MediaType'].Value; Size = [long]$_.Size; Health = [int]$_.CimInstanceProperties['HealthStatus'].Value
             Letters = [string]$letters["$($_.DeviceId)"]; Wear = $c.Wear; Temperature = $c.Temperature; Hours = $c.PowerOnHours
             Errors = $(if ($errors.Count) { [long]($errors | Measure-Object -Sum).Sum } else { $null }) }
        })
        """;

    /// <summary>Se lo pregunta a Windows. Tarda un par de segundos.</summary>
    public static async Task<List<DiskHealth>> ReadAsync()
    {
        var result = await Shell.PowerShellAsync(Script, 60);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Output.Trim());
        return Parse(result.Output);
    }

    public static List<DiskHealth> Parse(string json) => string.IsNullOrWhiteSpace(json) ? [] : [.. (Json.Read<List<DiskHealth>>(json) ?? []).OrderBy(d => d.Letters.Length == 0).ThenBy(d => d.Letters, StringComparer.Ordinal)];
}

/// <summary>Lo último que han dicho los discos, para enseñarlo al momento y saber si alguno ha empeorado.</summary>
public sealed class DiskNotes
{
    public DateTime Read { get; set; }
    /// <summary>Se leyó con permisos: ya no hay más que preguntar.</summary>
    public bool IsFull { get; set; }
    public List<DiskHealth> Disks { get; set; } = [];

    /// <summary>Apunta lo nuevo y devuelve los que están peor que la última vez.</summary>
    public IReadOnlyList<DiskHealth> Note(IReadOnlyList<DiskHealth> now, DateTime at)
    {
        var worse = new List<DiskHealth>();
        foreach (var disk in now)
        {
            var before = Disks.FirstOrDefault(d => d.Id == disk.Id);
            // Sin permisos no se leen los contadores: valen los de la última vez.
            if (before is not null && disk is { Wear: null, Temperature: null, Hours: null, Errors: null })
                (disk.Wear, disk.Temperature, disk.Hours, disk.Errors) = (before.Wear, null, before.Hours, before.Errors);
            if (before is null ? disk.State == DiskState.Bad : disk.State > before.State && !(disk.IsHot && disk.State == DiskState.Look && disk.StateText == "Muy caliente")) worse.Add(disk);
        }
        (Read, Disks) = (at, [.. now]);
        return worse;
    }
}
