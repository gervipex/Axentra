using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using Axentra.Core;
using Axentra.Dock;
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
    private const string RunningName = "Axentra.Permiso.Abierto", Leave = "salir";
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
    public static bool Quit() => Ask(Leave);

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
    private readonly Mutex _running = new(true, RunningName);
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
        _watcher.EnableRaisingEvents = true;
        try { _hook = new(OnKey); }
        catch (InvalidOperationException e) { Services.Log.Write($"Error en las teclas: {e.Message}"); }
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
            if (what == Leave) Environment.Exit(0);
            _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _go(what);
            _window.Activate();
        });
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
