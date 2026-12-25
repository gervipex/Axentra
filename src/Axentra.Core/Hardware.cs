using System.Text.Json;

namespace Axentra.Core;

/// <summary>Piezas del PC. Un texto vacío significa que Windows no lo ha dicho.</summary>
public sealed record HardwareInfo(string Processor, int Cores, int Threads, double BaseGhz, string Memory, string Graphics, string Storage, string Board, string Windows)
{
    internal sealed record Module(long Capacity, int Type, int Speed);
    internal sealed record Disk(string? Name, string? Media, string? Bus, long Size);
    internal sealed record Raw(int Cores, List<Module>? Memory, List<string?>? Graphics, List<Disk>? Disks);

    /// <summary>Lo leído otro día, y de qué PC era.</summary>
    internal sealed class Known
    {
        public string Key { get; set; } = "";
        public DateTime Read { get; set; }
        public string Pieces { get; set; } = "";
    }

    private const string Script = """
        ConvertTo-Json -Compress -Depth 4 -InputObject @{
          Cores = [int](Get-CimInstance Win32_Processor | Measure-Object NumberOfCores -Sum).Sum
          Memory = @(Get-CimInstance Win32_PhysicalMemory | ForEach-Object { @{ Capacity = [long]$_.Capacity; Type = [int]$_.SMBIOSMemoryType; Speed = [int]$_.ConfiguredClockSpeed } })
          Graphics = @(Get-CimInstance Win32_VideoController | ForEach-Object { [string]$_.Name })
          Disks = @(Get-PhysicalDisk | ForEach-Object { @{ Name = [string]$_.FriendlyName; Media = [string]$_.MediaType; Bus = [string]$_.BusType; Size = [long]$_.Size } })
        }
        """;

    public static async Task<HardwareInfo> ReadAsync(IRegistryStore registry, string? file = null)
    {
        string Text(string path, string name) => (registry.Get(Hive.Machine, path, name) as string)?.Trim() ?? "";
        const string cpu = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", bios = @"HARDWARE\DESCRIPTION\System\BIOS", graphics = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\000";
        var ghz = registry.Get(Hive.Machine, cpu, "~MHz") is int mhz ? mhz / 1000.0 : 0;
        var basic = new HardwareInfo(Text(cpu, "ProcessorNameString"), 0, Environment.ProcessorCount, ghz,
            Format.Bytes(SystemMonitor.Memory().TotalBytes), "", "", $"{Text(bios, "BaseBoardManufacturer")} {Text(bios, "BaseBoardProduct")}".Trim(), WindowsName(registry));
        try
        {
            // Preguntar las piezas a Windows cuesta varios segundos de procesador y casi nunca cambian.
            var key = $"{basic.Processor}|{basic.Memory}|{basic.Board}|{basic.Windows}|{string.Join("+", Enumerable.Range(0, 4).Select(i => Text(graphics + i, "DriverDesc")))}";
            if (file is not null && SharedFile.Load<Known>(file) is { Pieces.Length: > 0 } known && known.Key == key && (DateTime.UtcNow - known.Read).TotalDays is >= 0 and < 7) return basic.With(known.Pieces);
            var result = await Shell.PowerShellAsync(Script, 40);
            if (result.ExitCode != 0) return basic;
            var read = basic.With(result.Output);
            if (file is not null) SharedFile.Change<Known>(file, k => (k.Key, k.Read, k.Pieces) = (key, DateTime.UtcNow, result.Output.Trim()));
            return read;
        }
        // Sin PowerShell se enseña lo básico; no es motivo para molestar.
        catch (Exception e) when (e is TimeoutException or JsonException or InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return basic; }
    }

    public HardwareInfo With(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Json.Read<Raw>(json) is not { } raw) return this;
        var modules = raw.Memory ?? [];
        var memory = new List<string> { Memory };
        if (modules.Count > 0)
        {
            memory.Add(Format.Count(modules.Count, "módulo", "módulos"));
            if (MemoryType(modules[0].Type) is { } type) memory.Add(type);
            if (modules[0].Speed > 0) memory.Add($"{modules[0].Speed} MT/s");
        }
        var disks = (raw.Disks ?? []).Select(d =>
        {
            var kind = string.Join(" ", new[] { d.Media, d.Bus }.Where(t => t is "SSD" or "HDD" or "NVMe" or "SATA" or "USB"));
            return $"{d.Name?.Trim()} ({(kind.Length > 0 ? kind + ", " : "")}{Format.Bytes(d.Size)})";
        });
        return this with
        {
            Cores = raw.Cores, Memory = string.Join("  ·  ", memory), Storage = string.Join("\n", disks),
            Graphics = string.Join(" + ", (raw.Graphics ?? []).Where(g => !string.IsNullOrWhiteSpace(g))),
        };
    }

    // Tipos de la especificación SMBIOS.
    private static string? MemoryType(int type) => type switch
    {
        24 => "DDR3", 26 => "DDR4", 34 => "DDR5", 29 => "LPDDR3", 30 => "LPDDR4", 35 => "LPDDR5", _ => null,
    };

    public static string WindowsName(IRegistryStore registry)
    {
        const string key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        var build = Environment.OSVersion.Version.Build;
        var edition = registry.Get(Hive.Machine, key, "EditionID") switch
        {
            "Core" or "CoreSingleLanguage" or "CoreCountrySpecific" => " Home", "Professional" => " Pro",
            "Enterprise" => " Enterprise", "Education" => " Education", _ => "",
        };
        return $"Windows {(build >= 22000 ? "11" : "10")}{edition} {registry.Get(Hive.Machine, key, "DisplayVersion")}".TrimEnd();
    }
}
