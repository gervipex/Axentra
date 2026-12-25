namespace Axentra.Core;

/// <summary>Una regla de Windows Update que está puesta en este PC.</summary>
/// <param name="Name">Nombre del valor; los de la subclave AU llevan «AU\» delante.</param>
/// <param name="Meaning">Qué hace, en palabras normales.</param>
public sealed record UpdateRule(string Name, string Meaning);

/// <summary>Lo que se ha encontrado al validar Windows Update.</summary>
/// <param name="Rules">Reglas que ponen gris las opciones, y que se pueden quitar.</param>
/// <param name="IsManaged">Lo administra una empresa o un colegio: no se toca.</param>
/// <param name="LetsUserChoose">Ya está puesta la regla que deja elegir al usuario, y ninguna otra.</param>
/// <param name="ComesBack">Las reglas están también en las directivas de grupo del PC, que las vuelven a poner.</param>
/// <param name="IsServiceOff">El servicio de Windows Update está desactivado.</param>
/// <param name="IsPaused">Las actualizaciones están en pausa.</param>
public sealed record UpdateCheck(IReadOnlyList<UpdateRule> Rules, bool IsManaged, bool LetsUserChoose, bool ComesBack, bool IsServiceOff, bool IsPaused);

/// <summary>Busca por qué está gris «Obtén las últimas actualizaciones en cuanto estén disponibles» y lo quita, con copia.</summary>
public sealed class UpdatePolicies(IRegistryStore registry, string backupFile, string? groupPolicyFile = null)
{
    public const string Key = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string Enrollments = @"SOFTWARE\Microsoft\Enrollments", Service = @"SYSTEM\CurrentControlSet\Services\wuauserv", Pause = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    private const string Optional = "AllowOptionalContent", SetOptional = "SetAllowOptionalContent", Automatic = @"AU\", Absent = "-";
    private const int UserChooses = 3;

    public sealed class Saved { public Dictionary<string, string> Values { get; set; } = []; }

    public bool HasBackup => SharedFile.Load<Saved>(backupFile).Values.Count > 0;

    public UpdateCheck Read()
    {
        var names = registry.ValueNames(Hive.Machine, Key).Where(n => n.Length > 0).Concat(registry.ValueNames(Hive.Machine, Key + @"\AU").Where(n => n.Length > 0).Select(n => Automatic + n)).ToList();
        // Con esta regla la opción se puede usar, así que no bloquea nada.
        var chooses = Get(Optional) is UserChooses && Get(SetOptional) is 1;
        var rules = names.Where(n => !chooses || !Same(n, Optional) && !Same(n, SetOptional)).Select(n => new UpdateRule(n, Explain(n))).ToList();
        return new(rules, IsManaged(), chooses && rules.Count == 0, IsInGroupPolicy(),
            registry.Get(Hive.Machine, Service, "Start") is 4,
            registry.Get(Hive.Machine, Pause, "PauseUpdatesExpiryTime") is string until && DateTimeOffset.TryParse(until, System.Globalization.CultureInfo.InvariantCulture, out var end) && end > DateTimeOffset.Now);
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static string Explain(string name) => name.ToLowerInvariant() switch
    {
        "allowoptionalcontent" or "setallowoptionalcontent" => "decide por ti si llegan las novedades opcionales",
        "targetreleaseversion" or "targetreleaseversioninfo" or "productversion" => "deja el PC fijo en una versión de Windows",
        var n when n.StartsWith("defer", StringComparison.Ordinal) || n == "branchreadinesslevel" => "retrasa las actualizaciones",
        var n when n.StartsWith("pause", StringComparison.Ordinal) => "pausa las actualizaciones",
        "wuserver" or "wustatusserver" or "updateserviceurlalternate" or @"au\usewuserver" => "busca las actualizaciones en otro servidor, no en Microsoft",
        "donotconnecttowindowsupdateinternetlocations" or "disablewindowsupdateaccess" or "setdisableuxwuaccess" => "cierra el acceso a Windows Update",
        "excludewudriversinqualityupdate" => "no deja llegar los controladores",
        "managepreviewbuilds" or "managepreviewbuildspolicyvalue" => "decide por ti sobre las versiones de prueba",
        @"au\noautoupdate" => "apaga las actualizaciones automáticas",
        var n when n.StartsWith(@"au\", StringComparison.Ordinal) => "decide cuándo se descargan, se instalan o se reinicia",
        _ => "cambia cómo funciona Windows Update",
    };

    /// <summary>El PC está en el dominio de una empresa o un colegio, o inscrito en su sistema de administración.</summary>
    private bool IsManaged() =>
        registry.Get(Hive.Machine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "Domain") is string { Length: > 0 } ||
        registry.SubKeys(Hive.Machine, Enrollments).Any(k => registry.Get(Hive.Machine, $@"{Enrollments}\{k}", "ProviderID") is "MS DM Server");

    private bool IsInGroupPolicy()
    {
        if (groupPolicyFile is null || !File.Exists(groupPolicyFile)) return false;
        try { return System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(groupPolicyFile), 0, (int)new FileInfo(groupPolicyFile).Length / 2 * 2).Contains(@"Windows\WindowsUpdate", StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static (string Path, string Name) Place(string name) => name.StartsWith(Automatic, StringComparison.OrdinalIgnoreCase) ? (Key + @"\AU", name[Automatic.Length..]) : (Key, name);

    private object? Get(string name)
    {
        var (path, value) = Place(name);
        return registry.Get(Hive.Machine, path, value);
    }

    private void Put(string name, object? value)
    {
        var (path, own) = Place(name);
        if (value is null) registry.Delete(Hive.Machine, path, own);
        else registry.Set(Hive.Machine, path, own, value);
    }

    /// <summary>Quita las reglas que hay y guarda antes cómo estaban.</summary>
    public void Unlock()
    {
        // Lo que no se podría reponer igual no se quita.
        var found = Read().Rules.Select(r => r.Name).Where(n => Get(n) is int or string).ToList();
        Remember(found);
        foreach (var name in found) Put(name, null);
    }

    /// <summary>Pone la regla oficial «los usuarios pueden elegir», que deja usar la opción.</summary>
    public void LetUserChoose()
    {
        Remember([SetOptional, Optional]);
        Put(SetOptional, 1);
        Put(Optional, UserChooses);
    }

    // Lo primero que se guardó es lo que había antes de Axentra: no se pisa.
    private void Remember(IEnumerable<string> names) => SharedFile.Change<Saved>(backupFile, s =>
    {
        foreach (var name in names) s.Values.TryAdd(name, Get(name) switch { int number => $"n:{number}", string text => $"t:{text}", _ => Absent });
    });

    public void Restore()
    {
        foreach (var (name, text) in SharedFile.Load<Saved>(backupFile).Values)
            Put(name, text == Absent ? null : text.StartsWith("n:", StringComparison.Ordinal) ? int.Parse(text[2..], System.Globalization.CultureInfo.InvariantCulture) : text[2..]);
        SharedFile.Change<Saved>(backupFile, s => s.Values.Clear());
    }
}
