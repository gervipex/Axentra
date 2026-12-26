using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Axentra.Core;
using Axentra.Dock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public sealed record SceneItem(Artwork.Scene Scene, Bitmap Preview)
{
    public string Name => Scene.Name;
}

public partial class AccentItem(string name, int color) : ObservableObject
{
    public string Name { get; } = name;
    public int Color { get; } = color;
    public Avalonia.Media.IBrush Fill { get; } = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(0xFF000000 | (uint)color);
    [ObservableProperty] public partial bool IsActive { get; set; }
}

/// <summary>Un programa con icono junto al reloj, y si sale en la barra.</summary>
public partial class ActiveProgram(TrayApp app) : ObservableObject
{
    private Action<Action<DockSettings>>? _save;
    public TrayApp App { get; } = app;
    public string Id { get; } = TrayApps.IdOf(app.Path);
    public string Name => App.Name;
    public LazyIcon Icon { get; } = LazyIcon.ForTray(app, 64);
    [ObservableProperty] public partial bool IsShown { get; set; }

    public void Load(bool isShown, Action<Action<DockSettings>> save)
    {
        _save = null;
        IsShown = isShown;
        _save = save;
    }

    partial void OnIsShownChanged(bool value) => _save?.Invoke(s => s.HiddenPrograms = value ? [.. s.HiddenPrograms.Where(h => h != Id)] : [.. s.HiddenPrograms.Append(Id).Distinct()]);
}

public partial class AppearanceViewModel : PageViewModel
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    public override string Title => "Apariencia";
    public override string Subtitle => "Dale a Windows un aire a Mac, o una barra más pequeña. No se modifica ningún archivo de Windows y se quita con un botón.";

    // Hasta leer lo guardado no se guarda nada: los controles nacen en su mínimo y lo escribirían encima.
    private bool _loading = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMac), nameof(IsBar), nameof(MacAction), nameof(BarAction))] public partial bool IsOn { get; set; }
    /// <summary>El estilo puesto, o el último que lo estuvo.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMac), nameof(IsBar), nameof(MacAction), nameof(BarAction), nameof(ShowsMacOptions), nameof(ShowsBarOptions))] public partial string Style { get; set; } = DockSettings.Mac;
    public bool IsMac => IsOn && Style == DockSettings.Mac;
    public bool IsBar => IsOn && Style == DockSettings.GlassBar;
    public bool ShowsMacOptions => Style == DockSettings.Mac;
    public bool ShowsBarOptions => Style == DockSettings.GlassBar;
    public string MacAction => IsMac ? "Quitar" : "Activar";
    public string BarAction => IsBar ? "Quitar" : "Activar";
    [ObservableProperty] public partial bool TopBar { get; set; }
    [ObservableProperty] public partial bool AllScreens { get; set; }
    [ObservableProperty] public partial bool IsWithoutGlass { get; set; }
    [ObservableProperty] public partial bool HidesForWindows { get; set; }
    [ObservableProperty] public partial bool HideTaskbar { get; set; }
    [ObservableProperty] public partial bool Zoom { get; set; }
    [ObservableProperty] public partial bool MacIcons { get; set; }
    [ObservableProperty] public partial bool WindowsKey { get; set; }
    [ObservableProperty] public partial bool OpensWithWindows { get; set; }
    [ObservableProperty] public partial int IconSize { get; set; }
    [ObservableProperty] public partial int BarSize { get; set; }
    [ObservableProperty] public partial int BarClear { get; set; }
    [ObservableProperty] public partial bool BarAtLeft { get; set; }
    [ObservableProperty] public partial bool HasOldWallpaper { get; set; }
    [ObservableProperty] public partial IReadOnlyList<SceneItem> Scenes { get; set; } = [];

    /// <summary>Los abiertos ahora con icono junto al reloj.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPrograms))] public partial IReadOnlyList<ActiveProgram> ActivePrograms { get; set; } = [];
    public bool HasPrograms => ActivePrograms.Count > 0;

    public override async Task ShowAsync()
    {
        Load();
        if (Scenes.Count == 0) Scenes = Artwork.Scenes.Select(s => new SceneItem(s, Artwork.Wallpaper(s, 320, 180))).ToList();
        var apps = await Task.Run(() => TrayApps.List(Services.Registry, TrayApps.RunningPaths(), TrayApps.NameOf));
        var hidden = DockSettings.Load(Services.DockFile).HiddenPrograms;
        var known = ActivePrograms.ToDictionary(p => p.App.Path, StringComparer.OrdinalIgnoreCase);
        ActivePrograms = apps.Select(a =>
        {
            var program = known.GetValueOrDefault(a.Path) ?? new(a);
            program.Load(!hidden.Contains(program.Id), Apply);
            return program;
        }).ToList();
    }

    private void Load()
    {
        var settings = DockSettings.Load(Services.DockFile);
        _loading = true;
        (Style, IsOn) = (settings.Style, settings.Enabled);
        (TopBar, HideTaskbar, Zoom, IconSize) = (settings.TopBar, settings.HideTaskbar, settings.Zoom, settings.IconSize);
        (BarSize, BarClear, BarAtLeft) = (settings.BarTall, settings.BarClear, settings.BarAtLeft);
        (OpensWithWindows, MacIcons, WindowsKey, AllScreens, HidesForWindows) = (settings.AtLogin, settings.MacIcons, settings.WindowsKey, settings.AllScreens, settings.HidesForWindows);
        IsWithoutGlass = !Glass.IsLiquid;
        LoadColors();
        HasOldWallpaper = settings.OriginalWallpaper is not null;
        _loading = false;
    }

    [RelayCommand]
    private Task Toggle(string style) => RunAsync("", async () =>
    {
        try
        {
            var on = !IsOn || Style != style;
            var name = style == DockSettings.Mac ? "El estilo Mac" : "La barra pequeña";
            // El lanzador viene con los dos estilos; al quitarlo se pregunta, porque también sirve sin él.
            var launcher = !IsOn || DockControl.HasLauncher; // al pasar de un estilo a otro se queda como esté
            if (!on && DockControl.HasLauncher)
            {
                var also = new DialogItem("Desactivar también el lanzador") { IsSelected = true };
                if (!await Dialogs.Current.AskAsync(style == DockSettings.Mac ? "¿Quitar el estilo Mac?" : "¿Quitar la barra pequeña?", "Vuelve la barra de Windows. Si dejas el lanzador, la tecla Windows lo sigue abriendo.", "Quitar", items: [also])) return;
                launcher = !also.IsSelected;
            }
            DockControl.Save(on, launcher);
            if (on) DockSettings.Change(Services.DockFile, s => s.Style = style);
            await DockControl.ApplyAsync();
            if (!on)
            {
                Services.Log.Write($"{name}: quitado");
                Status = launcher ? "Listo. El lanzador sigue activado." : "Windows vuelve a estar como antes.";
                return;
            }
            Services.Log.Write($"{name}: activado");
            Status = $"Listo. Puedes cerrar Axentra: {char.ToLower(name[0])}{name[1..]} seguirá ahí.";
        }
        finally { Load(); }
    });

    [RelayCommand]
    private Task TurnGlassOn() => RunAsync("", async () =>
    {
        Services.Settings.Glass = true;
        if (Services.SaveSettings() is { } problem) { Status = problem; return; }
        if (Avalonia.Application.Current!.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }) Glass.Refresh(window);
        if (DockControl.IsRunning) await DockControl.ApplyAsync();
        Services.Log.Write("Cristal encendido");
        Load();
        Status = "Listo. El dock y la barra vuelven a ser transparentes.";
    });

    partial void OnTopBarChanged(bool value) => Apply(s => s.TopBar = value);
    partial void OnAllScreensChanged(bool value) => Apply(s => s.AllScreens = value);
    partial void OnHidesForWindowsChanged(bool value) => Apply(s => s.HidesForWindows = value);
    partial void OnHideTaskbarChanged(bool value) => Apply(s => s.HideTaskbar = value);
    partial void OnZoomChanged(bool value) => Apply(s => s.Zoom = value);
    partial void OnMacIconsChanged(bool value) => Apply(s => s.MacIcons = value);
    partial void OnWindowsKeyChanged(bool value)
    {
        if (_loading) return;
        // Es el mismo lanzador de su página: si no, uno diría activado y el otro no.
        SharedFile.Change<LauncherSettings>(Services.LauncherFile, s => s.Enabled = value);
        Apply(s => s.WindowsKey = value);
    }
    partial void OnIconSizeChanged(int value) => Apply(s => s.IconSize = value);
    partial void OnBarSizeChanged(int value) => Apply(s => s.BarSize = value);
    partial void OnBarClearChanged(int value) => Apply(s => s.BarClear = value);

    [RelayCommand]
    private void PlaceApps(string where)
    {
        BarAtLeft = where == "izquierda";
        Apply(s => s.BarAtLeft = BarAtLeft);
    }

    [RelayCommand]
    private void ResetBar()
    {
        var normal = new DockSettings();
        PlaceApps("centro");
        (BarSize, BarClear) = (normal.BarSize, normal.BarClear);
        Status = "La barra vuelve a ser la de siempre.";
    }

    private async void Apply(Action<DockSettings> change)
    {
        if (_loading) return;
        try
        {
            DockSettings.Change(Services.DockFile, change);
            if (IsOn) await DockControl.ApplyAsync(); // el dock lo recoge al momento, sin cerrarse
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Status = $"No se ha podido cambiar: {e.Message}"; }
    }

    partial void OnOpensWithWindowsChanged(bool value)
    {
        if (_loading) return;
        DockSettings.Change(Services.DockFile, s => s.AtLogin = value);
        DockControl.SetLogin();
    }

    private void LoadColors()
    {
        (AppsAreDark, SystemIsDark, IsAutomatic, HasOldColors) = (Colors.AppsAreDark, Colors.SystemIsDark, Colors.IsAutomatic, Colors.HasBackup);
        var before = _loading;
        _loading = true;
        (ColorsTaskbar, ColorsTitles) = (Colors.ColorsTaskbar, Colors.ColorsTitles);
        _loading = before;
        foreach (var accent in Accents) accent.IsActive = !IsAutomatic && Colors.Color is { } now && now == accent.Color;
    }

    private async void ChangeColors(string text, Action change)
    {
        if (_loading) return;
        try
        {
            await Task.Run(change);
            Services.Log.Write($"Colores de Windows: {text}");
            Status = $"{text}. Las ventanas abiertas pueden tardar un momento.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Status = $"No se ha podido cambiar: {e.Message}"; }
        LoadColors();
    }

    internal static readonly WindowsColors Colors = new(Services.Registry, Path.Combine(Services.DataFolder, "colores.json"), () => LiveSettings.Broadcast("ImmersiveColorSet"));
    public IReadOnlyList<AccentItem> Accents { get; } = WindowsColors.Accents.Select(a => new AccentItem(a.Name, a.Color)).ToList();
    [ObservableProperty] public partial bool AppsAreDark { get; set; }
    [ObservableProperty] public partial bool SystemIsDark { get; set; }
    [ObservableProperty] public partial bool IsAutomatic { get; set; }
    [ObservableProperty] public partial bool ColorsTaskbar { get; set; }
    [ObservableProperty] public partial bool ColorsTitles { get; set; }
    [ObservableProperty] public partial bool HasOldColors { get; set; }

    partial void OnColorsTaskbarChanged(bool value) => ChangeColors(value ? "Color en Inicio y la barra" : "Inicio y la barra sin color", () => Colors.SetColorsTaskbar(value));
    partial void OnColorsTitlesChanged(bool value) => ChangeColors(value ? "Color en el borde de las ventanas" : "Ventanas sin color", () => Colors.SetColorsTitles(value));
    [RelayCommand] private void SetAppsDark(string dark) => ChangeColors(dark == "sí" ? "Apps en oscuro" : "Apps en claro", () => Colors.SetAppsDark(dark == "sí"));
    [RelayCommand] private void SetSystemDark(string dark) => ChangeColors(dark == "sí" ? "Windows en oscuro" : "Windows en claro", () => Colors.SetSystemDark(dark == "sí"));
    [RelayCommand] private void SetAccent(AccentItem item) => ChangeColors($"Color {item.Name.ToLower()}", () => Colors.SetColor(item.Color));
    [RelayCommand] private void RestoreColors() => ChangeColors("Has vuelto a tus colores de antes", Colors.Restore);

    [RelayCommand]
    private void SetAutomaticAccent() => ChangeColors("Color según el fondo", () =>
    {
        Colors.SetAutomatic();
        Desktop.Wallpaper = Desktop.Wallpaper; // Windows calcula el color al poner el fondo
    });

    [RelayCommand]
    private Task CopyTaskbar() => RunAsync("Leyendo la barra de Windows…", async () =>
    {
        var pins = await Task.Run(() => TaskbarPins.Read(Services.Registry));
        if (pins.Count == 0) { Status = "No hay apps ancladas en la barra de Windows."; return; }
        DockSettings.Change(Services.DockFile, s => (s.Pinned, s.HasTaskbarPins) = ([.. pins], true));
        Services.Log.Write("Dock: apps copiadas de la barra de Windows");
        Status = $"Listo: el dock tiene ahora {(pins.Count == 1 ? "1 app" : $"{pins.Count} apps")}, en el mismo orden que tu barra.";
    });

    [RelayCommand]
    private Task SetScene(SceneItem item) => RunAsync("Poniendo el fondo…", async () =>
    {
        // Ancho y alto de la pantalla principal en píxeles.
        var file = Path.Combine(Services.DataFolder, $"fondo-{item.Scene.Id}.png");
        var picture = Artwork.Wallpaper(item.Scene, Math.Max(1280, GetSystemMetrics(0)), Math.Max(720, GetSystemMetrics(1)));
        await Task.Run(() =>
        {
            Directory.CreateDirectory(Services.DataFolder);
            picture.Save(file, new PngBitmapEncoderOptions());
            DockSettings.Change(Services.DockFile, s => s.OriginalWallpaper ??= Desktop.Wallpaper);
            Desktop.Wallpaper = file;
        });
        HasOldWallpaper = true;
        Services.Log.Write($"Fondo cambiado: {item.Name}");
        Status = $"Fondo puesto: {item.Name}.";
    });

    [RelayCommand]
    private void RestoreWallpaper()
    {
        if (DockSettings.Load(Services.DockFile).OriginalWallpaper is not { } original) return;
        Desktop.Wallpaper = original;
        DockSettings.Change(Services.DockFile, s => s.OriginalWallpaper = null);
        HasOldWallpaper = false;
        Services.Log.Write("Fondo anterior restaurado");
        Status = "Has vuelto a tu fondo de antes.";
    }
}
