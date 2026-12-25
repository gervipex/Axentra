using System.Collections.ObjectModel;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class PlanItem(PowerPlan plan) : ObservableObject
{
    public PowerPlan Plan { get; } = plan;
    public string Name => Plan.Name;
    public bool IsActive => Plan.Active;
}

public partial class CoreItem(int number) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Level), nameof(Tip))] public partial double Percent { get; set; }
    public double Level => Math.Max(2, Percent * 0.34);
    public string Tip => $"Núcleo lógico {number}: {Percent:0} %";
}

public partial class DiskItem(DriveInfo drive) : ObservableObject
{
    private readonly DiskMeter _meter = new(drive.Name);
    public string Name { get; } = $"{drive.Name.TrimEnd('\\')}  {drive.VolumeLabel}".TrimEnd();
    public string Space { get; } = $"{Format.Bytes(drive.AvailableFreeSpace)} libres de {Format.Bytes(drive.TotalSize)}";
    public double Used { get; } = 100.0 * (drive.TotalSize - drive.TotalFreeSpace) / drive.TotalSize;
    [ObservableProperty] public partial string Activity { get; set; } = "";

    public (double Read, double Write)? Sample() => _meter.Sample();
    public void Show((double Read, double Write)? speed) =>
        Activity = speed is { } s ? $"Lectura {Format.ByteRate(s.Read)}   Escritura {Format.ByteRate(s.Write)}" : "";
}

public partial class PerformanceViewModel : PageViewModel
{
    public override string Title => "Rendimiento";
    public override string Subtitle => "Procesador, memoria, red y discos en tiempo real, y ajustes para que Windows vaya más ligero.";

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Queue<double> _cpu = [], _memory = [], _down = [], _up = [];
    private CoreMeter _coreMeter = new();
    private NetworkMeter _network = new();
    private bool _sampling;
    private SystemMonitor? _monitor;

    [ObservableProperty] public partial IReadOnlyList<double> CpuValues { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<double> MemoryValues { get; set; } = [];
    [ObservableProperty] public partial string Cpu { get; set; } = "—";
    [ObservableProperty] public partial string Memory { get; set; } = "—";
    [ObservableProperty] public partial string MemoryDetail { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<double> DownValues { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<double> UpValues { get; set; } = [];
    [ObservableProperty] public partial string Down { get; set; } = "—";
    [ObservableProperty] public partial string Up { get; set; } = "—";
    [ObservableProperty] public partial string Processor { get; set; } = "";
    [ObservableProperty] public partial string Speed { get; set; } = "—";
    [ObservableProperty] public partial string CoreCount { get; set; } = "—";
    [ObservableProperty] public partial string ProcessCount { get; set; } = "—";
    [ObservableProperty] public partial string ThreadCount { get; set; } = "—";
    [ObservableProperty] public partial string HandleCount { get; set; } = "—";
    [ObservableProperty] public partial string Uptime { get; set; } = "—";
    [ObservableProperty] public partial string Available { get; set; } = "—";
    [ObservableProperty] public partial string Committed { get; set; } = "—";
    [ObservableProperty] public partial string Cache { get; set; } = "—";
    [ObservableProperty] public partial string Kernel { get; set; } = "—";
    public ObservableCollection<CoreItem> Cores { get; } = [];
    public ObservableCollection<DiskItem> Disks { get; } = [];
    [ObservableProperty] public partial bool HasPlans { get; set; }

    public ObservableCollection<PlanItem> Plans { get; } = [];
    public IReadOnlyList<TweakItem> Items { get; }

    public PerformanceViewModel()
    {
        Items = TweakCatalog.Performance.Select(t => new TweakItem(t, s => Status = s)).ToList();
        _timer.Tick += async (_, _) => await Update();
    }

    public override async Task ShowAsync()
    {
        _monitor = new SystemMonitor();
        (_coreMeter, _network) = (new(), new());
        foreach (var values in new[] { _cpu, _memory, _down, _up }) values.Clear();
        Disks.Clear();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true, TotalSize: > 0 })) Disks.Add(new(drive));
        _timer.Start();
        await Update();
        _ = LoadHardware();
        await Task.WhenAll(Items.Select(i => i.RefreshAsync()));
        await RunAsync("", LoadPlans);
    }

    public override void Hide() => _timer.Stop();

    private async Task LoadHardware()
    {
        var info = await Services.Hardware;
        Processor = info.Processor;
        Speed = info.BaseGhz > 0 ? $"{info.BaseGhz:0.00} GHz" : "—";
        CoreCount = info.Cores > 0 ? $"{info.Cores} / {info.Threads}" : $"— / {info.Threads}";
    }

    private async Task Update()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var disks = Disks.ToList();
            var (cores, network, totals, speeds) = await Task.Run(() =>
                (_coreMeter.Sample(), _network.Sample(), SystemTotals.Read(), disks.Select(d => d.Sample()).ToList()));
            var (cpu, memory) = (_monitor!.CpuPercent(), SystemMonitor.Memory());
            CpuValues = Push(_cpu, cpu);
            MemoryValues = Push(_memory, memory.Percent);
            DownValues = Push(_down, network.Down);
            UpValues = Push(_up, network.Up);
            Cpu = $"{cpu:0} %";
            Memory = $"{memory.Percent:0} %";
            MemoryDetail = $"{Format.Bytes(memory.UsedBytes)} de {Format.Bytes(memory.TotalBytes)} en uso";
            (Down, Up) = (Format.BitRate(network.Down), Format.BitRate(network.Up));
            while (Cores.Count < cores.Count) Cores.Add(new(Cores.Count + 1));
            for (var i = 0; i < cores.Count; i++) Cores[i].Percent = cores[i];
            for (var i = 0; i < disks.Count; i++) disks[i].Show(speeds[i]);
            (ProcessCount, ThreadCount, HandleCount) = ($"{totals.Processes:N0}", $"{totals.Threads:N0}", $"{totals.Handles:N0}");
            Uptime = Format.Uptime();
            Available = Format.Bytes(memory.TotalBytes - memory.UsedBytes);
            Committed = $"{Format.Bytes(totals.Committed)} / {Format.Bytes(totals.CommitLimit)}";
            Cache = Format.Bytes(totals.Cache);
            Kernel = $"{Format.Bytes(totals.Paged)} / {Format.Bytes(totals.NonPaged)}";
        }
        finally { _sampling = false; }
    }

    [RelayCommand]
    private Task TrimMemory() => RunAsync("Liberando memoria…", async () => Status = await MemoryTrim.RunAsync());

    [RelayCommand]
    private async Task RemoveAll()
    {
        var on = Items.Where(i => i.IsAvailable && i.IsOn).ToList();
        if (on.Count == 0) { Status = "No hay ningún ajuste activo."; return; }
        if (!await Dialogs.Current.AskAsync("¿Quitar todos los ajustes?", $"Windows vuelve a estar como antes de activarlos: {Format.Count(on.Count, "ajuste", "ajustes")}.", "Quitar")) return;
        await RunAsync("Quitando…", async () => Status = await TweakItem.SetAllAsync(on, false));
    }

    private static double[] Push(Queue<double> values, double value)
    {
        values.Enqueue(value);
        while (values.Count > LineChart.Capacity) values.Dequeue();
        return values.ToArray();
    }

    private async Task LoadPlans()
    {
        IReadOnlyList<PowerPlan> plans;
        try { plans = await PowerPlans.ListAsync(); }
        catch (Exception e)
        {
            // Sin la lista solo se oculta esta parte; el resto de la página sigue sirviendo.
            Services.Log.Write($"No se han podido leer los planes de energía: {e.Message}");
            plans = [];
        }
        Plans.Clear();
        foreach (var plan in plans) Plans.Add(new(plan));
        HasPlans = Plans.Count > 0;
    }

    [RelayCommand]
    private Task ActivatePlan(PlanItem item) => RunAsync("Cambiando el plan de energía…", async () =>
    {
        // Pulsar el que ya está activo lo desactiva, es decir, vuelve al equilibrado.
        var plan = !item.IsActive ? item.Plan : Plans.FirstOrDefault(p => p.Plan.Id == PowerPlans.Balanced)?.Plan ?? item.Plan;
        if (plan.Active) { Status = $"{item.Name} ya es el plan normal de Windows. Elige otro para cambiarlo."; return; }
        await PowerPlans.ActivateAsync(plan);
        await LoadPlans();
        Services.Log.Write($"Plan de energía: {plan.Name}");
        Status = $"Plan activo: {plan.Name}.";
    });

    [RelayCommand]
    private Task OptimizeDrive() => OpenTool("Optimizar la unidad C:",
        "Windows elige lo adecuado: TRIM en un SSD o desfragmentación en un disco duro. Se abre una ventana aparte con el progreso.",
        "defrag C: /O /U");

    [RelayCommand]
    private Task RepairSystem() => OpenTool("Comprobar los archivos de Windows",
        "Usa las herramientas DISM y SFC de Windows para encontrar y reparar archivos dañados. DISM puede descargar piezas de Windows Update. Puede tardar bastante; se abre una ventana aparte.",
        "DISM /Online /Cleanup-Image /RestoreHealth & sfc /scannow");

    private static readonly UpdatePolicies Policies = new(Services.Registry, Path.Combine(Services.DataFolder, "directivas-actualizacion.json"));
    [ObservableProperty] public partial bool HasOldPolicies { get; set; } = Policies.HasBackup;

    [RelayCommand]
    private async Task CheckUpdates()
    {
        const string title = "Windows Update";
        var found = await Task.Run(Policies.Read);
        var others = found.Others.Count == 0 ? "" : $"\n\nTambién hay otras directivas de Windows Update, que Axentra no toca: {string.Join(", ", found.Others)}.";
        Services.Log.Write($"Windows Update: bloquean {string.Join(", ", found.Blocking.DefaultIfEmpty("ninguna"))}; otras {string.Join(", ", found.Others.DefaultIfEmpty("ninguna"))}; administrado {found.IsManaged}");
        if (found.IsManaged)
        {
            await Dialogs.Current.ShowAsync(title, "Este PC lo administra una empresa o un colegio, así que esas opciones las decide su equipo de informática. Axentra no las cambia." + others);
            return;
        }
        if (found.Blocking.Count == 0)
        {
            await Dialogs.Current.ShowAsync(title, "No está puesta ninguna de las directivas que suelen bloquear «Obtén las últimas actualizaciones»." + others);
            return;
        }
        var list = $"La bloquean estas directivas, que suelen dejar otros programas de optimización: {string.Join(", ", found.Blocking)}.{others}";
        if (!IsAdmin) { await Dialogs.Current.ShowAsync(title, list + "\n\nPara quitarlas, reinicia Axentra con permisos."); return; }
        if (!await Dialogs.Current.AskAsync(title, list + "\n\nAxentra guarda una copia y las quita. Después reinicia el PC.", "Quitar el bloqueo")) return;
        await RunAsync("Quitando el bloqueo…", async () =>
        {
            await Task.Run(Policies.Unlock);
            HasOldPolicies = Policies.HasBackup;
            Status = "Bloqueo quitado. Reinicia el PC para verlo en Windows Update.";
        });
    }

    [RelayCommand]
    private Task RestorePolicies() => RunAsync("Volviendo a poner las directivas…", async () =>
    {
        await Task.Run(Policies.Restore);
        HasOldPolicies = Policies.HasBackup;
        Services.Log.Write("Windows Update: directivas repuestas");
        Status = "Windows Update vuelve a estar como antes. Reinicia el PC.";
    });

    private async Task OpenTool(string title, string message, string command)
    {
        if (!await Dialogs.Current.AskAsync(title, message, "Abrir")) return;
        try
        {
            Shell.OpenAdminConsole(command);
            Services.Log.Write($"Herramienta abierta: {title}");
        }
        catch (System.ComponentModel.Win32Exception) { Status = "No se ha abierto: has cancelado el permiso de Windows."; }
    }
}

public static class MemoryTrim
{
    public static async Task<string> RunAsync()
    {
        var bytes = await Task.Run(ProcessService.TrimMemory);
        Services.Log.Write($"Memoria liberada: {Format.Bytes(bytes)}");
        return bytes < 10L * 1024 * 1024 ? "No había memoria que liberar."
            : $"{Format.Bytes(bytes)} libres de más. Los programas volverán a pedir la que necesiten.";
    }
}
