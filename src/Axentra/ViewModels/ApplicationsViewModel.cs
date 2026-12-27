using System.Collections.ObjectModel;
using System.Diagnostics;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class AppItem(string name, string detail, string date, string size, InstalledProgram? program, WindowsApp? app, Action changed) : ObservableObject
{
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public string Date { get; } = date;
    public string Size { get; } = size;
    public InstalledProgram? Program { get; } = program;
    public WindowsApp? App { get; } = app;
    public bool CanSelect => App is not null;
    public string RemoveText => App is null ? "Desinstalar" : "Quitar";
    public LazyIcon Icon { get; } = app is null ? new(() => IconReader.ForDisplayIcon(program!.Icon)) : LazyIcon.FromImageFile(app.LogoFile);
    public string Initial => Name.Length == 0 ? "?" : Name[..1].ToUpperInvariant();
    [ObservableProperty] public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => changed();
}

public partial class ApplicationsViewModel : PageViewModel
{
    public override string Title => "Aplicaciones";
    public override string Subtitle => "Desinstala programas y apps que vienen con Windows, y busca las carpetas que dejan atrás.";

    private IReadOnlyList<InstalledProgram> _programs = [];
    private IReadOnlyList<WindowsApp>? _apps;
    // Se crean una vez para no perder las marcas ni volver a leer iconos al buscar.
    private IReadOnlyList<AppItem> _programItems = [], _appItems = [];

    public ObservableCollection<AppItem> Items { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string Sort { get; set; } = "nombre";
    [ObservableProperty] public partial bool ShowsWindowsApps { get; set; }
    [ObservableProperty] public partial string ProgramsLabel { get; set; } = "Programas";
    [ObservableProperty] public partial string AppsLabel { get; set; } = "Apps de Windows";
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection), nameof(RemoveSelectedText))] public partial int SelectedCount { get; set; }
    public bool HasSelection => SelectedCount > 0;
    public string RemoveSelectedText => SelectedCount == 1 ? "Quitar 1 seleccionada" : $"Quitar {SelectedCount} seleccionadas";

    private void CountSelected() => SelectedCount = _appItems.Count(i => i.IsSelected);

    [RelayCommand]
    private void SelectSuggested()
    {
        var suggested = _appItems.Where(i => i.App!.Suggested).ToList();
        foreach (var item in suggested) item.IsSelected = true;
        Status = suggested.Count == 0 ? "No hay ninguna app sugerida para quitar."
            : $"{Format.Count(suggested.Count, "app marcada", "apps marcadas")}. Repasa la lista antes de quitarlas.";
    }

    [RelayCommand]
    private async Task RemoveSelected()
    {
        if (IsBusy) return;
        var chosen = _appItems.Where(i => i.IsSelected).Select(i => i.App!).ToList();
        if (chosen.Count == 0 || !await Dialogs.Current.AskAsync($"¿Quitar {Format.Count(chosen.Count, "app", "apps")}?",
                string.Join("\n", chosen.Select(a => $"•  {a.Title}")) + "\n\nSe quitan para tu usuario junto con sus datos. La mayoría se puede volver a instalar desde Microsoft Store.",
                "Quitar", danger: true)) return;
        await RunAsync("", async () =>
        {
            var failed = new List<string>();
            for (var i = 0; i < chosen.Count; i++)
            {
                Status = $"Quitando {chosen[i].Title} ({i + 1} de {chosen.Count})…";
                try
                {
                    await WindowsApps.RemoveAsync(chosen[i]);
                    Services.Log.Write($"App quitada: {chosen[i].FullName}");
                }
                catch (Exception e) when (e is InvalidOperationException or TimeoutException)
                {
                    failed.Add(chosen[i].Title);
                    Services.Log.Write($"Error al quitar {chosen[i].FullName}: {e.Message}");
                }
            }
            await LoadApps();
            Status = failed.Count == 0 ? $"{Format.Count(chosen.Count, "app quitada", "apps quitadas")}."
                : $"Windows no ha dejado quitar: {string.Join(", ", failed)}.";
        });
    }

    partial void OnSearchChanged(string value) => Rebuild();
    partial void OnSortChanged(string value) => Rebuild();
    [RelayCommand] private void SortBy(string value) => Sort = value;

    /// <summary>Lo que se ha pedido desinstalar desde el lanzador; se pregunta al enseñar la lista.</summary>
    public string? Wanted { get; set; }

    public override async Task ShowAsync()
    {
        await Refresh();
        if (Wanted is not { } path) return;
        Wanted = null;
        if (PackageFamily.Of(path) is { } family)
        {
            await ShowTab("apps");
            if (_apps?.FirstOrDefault(a => a.FullName.Split('_') is var parts && $"{parts[0]}_{parts[^1]}".Equals(family, StringComparison.OrdinalIgnoreCase)) is { } app) await RemoveApp(app);
            else Status = "Windows no deja quitar esa app.";
            return;
        }
        await ShowTab("programas");
        if (OwnerOf(path, _programs) is { } program) await RemoveProgram(program);
        else Status = "No se ha encontrado el desinstalador. Búscalo en la lista.";
    }

    public static InstalledProgram? OwnerOf(string path, IReadOnlyList<InstalledProgram> programs) =>
        ProgramService.Owner(System.IO.Path.GetFileNameWithoutExtension(path), path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShellLink.Read(path) : new(path, Core.Apps.TargetOf(path), "", null), programs);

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
        _programItems = _programs.Select(p => new AppItem(p.Name, string.Join("  ·  ", new[] { p.Publisher, p.Version }.Where(t => t.Length > 0)),
            p.Installed?.ToString("d MMM yyyy") ?? "", p.Bytes is { } b ? Format.Bytes(b) : "—", p, null, CountSelected)).ToList();
        ProgramsLabel = $"Programas  {_programs.Count}";
        Rebuild();
    }

    private async Task LoadApps()
    {
        _apps = await WindowsApps.ListAsync();
        _appItems = _apps.Select(a => new AppItem(a.Title, string.Join("  ·  ", new[] { a.Publisher, a.Version }.Where(t => t.Length > 0)),
            "", "", null, a, CountSelected)).ToList();
        CountSelected();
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
            foreach (var item in _appItems.Where(i => Matches(i.Name) || Matches(i.App!.PackageName))) Items.Add(item);
        }
        else
        {
            var programs = _programItems.Where(i => Matches(i.Name) || Matches(i.Program!.Publisher));
            programs = Sort switch
            {
                "tamaño" => programs.OrderByDescending(i => i.Program!.Bytes ?? -1),
                "fecha" => programs.OrderByDescending(i => i.Program!.Installed ?? DateOnly.MinValue),
                _ => programs.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            };
            foreach (var item in programs) Items.Add(item);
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
        // Se pregunta una sola vez, al principio; lo que se quite de más sigue en la papelera.
        var also = new DialogItem("Quitar también las carpetas que deje, con sus ajustes") { IsSelected = true };
        if (!await Dialogs.Current.AskAsync($"¿Desinstalar {program.Name}?",
                "Se abrirá el desinstalador del propio programa. Lo que deje irá a la papelera, por si quieres recuperar algo, como partidas guardadas.",
                "Desinstalar", danger: true, items: [also])) return;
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
            if (also.IsSelected) await RemoveLeftovers(program);
        });
    }

    private async Task RemoveLeftovers(InstalledProgram program)
    {
        var folders = await Task.Run(() => LeftoverFinder.ForThisPc().Find(program, _programs));
        if (folders.Count == 0) { Status = $"{program.Name} se ha desinstalado y no ha dejado carpetas."; return; }
        var moved = 0;
        foreach (var folder in folders)
            if (await Task.Run(() => RecycleBin.MoveFolder(folder)))
            {
                moved++;
                Services.Log.Write($"Carpeta enviada a la papelera: {folder}");
            }
        Status = moved == folders.Count ? $"{program.Name} se ha desinstalado. {Format.Count(moved, "carpeta suya está", "carpetas suyas están")} en la papelera."
            : $"{program.Name} se ha desinstalado. {moved} de {folders.Count} carpetas están en la papelera; el resto está en uso o necesita permisos.";
    }
}
