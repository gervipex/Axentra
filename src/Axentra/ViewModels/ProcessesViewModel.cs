using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

/// <summary>Una fila: un programa con todos sus procesos o, si está desplegado, uno de ellos.</summary>
/// <param name="Key">Distingue la fila aunque cambien los números.</param>
/// <param name="Members">Los procesos que cierra. Uno solo si no hay más.</param>
public sealed record ProcessRow(string Key, ProcessSample Sample, IReadOnlyList<ProcessSample> Members, bool IsChild = false, bool IsOpen = false);

public partial class ProcessItem(ProcessRow row) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Cpu), nameof(Memory), nameof(Io), nameof(Threads), nameof(File), nameof(IsGroup), nameof(Id), nameof(Turn))]
    public partial ProcessRow Row { get; set; } = row;
    public ProcessSample Sample => Row.Sample;
    public LazyIcon? Icon { get; } = row.IsChild ? null : new(() => row.Sample.Path is { } path ? IconReader.ForPath(path) : null);
    public string Initial => Name.Length == 0 ? "?" : Name[..1].ToUpperInvariant();
    public string Name => Sample.Title;
    private string FileName => Sample.Path is { } path ? System.IO.Path.GetFileName(path) : Sample.Name;
    public string File => IsGroup ? $"{FileName}  ·  {Row.Members.Count} procesos" : FileName;
    public bool IsGroup => Row.Members.Count > 1;
    public bool IsChild => Row.IsChild;
    public bool IsMain => !IsChild;
    /// <summary>La flecha apunta abajo cuando está desplegado.</summary>
    public Avalonia.Media.Geometry Turn => Row.IsOpen ? Down : Right;
    private static readonly Avalonia.Media.Geometry Down = Avalonia.Media.Geometry.Parse("M0,0 L4,4 L8,0"), Right = Avalonia.Media.Geometry.Parse("M0,0 L4,4 L0,8");
    public string Id => IsGroup ? "" : $"{Sample.Id}";
    public int Threads => Sample.Threads;
    public string Cpu => Sample.CpuPercent is { } cpu ? $"{cpu:0.0} %" : "—";
    public string Memory => Format.Bytes(Sample.MemoryBytes);
    public string Io => Format.ByteRate(Sample.BytesPerSecond);

    /// <summary>Pone la lista al día moviendo las filas que ya existen, para que no salte mientras se usa.</summary>
    public static void Sync(ObservableCollection<ProcessItem> items, IEnumerable<ProcessRow> wanted)
    {
        var index = 0;
        foreach (var row in wanted)
        {
            var at = -1;
            for (var i = index; i < items.Count; i++)
                if (items[i].Row.Key == row.Key) { at = i; break; }
            if (at < 0) items.Insert(index, new(row));
            else
            {
                if (at != index) items.Move(at, index);
                items[index].Row = row;
            }
            index++;
        }
        while (items.Count > index) items.RemoveAt(items.Count - 1);
    }
}

public partial class ProcessesViewModel : PageViewModel
{
    public override string Title => "Procesos";
    public override string Subtitle => "Todo lo que se está ejecutando ahora mismo. La flecha enseña cada proceso de un programa.";

    private readonly ProcessService _service = new();
    private readonly SystemMonitor _monitor = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private IReadOnlyList<ProcessSample> _samples = [];
    private GraphicsMeter? _graphics;
    private bool _refreshing;

    public ObservableCollection<ProcessItem> Items { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string Count { get; set; } = "—";
    [ObservableProperty] public partial string Cpu { get; set; } = "—";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasGraphics))] public partial string Graphics { get; set; } = "";
    public bool HasGraphics => Graphics.Length > 0;
    [ObservableProperty] public partial string Memory { get; set; } = "—";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanOpen), nameof(CanEnd), nameof(EndTip))] public partial ProcessItem? Selected { get; set; }
    public bool CanOpen => Selected?.Sample.Path is not null;
    public bool CanEnd => Selected is { Sample.IsProtected: false };
    public string? EndTip => Selected is { Sample.IsProtected: true } ? "Windows lo necesita para funcionar" : null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NameHeader), nameof(IdHeader), nameof(CpuHeader), nameof(MemoryHeader), nameof(IoHeader), nameof(ThreadsHeader))]
    public partial string Sort { get; set; } = "cpu";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NameHeader), nameof(IdHeader), nameof(CpuHeader), nameof(MemoryHeader), nameof(IoHeader), nameof(ThreadsHeader))]
    public partial bool Ascending { get; set; }
    public string NameHeader => Header("nombre", "Nombre");
    public string IdHeader => Header("pid", "PID");
    public string CpuHeader => Header("cpu", "CPU");
    public string MemoryHeader => Header("memoria", "Memoria");
    public string IoHeader => Header("disco", "Disco");
    public string ThreadsHeader => Header("hilos", "Hilos");
    private string Header(string key, string text) => Sort != key ? text : text + (Ascending ? " ↑" : " ↓");

    public ProcessesViewModel() => _timer.Tick += async (_, _) => { if (IsSeen) await Refresh(); };

    partial void OnSearchChanged(string value) => Rebuild();

    [RelayCommand]
    private void SortBy(string value)
    {
        // El nombre se lee mejor de la A a la Z y los números de mayor a menor; pulsar otra vez da la vuelta.
        Ascending = Sort == value ? !Ascending : value is "nombre" or "pid";
        Sort = value;
        Rebuild();
    }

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
            var graphics = Task.Run(() => (_graphics ??= new()).Percent());
            _samples = await Task.Run(_service.Sample);
            Rebuild();
            Count = $"{_samples.Count}";
            Cpu = $"{_monitor.CpuPercent():0} %";
            Memory = $"{SystemMonitor.Memory().Percent:0} %";
            Graphics = await graphics is { } percent ? $"{percent} %" : ""; // la primera vez tarda más que la lista
        }
        finally { _refreshing = false; }
    }

    private readonly HashSet<string> _open = [];

    /// <summary>Enseña u oculta los procesos de un programa.</summary>
    [RelayCommand]
    private void Unfold(ProcessItem item)
    {
        if (!item.IsGroup) return;
        if (!_open.Remove(item.Row.Key)) _open.Add(item.Row.Key);
        Rebuild();
    }

    private void Rebuild()
    {
        var search = Search.Trim();
        var found = ProcessGroup.Of(_samples).Where(g => g.Members.Any(s => s.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || s.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || s.Id.ToString().StartsWith(search)));
        var selected = Selected?.Row.Key;
        ProcessItem.Sync(Items, InOrder(found, g => g.Whole).SelectMany(g =>
        {
            // Si se busca un número, se despliega para que se vea cuál es.
            var isOpen = g.Members.Count > 1 && (_open.Contains(g.Key) || search.Length > 1 && search.All(char.IsAsciiDigit));
            var children = isOpen ? InOrder(g.Members, m => m).Select(m => new ProcessRow($"{m.Id}:{m.Created}", m, [m], IsChild: true)) : [];
            return children.Prepend(new(g.Key, g.Whole, g.Members, IsOpen: isOpen));
        }));
        // Al mover filas la lista pierde la selección.
        Selected = selected is null ? null : Items.FirstOrDefault(i => i.Row.Key == selected);
    }

    private IEnumerable<T> InOrder<T>(IEnumerable<T> all, Func<T, ProcessSample> sample)
    {
        var sorted = Sort == "nombre"
            ? all.OrderBy(s => sample(s).Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => sample(s).Id)
            : all.OrderBy(s => Sort switch
            {
                "pid" => sample(s).Id, "cpu" => sample(s).CpuPercent ?? -1, "disco" => sample(s).BytesPerSecond ?? -1, "hilos" => sample(s).Threads, _ => sample(s).MemoryBytes,
            }).ThenBy(s => sample(s).MemoryBytes);
        return Ascending ? sorted : sorted.Reverse();
    }

    [RelayCommand]
    private void OpenLocation()
    {
        if (Selected?.Sample.Path is { } path) Shell.ShowInExplorer(path);
    }

    [RelayCommand] private Task End() => EndAll(tree: false);
    [RelayCommand] private Task EndTree() => EndAll(tree: true);

    private async Task EndAll(bool tree)
    {
        if (Selected is not { Sample.IsProtected: false } item) return;
        var members = item.Row.Members;
        var targets = tree ? members.SelectMany(m => ProcessService.Tree(m, _samples)).Distinct().ToList() : members;
        var hasMore = targets.Count > members.Count;
        var names = string.Join("\n", targets.GroupBy(t => t.Title).Select(g => g.Count() == 1 ? $"•  {g.Key}" : $"•  {g.Key} ({g.Count()})"));
        if (!await Dialogs.Current.AskAsync(hasMore ? $"¿Finalizar {item.Name} y lo que ha abierto?" : $"¿Finalizar {item.Name}?",
                (hasMore ? names + "\n\n" : members.Count > 1 ? $"Se cierra el programa entero, con sus {members.Count} procesos. " : "") + "Se cierra de golpe y se pierde lo que no se haya guardado.", "Finalizar", danger: true)) return;
        (IReadOnlyList<ProcessSample> Left, bool IsDenied) result = ([], false);
        ProcessSample? again = null;
        await RunAsync($"Finalizando {item.Name}…", async () =>
        {
            var before = _samples.Select(s => (s.Id, s.Created)).ToHashSet();
            result = await Task.Run(() => ProcessService.End(targets));
            if (result.Left.Count == 0)
            {
                // Algunos se vigilan entre sí, o los abre un servicio en cuanto faltan.
                await Task.Delay(800);
                await RefreshNow();
                again = _samples.FirstOrDefault(s => s.Path is not null && s.Path == targets[0].Path && !before.Contains((s.Id, s.Created)));
                if (again is null) Status = $"{item.Name} se ha cerrado.";
            }
            Services.Log.Write(result.Left.Count > 0 ? $"No se ha podido finalizar {item.Name}: {(result.IsDenied ? "Windows no da permiso" : "no se cierra")}"
                : $"Proceso finalizado: {item.Name} ({targets.Count}){(again is null ? "" : ", y se ha vuelto a abrir")}");
        });
        if (result.IsDenied && IsNotAdmin) await Permissions.OfferAsync($"Finalizar {item.Name}");
        else if (result.Left.Count > 0)
            await Dialogs.Current.ShowAsync($"{item.Name} sigue abierto", result.IsDenied ? "Windows no deja cerrarlo ni con permisos de administrador: lo protege el propio sistema o un antivirus." : "No ha hecho caso a la orden de cerrarse. Suele pasar cuando está esperando a un disco o a un controlador; al reiniciar el PC se irá.");
        else if (again is not null)
            await Dialogs.Current.ShowAsync($"{item.Name} se ha vuelto a abrir", $"Se cerró, pero {(_samples.FirstOrDefault(s => s.Id == again.ParentId && s.Created <= again.Created)?.Title is { } opener && opener != item.Name ? $"«{opener}» lo ha abierto otra vez" : "se ha abierto otra vez solo")}. Para que no vuelva, desactívalo en Arranque o desinstálalo.");
    }

    // La lista que se estaba leyendo es de antes de cerrarlo: se lee otra.
    private async Task RefreshNow()
    {
        while (_refreshing) await Task.Delay(50);
        await Refresh();
    }
}
