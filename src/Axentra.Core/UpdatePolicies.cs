namespace Axentra.Core;

/// <summary>Lo que se ha encontrado en las directivas de Windows Update.</summary>
/// <param name="Blocking">Los valores que ponen gris «Obtén las últimas actualizaciones».</param>
/// <param name="Others">Otras directivas de Windows Update. Solo se enseñan.</param>
public sealed record UpdateBlock(IReadOnlyList<string> Blocking, IReadOnlyList<string> Others, bool IsManaged);

/// <summary>Busca y quita las directivas que dejan sin usar la opción de Windows Update de recibir antes las novedades.</summary>
public sealed class UpdatePolicies(IRegistryStore registry, string backupFile)
{
    public const string Key = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string Enrollments = @"SOFTWARE\Microsoft\Enrollments";
    private static readonly string[] Known = ["SetAllowOptionalContent", "AllowOptionalContent", "TargetReleaseVersion", "TargetReleaseVersionInfo"];

    public sealed class Saved { public Dictionary<string, string> Values { get; set; } = []; }

    public bool HasBackup => SharedFile.Load<Saved>(backupFile).Values.Count > 0;

    public UpdateBlock Read()
    {
        var names = registry.ValueNames(Hive.Machine, Key);
        var automatic = registry.ValueNames(Hive.Machine, Key + @"\AU").Select(n => @"AU\" + n);
        return new(names.Where(IsKnown).ToList(), [.. names.Where(n => n.Length > 0 && !IsKnown(n)), .. automatic], IsManaged());
    }

    private static bool IsKnown(string name) => Known.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>El PC está en el dominio de una empresa o un colegio, o inscrito en su sistema de administración.</summary>
    private bool IsManaged() =>
        registry.Get(Hive.Machine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "Domain") is string { Length: > 0 } ||
        registry.SubKeys(Hive.Machine, Enrollments).Any(k => registry.Get(Hive.Machine, $@"{Enrollments}\{k}", "ProviderID") is "MS DM Server");

    /// <summary>Quita solo los valores conocidos y guarda antes los que había.</summary>
    public void Unlock()
    {
        var found = Read().Blocking.Where(n => registry.Get(Hive.Machine, Key, n) is int or string).ToList();
        SharedFile.Change<Saved>(backupFile, s =>
        {
            foreach (var name in found) s.Values[name] = registry.Get(Hive.Machine, Key, name) is int number ? $"n:{number}" : $"t:{registry.Get(Hive.Machine, Key, name)}";
        });
        foreach (var name in found) registry.Delete(Hive.Machine, Key, name);
    }

    public void Restore()
    {
        foreach (var (name, text) in SharedFile.Load<Saved>(backupFile).Values)
            registry.Set(Hive.Machine, Key, name, text.StartsWith("n:", StringComparison.Ordinal) ? int.Parse(text[2..]) : text[2..]);
        SharedFile.Change<Saved>(backupFile, s => s.Values.Clear());
    }
}
