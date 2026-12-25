using System.Text.Json;
using System.Text.RegularExpressions;

namespace Axentra.Core;

public interface ITaskStore
{
    /// <summary>true o false según esté activada; null si la tarea no existe o no se puede leer.</summary>
    Task<bool?> IsEnabledAsync(string path);
    Task SetEnabledAsync(string path, bool enabled);
}

public sealed partial class WindowsTaskStore : ITaskStore
{
    private static readonly string Tool = Shell.System32("schtasks.exe");

    public async Task<bool?> IsEnabledAsync(string path)
    {
        // El XML es igual en todos los idiomas, al contrario que la lista normal.
        var result = await Shell.RunAsync(Tool, ["/Query", "/TN", path, "/XML"], timeoutSeconds: 20);
        return result.ExitCode == 0 ? ParseEnabled(result.Output) : null;
    }

    public static bool ParseEnabled(string xml)
    {
        // Cada desencadenador tiene su propio <Enabled>; cuenta el de <Settings>.
        var settings = SettingsPattern().Match(xml);
        return !settings.Success || !DisabledPattern().IsMatch(settings.Value);
    }

    public async Task SetEnabledAsync(string path, bool enabled)
    {
        var result = await Shell.RunAsync(Tool, ["/Change", "/TN", path, enabled ? "/ENABLE" : "/DISABLE"], timeoutSeconds: 20);
        if (result.ExitCode != 0) throw new InvalidOperationException($"Windows no ha dejado cambiar la tarea {path[(path.LastIndexOf('\\') + 1)..]}.");
    }

    [GeneratedRegex(@"<Settings>.*?</Settings>", RegexOptions.Singleline)] private static partial Regex SettingsPattern();
    [GeneratedRegex(@"<Enabled>\s*false\s*</Enabled>", RegexOptions.IgnoreCase)] private static partial Regex DisabledPattern();
}

public interface IServiceControl
{
    Task StopAsync(string name);
    /// <param name="start">Valor "Start" del registro: 2 automático, 3 manual, 4 desactivado.</param>
    Task ConfigureAsync(string name, int start);
    Task StartAsync(string name);
}

public sealed class WindowsServiceControl : IServiceControl
{
    private static readonly string Tool = Shell.System32("sc.exe");

    public Task StopAsync(string name) => Shell.RunAsync(Tool, ["stop", name], timeoutSeconds: 30);
    public Task StartAsync(string name) => Shell.RunAsync(Tool, ["start", name], timeoutSeconds: 30);

    public async Task ConfigureAsync(string name, int start)
    {
        var mode = start switch { 2 => "auto", 3 => "demand", 4 => "disabled", _ => null };
        if (mode is null) return;
        var result = await Shell.RunAsync(Tool, ["config", name, "start=", mode], timeoutSeconds: 30);
        if (result.ExitCode != 0) throw new InvalidOperationException($"Windows no ha dejado cambiar el servicio {name}.");
    }
}

/// <summary>Aplica ajustes completos: registro, servicios y tareas programadas.</summary>
public sealed class TweakRunner(IRegistryStore registry, TweakService tweaks, ITaskStore tasks, IServiceControl services, string tasksFile,
    Action<Tweak>? changed = null)
{
    // Los valores originales se guardan en un archivo común: dos cambios a la vez podrían pisarse.
    private readonly SemaphoreSlim _turn = new(1);

    /// <summary>false si este Windows no tiene el servicio o las tareas; crearlos no tendría sentido.</summary>
    public async Task<bool> IsAvailableAsync(Tweak tweak)
    {
        if (tweak.Service is not null) return tweak.Settings.All(s => registry.Get(s.Hive, s.Path, s.Name) is not null);
        if (tweak.Tasks is null) return true;
        return (await States(tweak)).Any(s => s.Enabled is not null);
    }

    public async Task<bool> IsAppliedAsync(Tweak tweak)
    {
        if (!tweaks.IsApplied(tweak)) return false;
        if (tweak.Tasks is null) return true;
        var known = (await States(tweak)).Where(s => s.Enabled is not null).ToList();
        return known.Count > 0 && known.All(s => s.Enabled == false);
    }

    public bool HasBackup(Tweak tweak) => tweaks.HasBackup(tweak) || tweak.Tasks is { } paths && Load().Intersect(paths).Any();

    public async Task ApplyAsync(Tweak tweak)
    {
        await _turn.WaitAsync();
        try { await ApplyCoreAsync(tweak); }
        finally { _turn.Release(); }
        changed?.Invoke(tweak);
    }

    public async Task RevertAsync(Tweak tweak)
    {
        await _turn.WaitAsync();
        try { await RevertCoreAsync(tweak); }
        finally { _turn.Release(); }
        changed?.Invoke(tweak);
    }

    private async Task ApplyCoreAsync(Tweak tweak)
    {
        if (!await IsAvailableAsync(tweak)) throw new InvalidOperationException("Este Windows no tiene esta función.");
        tweaks.Apply(tweak);
        if (tweak.Service is { } service)
        {
            await services.ConfigureAsync(service, 4);
            await services.StopAsync(service);
        }
        if (tweak.Tasks is null) return;
        var enabled = (await States(tweak)).Where(s => s.Enabled == true).Select(s => s.Path).ToList();
        // Solo se apuntan las que estaban activadas: las demás ya las había apagado alguien.
        Save(Load().Union(enabled));
        foreach (var path in enabled) await tasks.SetEnabledAsync(path, false);
    }

    private async Task RevertCoreAsync(Tweak tweak)
    {
        tweaks.Revert(tweak);
        if (tweak.Service is { } service && registry.Get(tweak.Settings[0].Hive, tweak.Settings[0].Path, "Start") is int start)
        {
            await services.ConfigureAsync(service, start);
            if (start == 2) await services.StartAsync(service);
        }
        if (tweak.Tasks is not { } paths) return;
        var saved = Load();
        var mine = saved.Intersect(paths).ToList();
        if (mine.Count == 0) mine = (await States(tweak)).Where(s => s.Enabled == false).Select(s => s.Path).ToList();
        foreach (var path in mine) await tasks.SetEnabledAsync(path, true);
        Save(saved.Except(paths));
    }

    private async Task<(string Path, bool? Enabled)[]> States(Tweak tweak) =>
        await Task.WhenAll(tweak.Tasks!.Select(async p => (p, await tasks.IsEnabledAsync(p))));

    private HashSet<string> Load() =>
        File.Exists(tasksFile) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(tasksFile)) ?? [] : [];

    private void Save(IEnumerable<string> paths)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(tasksFile)!);
        File.WriteAllText(tasksFile + ".tmp", JsonSerializer.Serialize(paths.Order()));
        File.Move(tasksFile + ".tmp", tasksFile, overwrite: true);
    }
}
