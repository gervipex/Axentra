using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class SpaceDrive(DriveInfo drive) : ObservableObject
{
    public string Root { get; } = drive.RootDirectory.FullName;
    public string Name { get; } = $"Disco {drive.Name.TrimEnd('\\')}";
    [ObservableProperty] public partial bool IsActive { get; set; }
}

public sealed record SpacePart(string Name, string Size, string Color);

public sealed class SpaceItem(BigThing thing)
{
    public BigThing Thing { get; } = thing;
    public string Name => Thing.Name;
    public string Size { get; } = Format.Bytes(thing.Bytes);
    public string Detail { get; } = thing.IsFolder ? $"Juego en {thing.Place}" : $"{Folder(thing.Place)} · de {thing.Changed.ToLocalTime():MMMM 'de' yyyy}";
    public Geometry Icon { get; } = Geometry.Parse(thing.Kind switch
    {
        SpaceKind.Games => "M6,6 H14 A4,4 0 0 1 18,10 V12 A2.500,2.500 0 0 1 13.500,13.500 L12.500,12.500 H7.500 L6.500,13.500 A2.500,2.500 0 0 1 2,12 V10 A4,4 0 0 1 6,6 Z M6.500,8.300 V10.700 M5.300,9.500 H7.700 M13.500,9.500 H13.700",
        SpaceKind.Videos => "M2.500,4.500 H17.500 V15.500 H2.500 Z M8.300,7.500 L12.500,10 L8.300,12.500 Z", SpaceKind.Pictures => Icons.Picture, _ => "M5,2.500 H12 L15.500,6 V17.500 H5 Z M12,2.500 V6 H15.500",
    });
    public bool IsGame => Thing.IsFolder;
    public string RemoveText => IsGame ? "Desinstalar" : "A la papelera";

    private static string Folder(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length == 0 || !path.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase)) return path;
        return string.Join(" › ", path[(home.Length + 1)..].Split('\\').Select(Folders.NameOf));
    }
}

/// <summary>Qué ocupa cada disco y qué es lo más grande. No mira nada hasta que se pide.</summary>
public partial class SpaceViewModel(Action<string> go) : PageViewModel
{
    public override string Title => "Espacio en disco";
    public override string Subtitle => "Qué llena tus discos y qué puedes quitar. Solo mira cuando se lo pides, y nada sale de tu PC.";

    private readonly Dictionary<string, SpaceReport> _reports = [];
    private CancellationTokenSource? _reading;
    private SpaceDrive? _drive;

    public ObservableCollection<SpaceDrive> Drives { get; } = [];
    public ObservableCollection<SpaceItem> Items { get; } = [];
    [ObservableProperty] public partial bool HasDrives { get; set; }
    [ObservableProperty] public partial string Headline { get; set; } = "";
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<BarPart> Bar { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<SpacePart> Parts { get; set; } = [];
    [ObservableProperty] public partial string OldText { get; set; } = "";
    [ObservableProperty] public partial string ListText { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ActionText))] public partial bool IsReading { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ActionText))] public partial bool HasReport { get; set; }
    public string ActionText => IsReading ? "Parar" : HasReport ? "Mirar otra vez" : "Mirar qué lo llena";

    private static string Downloads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public override async Task ShowAsync()
    {
        var drives = await Task.Run(() => DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true, TotalSize: > 0 }).ToList());
        if (!Drives.Select(d => d.Root).SequenceEqual(drives.Select(d => d.RootDirectory.FullName)))
        {
            Drives.Clear();
            foreach (var drive in drives) Drives.Add(new(drive));
            _drive = null;
        }
        HasDrives = Drives.Count > 1;
        if (_drive is null && Drives.Count > 0) Choose(Drives.FirstOrDefault(d => d.Root.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase)) ?? Drives[0]);
        else Show();
    }

    [RelayCommand]
    private void Choose(SpaceDrive drive)
    {
        if (drive != _drive) _reading?.Cancel();
        _drive = drive;
        foreach (var other in Drives) other.IsActive = other == drive;
        Show();
    }

    private void Show()
    {
        if (_drive is null) return;
        var report = _reports.GetValueOrDefault(_drive.Root);
        HasReport = report is not null;
        var (total, free) = Room(_drive.Root);
        Headline = $"Quedan {Format.Bytes(free)} libres de {Format.Bytes(total)}";
        if (!IsReading) Detail = total > 0 && free < total / 10 ? "Está casi lleno, y así Windows y los programas van más lentos." : report is null ? "Tarda un poco la primera vez. Puedes seguir usando el PC mientras tanto." : "Tiene sitio para ir bien.";
        Items.Clear();
        if (report is null)
        {
            // Antes de mirar solo se sabe lo ocupado.
            (Bar, Parts, OldText, ListText) = (total > 0 ? [new("PartOther", (double)(total - free) / total)] : [], [], "", "");
            return;
        }
        var kinds = report.Kinds.Where(k => k.Value > 0).OrderBy(k => k.Key).ToList();
        Bar = kinds.Select(k => new BarPart("Part" + k.Key, (double)k.Value / total)).ToList();
        Parts = kinds.Select(k => new SpacePart(NameOf(k.Key), Format.Bytes(k.Value), "Part" + k.Key)).ToList();
        foreach (var thing in report.Biggest) Items.Add(new(thing));
        ListText = Items.Count > 0 ? "Lo que más ocupa" : "No hay juegos ni archivos tuyos de más de 200 MB en este disco.";
        const long worth = 100L << 20;
        OldText = report.Old < worth ? "" : $"En Descargas hay {Format.Count(report.OldCount, "archivo", "archivos")} que no has tocado en más de un año. {(report.OldCount == 1 ? "Ocupa" : "Ocupan")} {Format.Bytes(report.Old)}.";
    }

    private static string NameOf(SpaceKind kind) => kind switch
    {
        SpaceKind.Games => "Juegos", SpaceKind.Programs => "Programas", SpaceKind.Videos => "Videos", SpaceKind.Pictures => "Fotos",
        SpaceKind.Documents => "Documentos", SpaceKind.Other => "Otros archivos", _ => "Windows y sistema",
    };

    private static (long Total, long Free) Room(string root)
    {
        try { return new DriveInfo(root) is { IsReady: true } drive ? (drive.TotalSize, drive.TotalFreeSpace) : (0, 0); }
        catch (IOException) { return (0, 0); }
    }

    [RelayCommand]
    private async Task Look()
    {
        if (IsReading) { _reading?.Cancel(); return; }
        if (_drive is not { } drive) return;
        var reading = _reading = new();
        IsReading = true;
        Detail = "Mirando…";
        var (total, free) = Room(drive.Root);
        try
        {
            var done = new TaskCompletionSource<SpaceReport>();
            // Por detrás de todo lo demás: lo que se esté usando no se entera.
            new Thread(() =>
            {
                try
                {
                    done.SetResult(DiskUse.Read(drive.Root, total, free, Downloads, DateTime.UtcNow,
                        read => Dispatcher.UIThread.Post(() => { if (IsReading) Detail = $"Mirando… {Format.Bytes(read)} de {Format.Bytes(total - free)}"; }), reading.Token));
                }
                catch (Exception e) { done.SetException(e); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Espacio" }.Start();
            _reports[drive.Root] = await done.Task;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = "No se ha podido mirar ese disco."; Services.Log.Write($"Error al mirar el disco: {e.Message}"); }
        finally
        {
            IsReading = false;
            Show();
        }
    }

    [RelayCommand] private static void Reveal(SpaceItem item) => Task.Run(() => Shell.ShowInExplorer(item.Thing.Path));
    [RelayCommand] private static void OpenDownloads() => Services.OpenFile(Downloads);

    [RelayCommand]
    private async Task Remove(SpaceItem item)
    {
        // Lo hace la página de Aplicaciones, que antes pregunta. Con algo de dentro se sabe de qué programa es la carpeta.
        if (item.IsGame) { go(MainViewModel.Uninstall + item.Thing.Path + @"\juego.exe"); return; }
        if (!await Dialogs.Current.AskAsync($"¿Mandar «{item.Name}» a la papelera?", $"Ocupa {item.Size} y está en {item.Thing.Place}.\n\nEl espacio queda libre cuando vacíes la papelera.", "A la papelera", danger: true)) return;
        await RunAsync("", async () =>
        {
            if (!await Task.Run(() => RecycleBin.Move([item.Thing.Path]))) { Status = "Windows no ha dejado quitarlo. Puede que esté abierto."; return; }
            Services.Log.Write($"A la papelera desde Espacio en disco: {item.Size}");
            foreach (var (root, report) in _reports.ToList()) _reports[root] = report with { Biggest = report.Biggest.Where(b => b != item.Thing).ToList() };
            Items.Remove(item);
            Status = "Está en la papelera. Vacíala para recuperar el espacio.";
        });
    }
}
