using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Una ventana abierta, en el escritorio en el que esté.</summary>
public sealed record MissionItem(OpenWindow Window, string App, Guid Desktop, ScreenRect Area, bool IsMinimized);

/// <summary>Lo que hay abierto y en qué escritorio, de una vez.</summary>
public sealed record MissionState(IReadOnlyList<VirtualDesktop> Desktops, Guid Current, IReadOnlyList<MissionItem> Items)
{
    public int CurrentIndex => Math.Max(0, Desktops.ToList().FindIndex(d => d.Id == Current));
    public IEnumerable<MissionItem> Here => On(Current);
    public IEnumerable<MissionItem> On(Guid desktop) => Items.Where(i => i.Desktop == desktop);

    /// <summary>Tarda un poco: se llama fuera del hilo de la ventana.</summary>
    public static MissionState Read(bool showsMinimized)
    {
        var (desktops, current) = (VirtualDesktops.All(), VirtualDesktops.Current);
        var known = desktops.Select(d => d.Id).ToHashSet();
        var items = new List<MissionItem>();
        foreach (var window in OpenWindows.List(everywhere: true).Where(w => w.ProcessId != Environment.ProcessId))
        {
            var isMinimized = OpenWindows.IsMinimized(window.Handle);
            if (isMinimized && !showsMinimized) continue;
            // La que Windows no sabe decir dónde está, o está en todos, sale en el que se ve.
            var desktop = desktops.Count > 1 && VirtualDesktops.Of(window.Handle) is var id && known.Contains(id) ? id : current;
            if ((isMinimized ? OpenWindows.RestoredArea(window.Handle) : OpenWindows.AreaOf(window.Handle)) is not { Width: > 0, Height: > 0 } area) continue;
            items.Add(new(window, TrayApps.NameOf(window.Path), desktop, area, isMinimized));
        }
        return new(desktops, current, items);
    }

    public bool IsSame(MissionState other) => Current == other.Current && Desktops.SequenceEqual(other.Desktops)
        && Items.Select(i => (i.Window.Handle, i.Desktop, i.IsMinimized)).OrderBy(i => i.Handle).SequenceEqual(other.Items.Select(i => (i.Window.Handle, i.Desktop, i.IsMinimized)).OrderBy(i => i.Handle));
}

/// <summary>Mission Control: una ventana en cada pantalla, con lo que hay abierto en ella, y los escritorios arriba.</summary>
public sealed class Mission
{
    /// <param name="Above">Lo que ocupa la barra de arriba.</param>
    /// <param name="Below">Lo que ocupa el dock, o la barra de cristal.</param>
    public sealed record Place(Core.Monitor Screen, double Above, double Below);

    private readonly List<MissionWindow> _windows = [];
    private readonly DispatcherTimer _look = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly nint _before = OpenWindows.Foreground;
    private readonly Dictionary<string, LazyIcon> _icons = new(StringComparer.OrdinalIgnoreCase);
    private bool _isLooking, _hasEnded;

    public MissionSettings Settings { get; private set; } = SharedFile.Load<MissionSettings>(Services.MissionFile);
    public MissionState State { get; private set; } = new([new(Guid.Empty)], Guid.Empty, []);
    /// <summary>La que se estaba usando al abrirlo.</summary>
    public nint Active { get; private set; }
    public Bitmap? Wallpaper { get; private set; }
    /// <summary>Está pasando de un escritorio a otro: las ventanas cambian de foco solas.</summary>
    public bool IsBusy { get; private set; }
    public event Action? Closed;

    public LazyIcon IconOf(string path) => _icons.TryGetValue(path, out var icon) ? icon : _icons[path] = new LazyIcon(() => IconReader.LargeForPath(path, huge: false));

    public async Task OpenAsync(IReadOnlyList<Place> places)
    {
        Active = _before;
        State = await Task.Run(() => MissionState.Read(Settings.ShowsMinimized));
        if (_hasEnded) return;
        if (State.Here.All(i => i.Window.Handle != Active)) Active = State.Here.FirstOrDefault(i => !i.IsMinimized)?.Window.Handle ?? 0; // la de más arriba
        foreach (var place in places) _windows.Add(new(this, place));
        // La del ratón, la última: se queda con el teclado.
        var pointer = Core.Monitor.Pointer;
        foreach (var window in _windows.OrderBy(w => w.Screen.Contains(pointer.X, pointer.Y)))
        {
            window.Deactivated += OnDeactivated;
            window.Show();
            window.Activate();
        }
        foreach (var window in _windows) window.Begin();
        _ = FrontKeeper.TakeFrontAsync(Main, () => _hasEnded);
        _look.Tick += (_, _) => LookAgain();
        _look.Start();
        Wallpaper = await Backdrop.PreviewAsync();
        foreach (var window in _windows) window.DrawDesktops();
    }

    private MissionWindow Main => _windows.MaxBy(w => w.Screen.Contains(Core.Monitor.Pointer.X, Core.Monitor.Pointer.Y))!;

    private async void OnDeactivated(object? sender, EventArgs e)
    {
        await Task.Delay(120); // puede haber pasado a la de otra pantalla
        if (_hasEnded || IsBusy || _windows.Any(w => w.IsActive) || KeyHook.OwnWindowIsActive) return;
        Close(0);
    }

    /// <summary>Lo que se abre o se cierra mientras tanto también cuenta.</summary>
    private async void LookAgain()
    {
        if (_isLooking || IsBusy || _hasEnded) return;
        _isLooking = true;
        try
        {
            var now = await Task.Run(() => MissionState.Read(Settings.ShowsMinimized));
            if (!IsBusy && !_hasEnded && !now.IsSame(State)) Take(now);
        }
        finally { _isLooking = false; }
    }

    private void Take(MissionState now)
    {
        State = now;
        foreach (var window in _windows) { window.DrawWindows(); window.DrawDesktops(); }
    }

    public void Choose(MissionItem item)
    {
        if (_hasEnded) return;
        OpenWindows.Activate(item.Window.Handle);
        Close(item.Window.Handle);
    }

    /// <summary>Se cierra sin elegir nada: se sigue con la de antes.</summary>
    public void Cancel()
    {
        if (_hasEnded) return;
        if (OpenWindows.IsOnScreen(_before) && !OpenWindows.IsDesktop(_before) && !VirtualDesktops.IsElsewhere(_before)) OpenWindows.Activate(_before);
        Close(_before);
    }

    private async void Close(nint chosen)
    {
        if (_hasEnded) return;
        _hasEnded = true;
        _look.Stop();
        await Task.WhenAll(_windows.Select(w => w.EndAsync(chosen)));
        foreach (var window in _windows) window.Close();
        Closed?.Invoke();
    }

    /// <summary>Sin animación: se cierra Axentra.</summary>
    public void Drop()
    {
        _hasEnded = true;
        _look.Stop();
        foreach (var window in _windows) window.Close();
    }

    private async Task DoAsync(Func<bool> work, string trouble, bool offersTasks = false)
    {
        if (IsBusy || _hasEnded) return;
        IsBusy = true;
        try
        {
            var isDone = await Task.Run(work);
            var now = await Task.Run(() => MissionState.Read(Settings.ShowsMinimized));
            Take(now);
            if (!isDone) { Services.Log.Write($"Ventanas y escritorios: {trouble}"); Tell(trouble, offersTasks); }
            _ = FrontKeeper.TakeFrontAsync(Main, () => _hasEnded);
            await Task.Delay(400); // Windows aún puede dar el foco a una de ese escritorio
            if (!_hasEnded && !_windows.Any(w => w.IsActive)) await FrontKeeper.TakeFrontAsync(Main, () => _hasEnded);
        }
        finally { IsBusy = false; }
    }

    public void Tell(string text, bool offersTasks = false) { if (_windows.Count > 0) Main.Tell(text, offersTasks); }

    public Task GoToAsync(Guid desktop) => DoAsync(() => VirtualDesktops.GoTo(desktop), "Windows no ha dejado cambiar de escritorio.");
    public Task CreateAsync() => DoAsync(() => VirtualDesktops.Create() != Guid.Empty, "Windows no ha creado el escritorio.");
    public Task RemoveAsync(Guid desktop) => DoAsync(() => VirtualDesktops.Remove(desktop), "Windows no ha quitado el escritorio.");
    public Task MoveAsync(MissionItem item, Guid desktop) => DoAsync(() =>
    {
        var isDone = VirtualDesktops.Move(item.Window.Handle, desktop);
        Services.Log.Write($"Ventanas y escritorios, pasar {item.App}: {VirtualDesktops.LastMove}");
        return isDone;
    }, $"Windows no deja mover {item.App} desde aquí.", offersTasks: true);

    public void Rename(Guid desktop, string name)
    {
        try { Settings = SharedFile.Change<MissionSettings>(Services.MissionFile, s => s.Rename(desktop, name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Tell($"No se ha podido guardar el nombre: {e.Message}"); }
        foreach (var window in _windows) window.DrawDesktops();
    }

    /// <summary>La vista de Windows, que sí puede mover cualquiera.</summary>
    public void OpenTasks()
    {
        Close(0);
        DispatcherTimer.RunOnce(() => Task.Run(Desktop.ShowTasks), TimeSpan.FromMilliseconds(260));
    }
}
