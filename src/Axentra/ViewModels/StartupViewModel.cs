using System.Collections.ObjectModel;
using System.Diagnostics;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class StartupItem : ObservableObject
{
    private readonly Action<string> _report;
    private bool _loading;

    /// <param name="waits">Lo abre Axentra un poco después de encender.</param>
    public StartupItem(StartupEntry entry, bool waits, Action<string> report)
    {
        (Entry, _report, Waits) = (entry, report, waits);
        File = FindFile(entry);
        var (description, company) = ReadVersion(File);
        // Los intérpretes se describen a sí mismos, no a lo que abren.
        Name = description.Length > 0 && !Hosts.Contains(Path.GetFileNameWithoutExtension(File)) ? description : ShortName(entry.Name);
        (Need, Reason) = StartupAdvice.For(entry.Name, entry.Command, File, description);
        Detail = string.Join("  ·  ", new[] { company, entry.NeedsAdmin ? "Todos los usuarios" : "Solo para ti" }.Where(t => t.Length > 0));
        Advice = Need switch { StartupNeed.Essential => $"Hace falta: {Reason}.", StartupNeed.Keep => $"Conviene: {Reason}.", StartupNeed.Optional => $"Se puede apagar: {Reason}.", _ => "" };
        Icon = new(() => File.Length > 0 && !File.StartsWith(@"\\") && System.IO.File.Exists(File) ? IconReader.ForPath(File) : null);
        Load(entry.Enabled || waits);
    }

    public StartupEntry Entry { get; }
    public string Name { get; }
    public string Detail { get; }
    public StartupNeed Need { get; }
    public string Reason { get; }
    /// <summary>Si conviene que se abra solo; vacío si Axentra no lo conoce.</summary>
    public string Advice { get; }
    public string Initial => Name.Length == 0 ? "?" : Name[..1].ToUpperInvariant();
    public LazyIcon Icon { get; }
    /// <summary>Programa o acceso directo que se abre; vacío si no se ha podido saber.</summary>
    public string File { get; }

    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase) { "cmd", "rundll32", "powershell", "pwsh", "wscript", "cscript", "mshta", "msiexec" };

    private static string ShortName(string name) => Path.GetExtension(name) is ".lnk" or ".url" ? Path.GetFileNameWithoutExtension(name) : name;

    private static string FindFile(StartupEntry entry) =>
        entry.Source is StartupSource.UserFolder or StartupSource.CommonFolder ? entry.Command : ProgramService.ParseCommand(entry.Command).File;

    private static (string Description, string Company) ReadVersion(string file)
    {
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.StartsWith(@"\\") || !System.IO.File.Exists(file)) return ("", "");
        var info = FileVersionInfo.GetVersionInfo(file);
        return (WindowsNames.Translate(info.FileDescription?.Trim() ?? "", file), info.CompanyName?.Trim() ?? "");
    }
    public string Command => Entry.Command;
    /// <summary>Se abre un par de minutos después de encender, cuando el escritorio ya responde.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WaitTip), nameof(WaitText))] public partial bool Waits { get; private set; }
    public string WaitText => Waits ? "A los 2 min" : "Que espere";
    public string WaitTip => Waits ? "Espera 2 minutos al encender. Pulsa para que se abra enseguida." : "Se abre enseguida. Pulsa para que espere 2 minutos.";
    // Lo que protege el PC o hace funcionar una pieza tiene que estar desde el principio.
    public bool CanWait => IsOn && Need != StartupNeed.Essential && !Entry.Command.Contains("Axentra", StringComparison.OrdinalIgnoreCase);

    public void ToggleWait()
    {
        if (ShowAdminTag)
        {
            _ = Permissions.OfferAsync($"Hacer esperar a «{Name}», que se abre para todos los usuarios,");
            return;
        }
        if (!Waits && !Dock.DockControl.OpensAtLogin)
        {
            _report("Para esto Axentra tiene que abrirse con Windows: activa la barra o el dock en Apariencia.");
            return;
        }
        try
        {
            DelayedStart.Set(Services.DelayedFile, Services.Startup, Entry, !Waits);
            Waits = !Waits;
            Services.Log.Write($"Arranque {(Waits ? "con espera" : "sin espera")}: {Name}");
            _report(Waits ? $"{Name} se abrirá a los 2 minutos de encender." : $"{Name} se abrirá enseguida al encender.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { _report($"No se ha podido cambiar {Name}: {e.Message}"); }
    }

    public bool ShowAdminTag => Entry.NeedsAdmin && !Shell.IsAdmin;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanWait))] public partial bool IsOn { get; set; }

    private void Load(bool value)
    {
        _loading = true;
        IsOn = value;
        _loading = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (_loading) return;
        if (ShowAdminTag)
        {
            _ = Permissions.OfferAsync($"Cambiar «{Name}», que se abre para todos los usuarios,");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Load(!value));
            return;
        }
        try
        {
            if (Waits) DelayedStart.Forget(Services.DelayedFile, Entry);
            Waits = false;
            Services.Startup.SetEnabled(Entry, value);
            Services.Log.Write($"Arranque {(value ? "activado" : "desactivado")}: {Name}");
            _report(value ? $"{Name} se abrirá con Windows." : $"{Name} ya no se abrirá con Windows.");
        }
        catch (Exception e)
        {
            _report($"No se ha podido cambiar {Name}: {e.Message}");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Load(!value));
        }
    }
}

public partial class StartupViewModel : PageViewModel
{
    public override string Title => "Arranque";
    public override string Subtitle => "Programas que se abren solos al encender el PC. Apagar los que no usas acelera el arranque, y no se borra nada.";

    public ObservableCollection<StartupItem> Items { get; } = [];
    [ObservableProperty] public partial string Count { get; set; } = "";
    /// <summary>Lo que tardó el dock en salir al encender; vacío si aún no se ha medido.</summary>
    [ObservableProperty] public partial string LoginTook { get; set; } = "";

    private void Report(string status)
    {
        Status = status;
        UpdateCount();
    }

    private void UpdateCount() => Count = $"{Items.Count(i => i.IsOn)} de {Items.Count} activos";

    [RelayCommand]
    private void OpenFolder(StartupItem item)
    {
        if (!Path.Exists(item.File)) { Status = $"No se encuentra el archivo de {item.Name}. Puede que ya esté desinstalado."; return; }
        Shell.ShowInExplorer(item.File);
    }
    [RelayCommand] private void Wait(StartupItem item) => item.ToggleWait();
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    [RelayCommand] private Task TurnAllOn() => TurnAsync(true);
    [RelayCommand] private Task TurnAllOff() => TurnAsync(false);

    /// <summary>Propone apagar lo que no hace falta y encender lo importante. Lo que no conoce no lo toca.</summary>
    [RelayCommand]
    private async Task Automatic()
    {
        var items = Items.Where(i => i.Need == StartupNeed.Optional && i.IsOn || i.Need == StartupNeed.Essential && !i.IsOn).OrderBy(i => i.IsOn).ToList();
        var unknown = Items.Count(i => i.Need == StartupNeed.Unknown && i.IsOn);
        var rest = unknown == 0 ? "" : $" {Format.Count(unknown, "programa que Axentra no conoce se queda", "programas que Axentra no conoce se quedan")} como está{(unknown == 1 ? "" : "n")}.";
        if (items.Count == 0) { Status = "Ya está como conviene: no hay nada que apagar ni encender." + rest; return; }
        var choices = items.Select(i => new DialogItem($"{(i.IsOn ? "Apagar" : "Encender")} {i.Name}: {i.Reason}") { IsSelected = true }).ToList();
        if (!await Dialogs.Current.AskAsync("Dejar solo lo que hace falta", $"No se borra nada, y puedes volver a encenderlos aquí. Quita la marca de los que quieras dejar igual.{rest}", "Aplicar", items: choices)) return;
        var chosen = items.Where((_, i) => choices[i].IsSelected).ToList();
        if (chosen.Count == 0) { Status = "No has marcado ningún programa."; return; }
        // Los de todos los usuarios necesitan permisos: se hace primero lo que se puede.
        var (blocked, ready) = (chosen.Where(i => i.ShowAdminTag).ToList(), chosen.Where(i => !i.ShowAdminTag).ToList());
        var wanted = ready.Select(i => (i.Entry, On: !i.IsOn)).ToList();
        foreach (var item in ready) item.IsOn = !item.IsOn;
        await Refresh();
        var done = wanted.Count(w => Items.Any(i => i.IsOn == w.On && i.Entry.Name == w.Entry.Name && i.Entry.Source == w.Entry.Source));
        if (ready.Count > 0) Status = $"{Format.Count(done, "programa", "programas")} de {ready.Count} {(ready.Count == 1 ? "cambiado y comprobado" : "cambiados y comprobados")}. Lo notarás la próxima vez que enciendas el PC.";
        if (blocked.Count > 0) await Permissions.OfferAsync($"Cambiar {string.Join(", ", blocked.Select(i => i.Name))}, que se {(blocked.Count == 1 ? "abre" : "abren")} para todos los usuarios,");
    }

    private async Task TurnAsync(bool on)
    {
        // Los de todos los usuarios necesitan permisos y se cambian uno a uno.
        var items = Items.Where(i => i.IsOn != on && !i.ShowAdminTag).ToList();
        var text = on ? "activar" : "desactivar";
        if (items.Count == 0) { Status = $"No hay programas que se puedan {text} sin permisos."; return; }
        var choices = items.Select(i => new DialogItem(i.Name)).ToList();
        if (!await Dialogs.Current.AskAsync($"¿Qué programas quieres {text}?", on ? "Se abrirán solos al encender el PC." : "No se borran: solo dejan de abrirse solos al encender el PC.",
                on ? "Activar" : "Desactivar", items: choices)) return;
        var chosen = items.Where((_, i) => choices[i].IsSelected).ToList();
        foreach (var item in chosen) item.IsOn = on;
        await Refresh();
        var done = Items.Count(i => i.IsOn == on && chosen.Any(c => c.Entry.Name == i.Entry.Name && c.Entry.Source == i.Entry.Source));
        Status = chosen.Count == 0 ? "No has marcado ningún programa." : $"{Format.Count(done, "programa", "programas")} de {chosen.Count} {(on ? "activados" : "desactivados")} y comprobados.";
    }

    public override Task ShowAsync() => Refresh();

    [RelayCommand]
    private Task Refresh() => RunAsync("Leyendo programas de inicio…", async () =>
    {
        var entries = await Task.Run(Services.Startup.List);
        LoginTook = await Task.Run(() => SharedFile.Load<LoginTime>(Services.LoginFile)) is { Total: > 0 } time ? time.Describe() : "";
        var delayed = await Task.Run(() => SharedFile.Load<DelayedStart>(Services.DelayedFile));
        Items.Clear();
        foreach (var entry in entries) Items.Add(new(entry, !entry.Enabled && delayed.Has(entry), Report));
        IsEmpty = Items.Count == 0;
        UpdateCount();
    });
}
