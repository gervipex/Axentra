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

public partial class PerformanceViewModel : PageViewModel
{
    public override string Title => "Rendimiento";
    public override string Subtitle => "Mira el uso en directo y ajusta cómo trabaja Windows.";

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Queue<double> _cpu = [], _memory = [];
    private SystemMonitor? _monitor;

    [ObservableProperty] public partial IReadOnlyList<double> CpuValues { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<double> MemoryValues { get; set; } = [];
    [ObservableProperty] public partial string Cpu { get; set; } = "—";
    [ObservableProperty] public partial string Memory { get; set; } = "—";
    [ObservableProperty] public partial string MemoryDetail { get; set; } = "";
    [ObservableProperty] public partial bool HasPlans { get; set; }

    public ObservableCollection<PlanItem> Plans { get; } = [];
    public IReadOnlyList<TweakItem> Items { get; }

    public PerformanceViewModel()
    {
        Items = TweakCatalog.Performance.Select(t => new TweakItem(t, s => Status = s)).ToList();
        _timer.Tick += (_, _) => Update();
    }

    public override async Task ShowAsync()
    {
        _monitor = new SystemMonitor();
        _cpu.Clear();
        _memory.Clear();
        foreach (var item in Items) item.Refresh();
        _timer.Start();
        await RunAsync("", LoadPlans);
    }

    public override void Hide() => _timer.Stop();

    private void Update()
    {
        var (cpu, memory) = (_monitor!.CpuPercent(), SystemMonitor.Memory());
        CpuValues = Push(_cpu, cpu);
        MemoryValues = Push(_memory, memory.Percent);
        Cpu = $"{cpu:0} %";
        Memory = $"{memory.Percent:0} %";
        MemoryDetail = $"{Format.Bytes(memory.UsedBytes)} de {Format.Bytes(memory.TotalBytes)}";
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
        await PowerPlans.ActivateAsync(item.Plan);
        await LoadPlans();
        Services.Log.Write($"Plan de energía: {item.Name}");
        Status = $"Plan activo: {item.Name}.";
    });

    [RelayCommand]
    private Task OptimizeDrive() => OpenTool("Optimizar la unidad C:",
        "Windows elige lo adecuado: TRIM en un SSD o desfragmentación en un disco duro. Se abre una ventana aparte con el progreso.",
        "defrag C: /O /U");

    [RelayCommand]
    private Task RepairSystem() => OpenTool("Comprobar los archivos de Windows",
        "Usa las herramientas DISM y SFC de Windows para encontrar y reparar archivos dañados. DISM puede descargar piezas de Windows Update. Puede tardar bastante; se abre una ventana aparte.",
        "DISM /Online /Cleanup-Image /RestoreHealth & sfc /scannow");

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
