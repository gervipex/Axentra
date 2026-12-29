using System.Diagnostics;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>El programa que se está usando, como lo conoce el dock.</summary>
public sealed record FrontApp(nint Window, string Name, AppKind Kind, IReadOnlyList<OpenWindow> Windows, Action? OpenAnother, bool IsClosed)
{
    /// <summary>Los menús que salen junto a su nombre.</summary>
    public IReadOnlyList<MenuEntry> Menus { get; init; } = [];
    /// <summary>El mismo dibujo que tiene en el dock; null en el escritorio.</summary>
    public Avalonia.Media.Imaging.Bitmap? Icon { get; init; }
}

/// <summary>
/// Los menús de la barra de arriba. Si el programa tiene el clásico de Windows, son los suyos de verdad. Si no, los que valen en cualquiera:
/// solo atajos que significan lo mismo en todos y en español, porque Ctrl + S o Ctrl + N cambian de un programa a otro.
/// </summary>
public static class AppMenus
{
    private const byte Control = 0x11, Shift = 0x10, Alt = 0x12;

    /// <summary>Pregunta al programa: hay que llamarlo fuera del hilo de la ventana.</summary>
    public static IReadOnlyList<MenuEntry> For(FrontApp app)
    {
        // Windows no deja mandarle nada a una ventana con permisos, y a un juego no se le toca.
        if (app.IsClosed) return [];
        var own = app.Kind == AppKind.Desktop ? [] : NativeMenu.Of(app.Window);
        if (own.Count > 0) return own.Any(m => m.Text is "Ventana" or "Window") ? own : [.. own, new("Ventana", More: () => Window(app))];
        List<MenuEntry> menus = [];
        void Add(string title, Func<IReadOnlyList<MenuEntry>> more) => menus.Add(new(title, More: more));
        if (app.Kind != AppKind.Desktop) Add("Archivo", () => MenuEntry.Tidy(File(app)));
        if (app.Kind is not (AppKind.Terminal or AppKind.Desktop)) Add("Editar", () => Edit(app));
        if (app.Kind is AppKind.Browser or AppKind.Explorer) Add("Ver", () => View(app));
        if (app.Kind == AppKind.Browser)
        {
            Add("Historial", () => History(app));
            Add("Marcadores", () => Bookmarks(app));
        }
        if (app.Kind is AppKind.Explorer or AppKind.Desktop) Add("Ir", () => Go(app));
        if (app.Kind != AppKind.Desktop) Add("Ventana", () => Window(app));
        if (app.Kind is not (AppKind.Terminal or AppKind.Desktop)) Add("Ayuda", () => [Key(app, $"Ayuda de {app.Name}", "F1", 0x70)]);
        return menus;
    }

    /// <summary>El menú de su nombre.</summary>
    public static IReadOnlyList<MenuEntry> Own(FrontApp app)
    {
        if (app.Kind == AppKind.Desktop) return Go(app);
        List<MenuEntry> entries = [];
        if (app.OpenAnother is { } open) entries.Add(new("Abrir otra ventana", open));
        entries.Add(new($"Ocultar {app.Name}", () => { foreach (var w in app.Windows) DockHost.Minimize(w.Handle); }));
        entries.Add(new("Ocultar los demás", () => { foreach (var w in OpenWindows.List().Where(w => w.ProcessId != Environment.ProcessId && app.Windows.All(own => own.Handle != w.Handle))) OpenWindows.Minimize(w.Handle); }));
        entries.Add(MenuEntry.Line);
        entries.Add(new($"Cerrar {app.Name}", () => { foreach (var w in app.Windows) OpenWindows.Close(w.Handle); }));
        return entries;
    }

    private static MenuEntry Key(FrontApp app, string text, string shown, params byte[] keys) => new(text, () => Press(app.Window, keys), shown);

    private static void Press(nint window, byte[] keys)
    {
        if (OpenWindows.Foreground != window)
        {
            OpenWindows.Activate(window);
            for (var i = 0; i < 20 && OpenWindows.Foreground != window; i++) Thread.Sleep(20);
        }
        if (OpenWindows.Foreground == window) KeySender.Press(keys); // si no, se lo llevaría otro programa
    }

    private static IEnumerable<MenuEntry> File(FrontApp app)
    {
        if (app.Kind == AppKind.Browser)
        {
            yield return Key(app, "Nueva pestaña", "Ctrl+T", Control, (byte)'T');
            yield return Key(app, "Nueva ventana", "Ctrl+N", Control, (byte)'N');
            yield return MenuEntry.Line;
            yield return Key(app, "Imprimir…", "Ctrl+P", Control, (byte)'P');
            yield return MenuEntry.Line;
            yield return Key(app, "Cerrar pestaña", "Ctrl+W", Control, (byte)'W');
        }
        else if (app.OpenAnother is { } open) yield return new("Abrir otra ventana", open);
        if (app.Kind == AppKind.Explorer) yield return Key(app, "Nueva carpeta", "Ctrl+Mayús+N", Control, Shift, (byte)'N');
        yield return MenuEntry.Line;
        yield return new("Cerrar ventana", () => OpenWindows.Close(app.Window), "Alt+F4");
    }

    private static IReadOnlyList<MenuEntry> Edit(FrontApp app) =>
    [
        Key(app, "Deshacer", "Ctrl+Z", Control, (byte)'Z'), Key(app, "Rehacer", "Ctrl+Y", Control, (byte)'Y'), MenuEntry.Line,
        Key(app, "Cortar", "Ctrl+X", Control, (byte)'X'), Key(app, "Copiar", "Ctrl+C", Control, (byte)'C'), Key(app, "Pegar", "Ctrl+V", Control, (byte)'V'),
    ];

    private static IReadOnlyList<MenuEntry> View(FrontApp app)
    {
        const byte add = 0x6B, subtract = 0x6D, f5 = 0x74, f11 = 0x7A;
        MenuEntry[] zoom = app.Kind == AppKind.Browser ? [Key(app, "Acercar", "Ctrl++", Control, add), Key(app, "Alejar", "Ctrl+-", Control, subtract), Key(app, "Tamaño real", "Ctrl+0", Control, (byte)'0'), MenuEntry.Line] : [];
        return [.. zoom, Key(app, app.Kind == AppKind.Browser ? "Volver a cargar" : "Actualizar", "F5", f5), Key(app, "Pantalla completa", "F11", f11)];
    }

    private const byte Left = 0x25, Up = 0x26, Right = 0x27;

    private static IReadOnlyList<MenuEntry> History(FrontApp app) =>
    [
        Key(app, "Atrás", "Alt+←", Alt, Left), Key(app, "Adelante", "Alt+→", Alt, Right), MenuEntry.Line,
        Key(app, "Volver a abrir la pestaña cerrada", "Ctrl+Mayús+T", Control, Shift, (byte)'T'), Key(app, "Ver el historial", "Ctrl+H", Control, (byte)'H'), Key(app, "Descargas", "Ctrl+J", Control, (byte)'J'),
    ];

    private static IReadOnlyList<MenuEntry> Bookmarks(FrontApp app) =>
    [
        Key(app, "Guardar esta página", "Ctrl+D", Control, (byte)'D'), Key(app, "Mostrar u ocultar la barra", "Ctrl+Mayús+B", Control, Shift, (byte)'B'), Key(app, "Ver todos los marcadores", "Ctrl+Mayús+O", Control, Shift, (byte)'O'),
    ];

    /// <summary>El menú principal, el del logotipo.</summary>
    /// <param name="onScreen">Hace algo en el hilo de las ventanas.</param>
    public static IReadOnlyList<MenuEntry> Principal(bool isBar, Action<Action> onScreen, Action openApps, Action showTaskbar, Action close)
    {
        static MenuEntry Settings(string text, string page) => new(text, () => Process.Start(new ProcessStartInfo("explorer.exe", page))?.Dispose());
        void Remove(bool keepsLauncher)
        {
            DockControl.Save(macStyle: false, launcher: keepsLauncher);
            DockControl.SetLogin();
            onScreen(close);
        }
        return
        [
            Settings("Acerca de este equipo", "ms-settings:about"),
            MenuEntry.Line,
            Settings("Configuración del sistema…", "ms-settings:"),
            new("Preferencias de Axentra…", () => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--page apariencia") { UseShellExecute = false })?.Dispose()),
            MenuEntry.Line,
            new("Aplicaciones instaladas", () => onScreen(openApps)),
            new("Elementos recientes", More: () => RecentFiles.List().Select(f => new MenuEntry(f.Name, () => Process.Start(new ProcessStartInfo(f.Path) { UseShellExecute = true })?.Dispose())).ToList()),
            MenuEntry.Line,
            new("Forzar salida…", More: ForceQuit),
            MenuEntry.Line,
            new("Ver la barra de Windows 20 segundos", () => onScreen(showTaskbar)),
            new(isBar ? "Quitar esta barra" : "Quitar el estilo Mac", More: () => [new("Y desactivar el lanzador", () => Remove(false)), new("Y dejar el lanzador", () => Remove(true))]),
            MenuEntry.Line,
            new("Suspender", Desktop.Sleep),
            new("Reiniciar", () => Desktop.PowerOff(restart: true)),
            new("Apagar", () => Desktop.PowerOff(restart: false)),
            MenuEntry.Line,
            new("Bloquear pantalla", Desktop.Lock),
            new("Cerrar sesión", Desktop.SignOut),
        ];
    }

    // Los programas con ventana. Se pregunta con un segundo menú, porque lo que no esté guardado se pierde. El Explorador no: es también el escritorio.
    private static IReadOnlyList<MenuEntry> ForceQuit()
    {
        var shell = OpenWindows.ShellProcess;
        List<MenuEntry> open = [.. OpenWindows.List().Where(w => w.ProcessId != Environment.ProcessId && w.ProcessId != shell).GroupBy(w => w.ProcessId)
            .Select(g => (Id: g.Key, Name: NameOf(g.First())))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new MenuEntry(p.Name, More: () => [new("Se pierde lo que no esté guardado"), new($"Forzar la salida de {p.Name}", () => Force(p.Id, p.Name))]))];
        return open.Count > 0 ? open : [new("No hay programas abiertos")];
    }

    private static string NameOf(OpenWindow window)
    {
        var path = window.Path.Length > 0 ? window.Path : ProcessService.PathOf(window.ProcessId);
        return path is { Length: > 0 } && TrayApps.NameOf(path) is { Length: > 0 } name ? name : window.Title;
    }

    private static void Force(int id, string name)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            process.Kill();
            Services.Log.Write($"Salida forzada: {name}");
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // ya se había cerrado
        catch (System.ComponentModel.Win32Exception e)
        {
            // Los que tienen permisos de administrador solo los cierra el Administrador de tareas.
            Services.Log.Write($"No se ha podido forzar la salida de {name}: {e.Message}");
            Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true })?.Dispose();
        }
    }

    private static IReadOnlyList<MenuEntry> Go(FrontApp app)
    {
        static MenuEntry Folder(string name, string place) => new(name, () => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{place}\""))?.Dispose());
        static string Of(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        MenuEntry[] steps = app.Kind == AppKind.Explorer ? [Key(app, "Atrás", "Alt+←", Alt, Left), Key(app, "Adelante", "Alt+→", Alt, Right), Key(app, "Carpeta de arriba", "Alt+↑", Alt, Up), MenuEntry.Line] : [];
        return [.. steps, Folder("Este equipo", "shell:MyComputerFolder"), Folder("Escritorio", Of(Environment.SpecialFolder.DesktopDirectory)), Folder("Documentos", Of(Environment.SpecialFolder.MyDocuments)),
            Folder("Descargas", "shell:Downloads"), Folder("Imágenes", Of(Environment.SpecialFolder.MyPictures)), Folder("Música", Of(Environment.SpecialFolder.MyMusic)), Folder("Vídeos", Of(Environment.SpecialFolder.MyVideos)),
            MenuEntry.Line, Folder("Papelera", "shell:RecycleBinFolder")];
    }

    private static IReadOnlyList<MenuEntry> Window(FrontApp app)
    {
        var isMaximized = OpenWindows.IsMaximized(app.Window);
        var screens = Core.Monitor.All();
        List<MenuEntry> entries =
        [
            new("Minimizar", () => DockHost.Minimize(app.Window)),
            new(isMaximized ? "Volver a su tamaño" : "Maximizar", () => OpenWindows.Zoom(app.Window, !isMaximized)),
            MenuEntry.Line,
            new("Mitad izquierda", () => OpenWindows.PlaceInHalf(app.Window, isLeft: true)),
            new("Mitad derecha", () => OpenWindows.PlaceInHalf(app.Window, isLeft: false)),
        ];
        if (screens.Count > 1) entries.Add(new("Pasar a la otra pantalla", () => DockWindow.MoveToOther(app.Window, screens)));
        entries.Add(MenuEntry.Line);
        entries.AddRange(app.Windows.Where(w => OpenWindows.IsThere(w.Handle)).Take(12).Select(w => new MenuEntry(w.Title, () => OpenWindows.Activate(w.Handle), IsChecked: w.Handle == app.Window)));
        return MenuEntry.Tidy(entries);
    }
}
