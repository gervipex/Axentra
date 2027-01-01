using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using Axentra.Core;
using Axentra.Dock;
using Axentra.ViewModels;
using Axentra.Views;

namespace Axentra;

/// <summary>
/// Con permiso de administrador, cerrar la ventana la esconde: al volver a abrir Axentra sale la misma y Windows no lo pregunta otra vez hasta apagar el PC.
/// Desde fuera solo se le puede pedir que se enseñe en una sección o que se cierre.
/// </summary>
public sealed class Resident
{
    /// <summary>Para probarlo donde no hay aviso de permisos.</summary>
    public const string Argument = "--permiso";
    private const string RunningName = "Axentra.Permiso.Abierto", Quits = "salir", HandsOver = "relevo";
    private static string RequestFile => Path.Combine(Services.DataFolder, "abrir.txt");

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);
    [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(nint process);

    private static bool IsRunning
    {
        get
        {
            try
            {
                if (!Mutex.TryOpenExisting(RunningName, out var running)) return false;
                running.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException) { return true; } // es de uno con permisos
        }
    }

    /// <summary>Se lo pide a la que ya tiene permiso. Devuelve false si no hay ninguna o no contesta.</summary>
    public static bool Show(string page) => Ask(page);
    public static bool Quit() => Ask(Quits);

    /// <summary>La que ha contestado sigue ahí un momento después. Si se estaba cerrando para actualizarse, hay que abrir otra.</summary>
    public static bool Remains()
    {
        for (var i = 0; i < 30; i++)
        {
            if (!IsRunning) return false;
            Thread.Sleep(50);
        }
        return true;
    }

    /// <summary>La de este proceso; null si no tiene permiso de administrador.</summary>
    public static Resident? Current { get; private set; }

    private static bool Ask(string what)
    {
        if (!IsRunning) return false;
        const int everyone = -1;
        AllowSetForegroundWindow(everyone); // si no, Windows la dejaría detrás
        try
        {
            File.WriteAllText(RequestFile, what);
            for (var i = 0; i < 60; i++)
            {
                Thread.Sleep(50);
                if (!File.Exists(RequestFile)) return true;
            }
            File.Delete(RequestFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    private readonly MainWindow _window;
    private readonly Action<string?> _go;
    private readonly Action _hide;
    private Mutex? _running;
    private readonly FileSystemWatcher _watcher;
    private readonly KeyHook? _hook;
    private readonly KeyRouter _router = new() { WindowsKeyOpensLauncher = true };

    /// <param name="go">Enseña una sección, o la que estaba.</param>
    /// <param name="hide">Deja de leer lo que enseñaba la sección.</param>
    public Resident(MainWindow window, Action<string?> go, Action hide)
    {
        (_window, _go, _hide) = (window, go, hide);
        window.Closing += OnClosing;
        Directory.CreateDirectory(Services.DataFolder);
        _watcher = new(Services.DataFolder, Path.GetFileName(RequestFile)) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
        _watcher.Created += (_, _) => Read();
        _watcher.Changed += (_, _) => Read();
        Stay();
        Current = this;
        try { _hook = new(OnKey); }
        catch (InvalidOperationException e) { Services.Log.Write($"Error en las teclas: {e.Message}"); }
    }

    /// <summary>La pone delante desde su icono. Si estaba escondida vuelve a leer lo que enseña; si no, se queda en la misma sección.</summary>
    public static void Reveal(Window window, MainViewModel main)
    {
        var wasHidden = !window.IsVisible;
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        if (wasHidden) main.Show(null);
        window.Activate();
    }

    private void Read()
    {
        string what;
        try
        {
            what = File.ReadAllText(RequestFile).Trim();
            if (what.Length == 0) return; // todavía se está escribiendo: avisa otra vez
            File.Delete(RequestFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Dispatcher.UIThread.Post(() =>
        {
            if (what == Quits) { Presence.End(); Environment.Exit(0); }
            if (what == HandsOver) { _ = HandOverAsync(); return; }
            _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _go(what);
            _window.Activate();
        });
    }

    /// <summary>Deja de contestar por Axentra, porque va a abrirse otra.</summary>
    public void Leave()
    {
        _watcher.EnableRaisingEvents = false;
        _running?.Dispose();
        _running = null;
    }

    public void Stay()
    {
        _running ??= new(true, RunningName);
        _watcher.EnableRaisingEvents = true;
    }

    // El instalador va a cambiar el programa. Se aparta el archivo, se espera al nuevo y, si es el publicado, se abre con el permiso que ya se había dado.
    private async Task HandOverAsync()
    {
        var exe = Environment.ProcessPath!;
        try
        {
            File.Move(exe, UpdateService.OldFile(exe), overwrite: true); // al ver que no está, el instalador sigue
            Leave();
            Presence.End();
            _window.Hide();
            var published = UpdateViewModel.Current.PublishedAsync();
            await DockControl.StopAsync();
            const int seconds = 180;
            for (var i = 0; i < seconds * 4 && !IsWritten(exe); i++) await Task.Delay(250);
            if (!File.Exists(exe)) File.Move(UpdateService.OldFile(exe), exe); // se ha cancelado
            var isOpen = await published is { } sha256 && await Task.Run(() => UpdateService.StartVerified(exe, sha256, Argument));
            if (!isOpen) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{exe}\""))?.Dispose(); // sin el permiso
        }
        catch (Exception e) { Services.Log.Write($"Error al dejar paso a la versión nueva: {e.Message}"); }
        Environment.Exit(0);
    }

    private static bool IsWritten(string file)
    {
        try { using var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read); return open.Length > 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (e.CloseReason is not WindowCloseReason.WindowClosing) return; // se apaga el PC o se cierra Axentra
        e.Cancel = true;
        _window.Hide();
        _hide();
        _ = Task.Run(() =>
        {
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            using var own = System.Diagnostics.Process.GetCurrentProcess();
            EmptyWorkingSet(own.Handle);
        });
    }

    private bool _muted;

    // El dock no se entera de las teclas mientras delante hay una ventana con permisos. Esta sí, y le pasa la tecla Windows.
    private bool OnKey(int key, bool down, string name)
    {
        var (outcome, _) = _router.Handle(key, down, KeyHook.AnyModifier, KeyHook.CtrlAlt);
        if (key is not (0x5B or 0x5C)) return false;
        var isMine = OpenWindows.IsProtected(OpenWindows.Foreground);
        if (down && !_muted && isMine && DockControl.WantsWindowsKey) Task.Run(KeySender.MuteWindowsKey);
        _muted = down;
        if (outcome != KeyOutcome.OpenLauncher || !isMine || !DockControl.WantsWindowsKey) return false;
        AllowSetForegroundWindow(-1);
        KeySender.ReleaseWindowsKey((byte)key);
        Task.Run(DockControl.OpenLauncher);
        return true;
    }
}
