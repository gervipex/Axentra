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

    public StartupItem(StartupEntry entry, Action<string> report)
    {
        (Entry, _report) = (entry, report);
        File = FindFile(entry);
        var (description, company) = ReadVersion(File);
        // Los intérpretes se describen a sí mismos, no a lo que abren.
        Name = description.Length > 0 && !Hosts.Contains(Path.GetFileNameWithoutExtension(File)) ? description : ShortName(entry.Name);
        Detail = (company.Length > 0 ? company + "  ·  " : "") + (entry.NeedsAdmin ? "Todos los usuarios" : "Solo para ti");
        Icon = new(() => File.Length > 0 && !File.StartsWith(@"\\") && System.IO.File.Exists(File) ? IconReader.ForPath(File) : null);
        Load(entry.Enabled);
    }

    public StartupEntry Entry { get; }
    public string Name { get; }
    public string Detail { get; }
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
        return (info.FileDescription?.Trim() ?? "", info.CompanyName?.Trim() ?? "");
    }
    public string Command => Entry.Command;
    public bool ShowAdminTag => Entry.NeedsAdmin && !Shell.IsAdmin;
    [ObservableProperty] public partial bool IsOn { get; set; }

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
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    [RelayCommand] private Task TurnAllOn() => TurnAsync(true);
    [RelayCommand] private Task TurnAllOff() => TurnAsync(false);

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
        Items.Clear();
        foreach (var entry in entries) Items.Add(new(entry, Report));
        IsEmpty = Items.Count == 0;
        UpdateCount();
    });
}
