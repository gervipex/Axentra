using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

/// <summary>Una de las revisiones de Inicio. Al pulsarla se abre su sección.</summary>
public partial class HomeCheck(string page, string title, string icon) : ObservableObject
{
    public string Page { get; } = page;
    public string Title { get; } = title;
    public Geometry Icon { get; } = Geometry.Parse(icon);
    [ObservableProperty] public partial string Text { get; set; } = "Pendiente de revisar";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText))] public partial bool IsGood { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText))] public partial bool NeedsReview { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText))] public partial bool IsSeen { get; set; }
    public string StateText => IsSeen ? "Revisado" : IsGood ? "En orden" : NeedsReview ? "Revisar" : "";

    public void Reset() => (IsGood, IsSeen, NeedsReview, Text) = (false, false, false, "Revisando…");
    public void Set(ReviewState state, string text) => (IsGood, IsSeen, NeedsReview, Text) = (state != ReviewState.Pending, state == ReviewState.Seen, state == ReviewState.Pending, text);
}

public sealed record HardwareRow(string Label, string Text);

public partial class HomeViewModel : PageViewModel
{
    public override string Title => DateTime.Now.Hour switch { >= 5 and < 12 => "Buenos días", >= 12 and < 20 => "Buenas tardes", _ => "Buenas noches" };
    public override string Subtitle => $"{Environment.MachineName}  ·  {HardwareInfo.WindowsName(Services.Registry)}  ·  encendido desde hace {Format.Uptime()}";

    private readonly Action<string> _go;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Action _smartClean;
    private readonly ProcessService _processes = new();
    private SystemMonitor? _monitor;
    private GraphicsMeter? _graphics;
    private bool _sampling;
    private readonly HomeCheck _disk = new("limpieza", "Espacio en disco", Icons.Drive);
    private readonly HomeCheck _clean = new("limpieza", "Archivos sobrantes", Icons.Trash);
    private readonly HomeCheck _startup = new("arranque", "Arranque", Icons.Power);
    private readonly HomeCheck _privacy = new("privacidad", "Privacidad", Icons.Shield);

    public IReadOnlyList<HomeCheck> Checks { get; }
    [ObservableProperty] public partial string Headline { get; set; } = "Revisando tu PC…";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial double Sweep { get; set; }
    /// <summary>Los círculos ya han salido: desde ahora cambian sin animarse.</summary>
    [ObservableProperty] public partial bool IsSettled { get; set; }
    [ObservableProperty] public partial string Cpu { get; set; } = "—";
    [ObservableProperty] public partial string OwnUse { get; set; } = "";
    [ObservableProperty] public partial double CpuSweep { get; set; }
    [ObservableProperty] public partial string Memory { get; set; } = "—";
    [ObservableProperty] public partial string MemoryDetail { get; set; } = "";
    [ObservableProperty] public partial double MemorySweep { get; set; }
    [ObservableProperty] public partial string Disk { get; set; } = "—";
    [ObservableProperty] public partial string DiskDetail { get; set; } = "";
    [ObservableProperty] public partial double DiskSweep { get; set; }
    [ObservableProperty] public partial string Graphics { get; set; } = "—";
    [ObservableProperty] public partial double GraphicsSweep { get; set; }
    [ObservableProperty] public partial string GraphicsName { get; set; } = "";
    [ObservableProperty] public partial string GraphicsDetail { get; set; } = "";
    /// <summary>Solo en equipos con batería propia.</summary>
    [ObservableProperty] public partial bool HasBattery { get; set; }
    [ObservableProperty] public partial string Battery { get; set; } = "";
    [ObservableProperty] public partial double BatterySweep { get; set; }
    [ObservableProperty] public partial string BatteryState { get; set; } = "";
    [ObservableProperty] public partial string BatteryDetail { get; set; } = "";
    [ObservableProperty] public partial string BatteryCharge { get; set; } = "";
    [ObservableProperty] public partial string Processor { get; set; } = "";
    [ObservableProperty] public partial string ProcessorDetail { get; set; } = "";
    [ObservableProperty] public partial string MemoryFree { get; set; } = "";
    [ObservableProperty] public partial string DiskTotal { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<HardwareRow> Hardware { get; set; } = [];
    public ObservableCollection<ProcessItem> Top { get; } = [];

    public HomeViewModel(Action<string> go, Action smartClean)
    {
        (_go, _smartClean) = (go, smartClean);
        Checks = [_disk, _clean, _startup, _privacy];
        _timer.Tick += async (_, _) => await Update();
    }

    public override async Task ShowAsync()
    {
        _monitor ??= new SystemMonitor();
        _timer.Start();
        // Cada dato sale en cuanto se sabe, sin esperar a los demás.
        await Task.WhenAll(Update(), LoadBattery(), LoadHardware(), Review(again: _reviewed), SettleAsync());
    }

    private async Task SettleAsync()
    {
        await Task.Delay(1000);
        IsSettled = true;
    }

    // Minimizada no hay nada que enseñar.
    private static bool IsWindowMinimized =>
        Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow.WindowState: Avalonia.Controls.WindowState.Minimized };

    public override void Hide() => _timer.Stop();

    private static DriveInfo WindowsDrive => new(Path.GetPathRoot(Environment.SystemDirectory)!);

    private async Task LoadBattery()
    {
        // Windows contesta otra cosa cuando el PC solo tiene un SAI o no dice cuánto guarda la batería.
        if (await Task.Run(BatteryHealth.Read) is not { } battery) { HasBattery = false; return; }
        (Battery, BatterySweep) = ($"{battery.Percent} %", battery.Percent * 3.6);
        BatteryState = battery.Percent switch { >= 80 => "En buen estado", >= 60 => "Gastada: dura menos que nueva", _ => "Muy gastada: conviene cambiarla" };
        BatteryDetail = $"Guarda {battery.Full / 1000.0:0.0} de los {battery.Design / 1000.0:0.0} Wh que tenía nueva" + (battery.Cycles > 0 ? $"  ·  {Format.Count(battery.Cycles, "ciclo", "ciclos")} de carga" : "");
        HasBattery = true;
        ShowCharge();
    }

    private void ShowCharge()
    {
        if (!HasBattery || Desktop.Battery() is not { } now) return;
        BatteryCharge = $"Carga: {now.Percent} %" + (now.Charging ? "  ·  enchufado" : Desktop.BatteryLeft() is { } left ? $"  ·  quedan unas {(int)left.TotalHours} h {left.Minutes} min" : "  ·  sin enchufar");
    }

    private async Task LoadHardware()
    {
        // Preguntar todas las piezas tarda la primera vez: mientras tanto sale lo que Windows ya tiene apuntado.
        if (!Services.Hardware.IsCompleted) Show(await Task.Run(() => HardwareInfo.Basic(Services.Registry)));
        Show(await Services.Hardware);
    }

    private void Show(HardwareInfo info)
    {
        Processor = info.Processor;
        ProcessorDetail = info.Cores > 0 ? $"{info.Cores} núcleos  ·  {info.Threads} hilos" : $"{info.Threads} hilos";
        GraphicsName = info.Graphics.Length > 0 ? info.Graphics : "No se ha encontrado";
        Hardware = new HardwareRow[]
        {
            new("Procesador", info.Processor), new("Memoria", info.Memory), new("Gráfica", info.Graphics),
            new("Almacenamiento", info.Storage), new("Placa base", info.Board),
            new("Sistema", $"{info.Windows} (compilación {Environment.OSVersion.Version.Build})"),
        }.Where(r => r.Text.Length > 0).ToList();
    }

    private async Task Update()
    {
        if (IsWindowMinimized) return;
        ShowTotals();
        await Task.WhenAll(ShowGraphics(), ShowProcesses());
    }

    private bool _readingGraphics;

    // La primera lectura de la gráfica le cuesta a Windows bastante más que las demás.
    private async Task ShowGraphics()
    {
        if (_readingGraphics) return;
        _readingGraphics = true;
        try
        {
            var (use, degrees, memoryUsed) = await Task.Run(() => ((_graphics ??= new()).Percent(), GraphicsMeter.Temperature(), _graphics.MemoryBytes()));
            (Graphics, GraphicsSweep) = use is { } percent ? ($"{percent} %", percent * 3.6) : ("—", 0);
            GraphicsDetail = string.Join("  ·  ", new[] { degrees is { } d ? $"{d} °C" : "Temperatura no disponible", memoryUsed > 0 ? $"{Format.Bytes(memoryUsed)} en uso" : "" }.Where(t => t.Length > 0));
        }
        finally { _readingGraphics = false; }
    }

    private async Task ShowProcesses()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var samples = await Task.Run(_processes.Sample);
            var own = samples.Where(s => s.Name.StartsWith("Axentra", StringComparison.OrdinalIgnoreCase)).ToList();
            OwnUse = $"Axentra: {own.Sum(s => s.CpuPercent ?? 0):0.0} % de procesador y {Format.Bytes(own.Sum(s => s.MemoryBytes))} de memoria, con el dock incluido.";
            ProcessItem.Sync(Top, samples.OrderByDescending(s => s.CpuPercent ?? 0).ThenByDescending(s => s.MemoryBytes).Take(6));
        }
        finally { _sampling = false; }
    }

    private void ShowTotals()
    {
        var cpu = _monitor!.CpuPercent();
        (Cpu, CpuSweep) = ($"{cpu:0} %", cpu * 3.6);
        var memory = SystemMonitor.Memory();
        (Memory, MemorySweep) = ($"{memory.Percent:0} %", memory.Percent * 3.6);
        MemoryFree = $"{Format.Bytes(memory.TotalBytes - memory.UsedBytes)} disponibles";
        MemoryDetail = $"{Format.Bytes(memory.UsedBytes)} de {Format.Bytes(memory.TotalBytes)}";
        if (WindowsDrive is { IsReady: true, TotalSize: > 0 } drive)
        {
            var used = 100.0 * (drive.TotalSize - drive.TotalFreeSpace) / drive.TotalSize;
            (Disk, DiskSweep) = ($"{used:0} %", used * 3.6);
            DiskDetail = $"{Format.Bytes(drive.AvailableFreeSpace)} libres";
            DiskTotal = $"{drive.Name.TrimEnd('\\')}  ·  {Format.Bytes(drive.TotalSize)} en total";
        }
        ShowCharge();
        OnPropertyChanged(nameof(Subtitle));
    }

    [RelayCommand] private void SmartClean() => _smartClean();
    [RelayCommand] private Task TrimMemory() => RunAsync("Liberando memoria…", async () => Status = await MemoryTrim.RunAsync());

    /// <summary>Va aparte de IsBusy para que los demás botones respondan mientras se revisa.</summary>
    [ObservableProperty] public partial bool IsReviewing { get; set; }

    [RelayCommand] private Task Review() => Review(again: false);

    private bool _checking, _reviewed;
    private (long Bytes, DateTime At) _leftovers;

    // Lo que se ha abierto desde la última revisión: se da por mirado tal como quede.
    private readonly HashSet<string> _visited = [];

    /// <summary>Se ha abierto una sección, desde su tarjeta o desde el menú.</summary>
    public void Visit(string page)
    {
        if (Checks.All(c => c.Page != page)) return;
        _visited.Add(page);
    }

    /// <param name="again">Al volver a Inicio lo que ya se sabe sigue a la vista y solo cambia si ha cambiado.</param>
    private async Task Review(bool again)
    {
        if (_checking) return;
        (_checking, IsReviewing) = (true, !again);
        try
        {
            await CheckAll(again);
            _reviewed = true;
        }
        catch (Exception e)
        {
            Services.Log.Write($"Error al revisar el PC: {e.Message}");
            (Headline, Detail) = ("No se ha podido terminar la revisión", e.Message);
        }
        finally { (_checking, IsReviewing) = (false, false); }
    }

    private async Task CheckAll(bool again)
    {
        if (!again)
        {
            (Headline, Detail, Sweep) = ("Revisando tu PC…", "Disco, archivos sobrantes, arranque y privacidad.", 0);
            foreach (var check in Checks) check.Reset();
        }

        var visited = _visited.ToHashSet();
        var notes = SharedFile.Load<ReviewNotes>(Services.ReviewFile);
        if (WindowsDrive is { IsReady: true, TotalSize: > 0 } drive)
        {
            var (state, free) = ReviewNotes.Compare(drive.AvailableFreeSpace, notes.DiskFree, drive.AvailableFreeSpace > drive.TotalSize / 10, visited.Contains(_disk.Page),
                (notes.DiskFree ?? 0) - drive.AvailableFreeSpace, drive.TotalSize / 50);
            notes.DiskFree = free;
            _disk.Set(state, $"{Format.Bytes(drive.AvailableFreeSpace)} libres de {Format.Bytes(drive.TotalSize)}.");
        }
        if (!again) Sweep = 90;
        void Advance() { if (!again) Sweep += 90; }
        await Task.WhenAll(CheckStartup(notes, visited, Advance), CheckPrivacy(notes, visited, Advance), CheckLeftovers(again, notes, visited, Advance));

        try { SharedFile.Change<ReviewNotes>(Services.ReviewFile, s => (s.Startup, s.Privacy, s.DiskFree, s.Leftovers) = (notes.Startup, notes.Privacy, notes.DiskFree, notes.Leftovers)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Write($"Error al guardar lo revisado: {e.Message}"); }
        _visited.ExceptWith(visited);

        var review = Checks.Count(c => c.NeedsReview);
        Sweep = 360.0 * (Checks.Count - review) / Checks.Count;
        Headline = review switch { 0 => "Todo en orden", 1 => "1 cosa por revisar", _ => $"{review} cosas por revisar" };
        Detail = review == 0 ? Checks.Any(c => c.IsSeen) ? "Lo que ya has revisado solo vuelve a avisar si cambia algo." : "No hay nada pendiente en lo que revisa Axentra." : "Pulsa las tarjetas marcadas para ver qué puedes hacer.";
    }

    private async Task CheckStartup(ReviewNotes notes, HashSet<string> visited, Action advance)
    {
        var programs = await Task.Run(() => Services.Startup.List().Where(e => e.Enabled).ToList());
        var entries = programs.Count;
        var startup = ReviewNotes.Compare(programs.Select(e => $"{e.Source}: {e.Name}").ToList(), notes.Startup, entries <= 6, visited.Contains(_startup.Page));
        notes.Startup = startup.Notes;
        _startup.Set(startup.State, startup.New.Count switch
        {
            1 => $"Nuevo: {Path.GetFileNameWithoutExtension(startup.New[0][(startup.New[0].IndexOf(' ') + 1)..])}.",
            > 1 => $"{startup.New.Count} programas nuevos se abren con Windows.",
            _ => null,
        } ?? entries switch
        {
            0 => "Ningún programa se abre con Windows.",
            1 => "1 programa se abre con Windows.",
            _ => $"{entries} programas se abren con Windows.",
        });
        advance();
    }

    private async Task CheckLeftovers(bool again, ReviewNotes notes, HashSet<string> visited, Action advance)
    {
        // Recorre miles de archivos: cede el paso a todo lo demás, y al volver solo se repite si se ha limpiado algo o ha pasado un rato.
        if (!again || _leftovers.At < CleaningViewModel.Cleaned || DateTime.UtcNow - _leftovers.At > TimeSpan.FromMinutes(10))
            _leftovers = (await Quiet.RunAsync(() => CleanCatalog.All.Where(t => t.SelectedByDefault && (IsAdmin || !t.NeedsAdmin)).Sum(t => Cleaner.Scan(t).Bytes)), DateTime.UtcNow);
        const long many = 500L * 1024 * 1024;
        var bytes = _leftovers.Bytes;
        var (cleanState, seenBytes) = ReviewNotes.Compare(bytes, notes.Leftovers, bytes < many, visited.Contains(_clean.Page), bytes - (notes.Leftovers ?? 0), many);
        notes.Leftovers = seenBytes;
        _clean.Set(cleanState, bytes < 1024 * 1024 ? "No hay casi nada que limpiar." : $"Puedes recuperar {Format.Bytes(bytes)}.");
        advance();
    }

    private async Task CheckPrivacy(ReviewNotes notes, HashSet<string> visited, Action advance)
    {
        var absent = await Task.Run(async () =>
        {
            var found = new List<string>();
            foreach (var tweak in TweakCatalog.Privacy.Where(t => t.Recommended))
                if (await Services.Runner.IsAvailableAsync(tweak) && !await Services.Runner.IsAppliedAsync(tweak)) found.Add(tweak.Id);
            return found;
        });
        var missing = absent.Count;
        var privacy = ReviewNotes.Compare(absent, notes.Privacy, missing == 0, visited.Contains(_privacy.Page));
        notes.Privacy = privacy.Notes;
        _privacy.Set(privacy.State, missing == 0 ? "Tienes las protecciones recomendadas."
            : missing == 1 ? "Falta 1 protección recomendada." : $"Faltan {missing} protecciones recomendadas.");
        advance();
    }

    // Limpieza se abre ya buscando: quien pulsa «Archivos sobrantes» quiere ver cuáles son.
    [RelayCommand] private void Open(string page) => (page == "limpieza" ? _smartClean : () => _go(page))();
}
