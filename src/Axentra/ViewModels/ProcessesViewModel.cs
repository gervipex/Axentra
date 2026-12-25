using System.Collections.ObjectModel;
using Avalonia.Threading;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class ProcessItem(ProcessSample sample) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Cpu), nameof(Memory))]
    public partial ProcessSample Sample { get; set; } = sample;
    public string Name => Sample.Name;
    public string Detail => $"PID {Sample.Id}";
    public string Cpu => Sample.CpuPercent is { } cpu ? $"{cpu:0.0} %" : "—";
    public string Memory => Format.Bytes(Sample.MemoryBytes);
    public bool CanEnd => !Sample.IsProtected;
    public bool IsProtected => Sample.IsProtected;
}

public partial class ProcessesViewModel : PageViewModel
{
    public override string Title => "Procesos";
    public override string Subtitle => "Lo que está funcionando ahora mismo. Los procesos esenciales de Windows no se pueden cerrar.";

    private readonly ProcessService _service = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private IReadOnlyList<ProcessSample> _samples = [];
    private bool _refreshing;

    public ObservableCollection<ProcessItem> Items { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string Sort { get; set; } = "memoria";
    [ObservableProperty] public partial string Count { get; set; } = "";

    public ProcessesViewModel() => _timer.Tick += async (_, _) => await Refresh();

    partial void OnSearchChanged(string value) => Rebuild();
    partial void OnSortChanged(string value) => Rebuild();
    [RelayCommand] private void SortBy(string value) => Sort = value;

    public override async Task ShowAsync()
    {
        _timer.Start();
        await Refresh();
    }

    public override void Hide() => _timer.Stop();

    private async Task Refresh()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            _samples = await Task.Run(_service.Sample);
            Rebuild();
        }
        finally { _refreshing = false; }
    }

    private void Rebuild()
    {
        var search = Search.Trim();
        var wanted = _samples.Where(s => s.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase));
        wanted = Sort switch
        {
            "cpu" => wanted.OrderByDescending(s => s.CpuPercent ?? -1).ThenByDescending(s => s.MemoryBytes),
            "nombre" => wanted.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Id),
            _ => wanted.OrderByDescending(s => s.MemoryBytes),
        };
        // Se actualizan las filas existentes para que la lista no salte mientras se usa.
        var index = 0;
        foreach (var sample in wanted)
        {
            var at = -1;
            for (var i = index; i < Items.Count; i++)
                if (Items[i].Sample.Id == sample.Id && Items[i].Name == sample.Name) { at = i; break; }
            if (at < 0) Items.Insert(index, new(sample));
            else
            {
                if (at != index) Items.Move(at, index);
                Items[index].Sample = sample;
            }
            index++;
        }
        while (Items.Count > index) Items.RemoveAt(Items.Count - 1);
        Count = $"{index} procesos";
    }

    [RelayCommand]
    private async Task End(ProcessItem item)
    {
        if (!await Dialogs.Current.AskAsync($"¿Cerrar {item.Name}?",
                "Se cerrará de golpe y perderás lo que no hayas guardado en ese programa.", "Cerrar proceso", danger: true)) return;
        await RunAsync($"Cerrando {item.Name}…", async () =>
        {
            await Task.Run(() => ProcessService.End(item.Sample));
            Services.Log.Write($"Proceso cerrado: {item.Name}");
            Status = $"{item.Name} se ha cerrado.";
            await Refresh();
        });
    }
}
