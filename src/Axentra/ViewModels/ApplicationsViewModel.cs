using System.Collections.ObjectModel;
using System.Diagnostics;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public sealed record AppItem(string Name, string Detail, string Date, string Size, InstalledProgram? Program, WindowsApp? App)
{
    public LazyIcon Icon { get; } = new(() => Program is null ? null : IconReader.ForDisplayIcon(Program.Icon));
    public string Initial => Name.Length == 0 ? "?" : Name[..1].ToUpperInvariant();
}

public partial class ApplicationsViewModel : PageViewModel
{
    public override string Title => "Aplicaciones";
    public override string Subtitle => "Desinstala programas y apps que vienen con Windows, y busca las carpetas que dejan atrás.";

    private IReadOnlyList<InstalledProgram> _programs = [];
    private IReadOnlyList<WindowsApp>? _apps;

    public ObservableCollection<AppItem> Items { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string Sort { get; set; } = "nombre";
    [ObservableProperty] public partial bool ShowsWindowsApps { get; set; }
    [ObservableProperty] public partial string ProgramsLabel { get; set; } = "Programas";
    [ObservableProperty] public partial string AppsLabel { get; set; } = "Apps de Windows";
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    partial void OnSearchChanged(string value) => Rebuild();
    partial void OnSortChanged(string value) => Rebuild();
    [RelayCommand] private void SortBy(string value) => Sort = value;

    public override Task ShowAsync() => Refresh();

    [RelayCommand]
    private async Task ShowTab(string tab)
    {
        ShowsWindowsApps = tab == "apps";
        Rebuild();
        if (ShowsWindowsApps && _apps is null) await RunAsync("Leyendo las apps de Windows…", LoadApps);
    }

    [RelayCommand]
    private Task Refresh() => RunAsync("Leyendo la lista…", async () =>
    {
        await LoadPrograms();
        if (ShowsWindowsApps) await LoadApps();
    });

    private async Task LoadPrograms()
    {
        _programs = await Task.Run(Services.Programs.List);
        ProgramsLabel = $"Programas  {_programs.Count}";
        Rebuild();
    }

    private async Task LoadApps()
    {
        _apps = await WindowsApps.ListAsync();
        AppsLabel = $"Apps de Windows  {_apps.Count}";
        Rebuild();
    }

    private void Rebuild()
    {
        var search = Search.Trim();
        bool Matches(string text) => text.Contains(search, StringComparison.CurrentCultureIgnoreCase);
        Items.Clear();
        if (ShowsWindowsApps)
        {
            foreach (var app in (_apps ?? []).Where(a => Matches(a.Title) || Matches(a.PackageName)))
                Items.Add(new(app.Title, app.PackageName, "", "", null, app));
        }
        else
        {
            var programs = _programs.Where(p => Matches(p.Name) || Matches(p.Publisher));
            programs = Sort switch
            {
                "tamaño" => programs.OrderByDescending(p => p.Bytes ?? -1),
                "fecha" => programs.OrderByDescending(p => p.Installed ?? DateOnly.MinValue),
                _ => programs.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase),
            };
            foreach (var p in programs)
                Items.Add(new(p.Name, string.Join("  ·  ", new[] { p.Publisher, p.Version }.Where(t => t.Length > 0)),
                    p.Installed?.ToString("d MMM yyyy") ?? "", p.Bytes is { } b ? Format.Bytes(b) : "—", p, null));
        }
        IsEmpty = Items.Count == 0 && !IsBusy;
    }

    [RelayCommand]
    private Task Remove(AppItem item) => item.App is { } app ? RemoveApp(app) : RemoveProgram(item.Program!);

    private async Task RemoveApp(WindowsApp app)
    {
        if (!await Dialogs.Current.AskAsync($"¿Quitar {app.Title}?",
                "Se quita para tu usuario junto con sus datos. Puedes volver a instalarla desde Microsoft Store.", "Quitar", danger: true)) return;
        await RunAsync($"Quitando {app.Title}…", async () =>
        {
            await WindowsApps.RemoveAsync(app);
            Services.Log.Write($"App quitada: {app.FullName}");
            await LoadApps();
            Status = $"{app.Title} se ha quitado.";
        });
    }

    private async Task RemoveProgram(InstalledProgram program)
    {
        if (!await Dialogs.Current.AskAsync($"¿Desinstalar {program.Name}?",
                "Se abrirá el desinstalador del propio programa. Al terminar, Axentra buscará las carpetas que queden.",
                "Desinstalar", danger: true)) return;
        await RunAsync($"Esperando al desinstalador de {program.Name}…", async () =>
        {
            var command = ProgramService.ParseCommand(program.UninstallCommand);
            Services.Log.Write($"Desinstalador abierto: {program.Name}");
            try
            {
                using var process = Process.Start(new ProcessStartInfo(command.File, command.Arguments) { UseShellExecute = true });
                if (process is not null) await process.WaitForExitAsync();
            }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223)
            {
                Status = "Has cancelado el permiso de Windows. No se ha desinstalado nada.";
                return;
            }

            // Muchos desinstaladores terminan enseguida y siguen trabajando en otra ventana.
            for (var i = 0; i < 60 && Services.Programs.IsInstalled(program); i++) await Task.Delay(1000);
            await LoadPrograms();
            if (Services.Programs.IsInstalled(program))
            {
                Status = $"{program.Name} sigue instalado. Si su desinstalador está abierto, termínalo y pulsa Actualizar.";
                return;
            }
            Services.Log.Write($"Programa desinstalado: {program.Name}");
            Status = $"{program.Name} se ha desinstalado.";
            await OfferLeftovers(program);
        });
    }

    private async Task OfferLeftovers(InstalledProgram program)
    {
        var folders = await Task.Run(() => LeftoverFinder.ForThisPc().Find(program, _programs));
        if (folders.Count == 0) { Status = $"{program.Name} se ha desinstalado y no ha dejado carpetas."; return; }
        var items = folders.Select(f => new DialogItem(f)).ToList();
        if (!await Dialogs.Current.AskAsync("Han quedado carpetas",
                $"Parecen de {program.Name}. Pueden contener ajustes o partidas guardadas: marca solo las que quieras enviar a la papelera.",
                "Enviar a la papelera", items: items)) return;
        var chosen = items.Where(i => i.IsSelected).Select(i => i.Text).ToList();
        if (chosen.Count == 0) return;
        var moved = 0;
        foreach (var folder in chosen)
            if (await Task.Run(() => RecycleBin.MoveFolder(folder)))
            {
                moved++;
                Services.Log.Write($"Carpeta enviada a la papelera: {folder}");
            }
        Status = moved == chosen.Count ? $"{Format.Count(moved, "carpeta enviada", "carpetas enviadas")} a la papelera."
            : $"{moved} de {chosen.Count} carpetas enviadas a la papelera. El resto está en uso o necesita permisos.";
    }
}
