using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class NavItem(string key, string label, string icon, PageViewModel page) : ObservableObject
{
    public string Key { get; } = key;
    public string Label { get; } = label;
    public Avalonia.Media.Geometry Icon { get; } = Avalonia.Media.Geometry.Parse(icon);
    public PageViewModel Page { get; } = page;
    [ObservableProperty] public partial bool IsActive { get; set; }
}

public sealed record NavGroup(string Label, IReadOnlyList<NavItem> Items);

public partial class MainViewModel : ObservableObject
{
    public static string VersionText { get; } = $"Axentra {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)}";

    private readonly CleaningViewModel _cleaning = new();
    private readonly HomeViewModel _home;
    public IReadOnlyList<NavGroup> Groups { get; }
    public UpdateViewModel Update => UpdateViewModel.Current;
    private readonly ApplicationsViewModel _applications = new();
    private readonly ProcessesViewModel _processes = new();
    public Dialogs Dialogs => Dialogs.Current;

    [ObservableProperty] public partial PageViewModel? CurrentPage { get; set; }

    public MainViewModel()
    {
        _home = new(Go, SmartClean);
        Groups =
        [
            new("General",
            [
                new("inicio", "Inicio", Icons.Home, _home),
                new("rendimiento", "Rendimiento", Icons.Pulse, new PerformanceViewModel(name => { _processes.Search = name; Go("procesos"); })),
                new("procesos", "Procesos", Icons.Windows, _processes),
            ]),
            new("Mantenimiento",
            [
                new("limpieza", "Limpieza", Icons.Trash, _cleaning),
                new("espacio", "Espacio en disco", Icons.Drive, new SpaceViewModel(Go)),
                new("privacidad", "Privacidad", Icons.Shield, new PrivacyViewModel()),
                new("aplicaciones", "Aplicaciones", Icons.List, _applications),
                new("arranque", "Arranque", Icons.Power, new StartupViewModel()),
            ]),
            new("Personalización",
            [
                new("apariencia", "Apariencia", Icons.Screen, new AppearanceViewModel()),
                new("fecha", "Widgets", Icons.Widgets, new DateViewModel()),
                new("lanzador", "Lanzador", Icons.Grid, new LauncherViewModel()),
                new("teclado", "Teclado", Icons.Keyboard, new KeyboardViewModel()),
            ]),
            new("Axentra",
            [
                new("ajustes", "Ajustes", Icons.Gear, new SettingsViewModel()),
                new("acerca", "Acerca de", Icons.Info, new AboutViewModel()),
            ]),
        ];
    }

    public void Start(string? page)
    {
        Go(page ?? "inicio");
        _ = Update.StartAsync();
        Installation.RefreshVersion();
        // Después de actualizar, o si se cerró solo, el dock vuelve al abrir Axentra. Si no, se deshace lo que dejara a medias.
        if (Dock.DockControl.IsNeeded)
        {
            Dock.DockControl.SetLogin(); // desinstalar lo quita del arranque, y al volver a instalar tiene que seguir
            Dock.DockControl.Start();
        }
        else if (!Dock.DockControl.IsRunning) Dock.DockControl.RestoreTaskbar();
    }

    /// <summary>La ventana se ha escondido: lo que enseñaba deja de leerse.</summary>
    public void Hide() => CurrentPage?.Hide();

    /// <summary>Vuelve a salir, en la sección que se pida.</summary>
    public void Show(string? page)
    {
        CurrentPage = null;
        Go(page ?? "inicio");
    }

    // Busca enseguida, pero borrar sigue siendo cosa de quien lo mira.
    private void SmartClean()
    {
        Go("limpieza");
        _cleaning.ScanCommand.Execute(null);
    }

    /// <summary>Delante de la app que se quiere quitar, al pedirlo desde el lanzador. Aquí solo se pregunta.</summary>
    public const string Uninstall = "desinstalar:";

    private void Go(string key)
    {
        if (key.StartsWith(Uninstall, StringComparison.Ordinal)) (_applications.Wanted, key) = (key[Uninstall.Length..], "aplicaciones");
        var item = Groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Key == key) ?? Groups[0].Items[0];
        NavigateCommand.Execute(item);
    }

    // No espera a que la pantalla termine de cargar: si esperase, el menú quedaría apagado mientras tanto y se perderían clics.
    [RelayCommand]
    private void Navigate(NavItem item)
    {
        if (CurrentPage == item.Page) return;
        CurrentPage?.Hide();
        _home.Visit(item.Key);
        foreach (var other in Groups.SelectMany(g => g.Items)) other.IsActive = other == item;
        CurrentPage = item.Page;
        Permissions.Page = item.Key;
        _ = ShowAsync(item.Page);
    }

    private static async Task ShowAsync(PageViewModel page)
    {
        const int slow = 3;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { await page.ShowAsync(); }
        catch (Exception e) { Services.Log.Write($"Error al abrir {page.Title}: {e.Message}"); }
        if (System.Diagnostics.Stopwatch.GetElapsedTime(started) is { TotalSeconds: > slow } took) Services.Log.Write($"{page.GetType().Name[..^"ViewModel".Length]} ha tardado {took.TotalSeconds:0.0} s en tenerlo todo");
    }
}
