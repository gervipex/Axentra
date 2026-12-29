using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class AccentChoice(AccentColor color) : ObservableObject
{
    public AccentColor Color { get; } = color;
    public IBrush Fill { get; } = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(color.Light);
    [ObservableProperty] public partial bool IsActive { get; set; }
}

public partial class SettingsViewModel : PageViewModel
{
    public override string Title => "Ajustes";
    public override string Subtitle => "El aspecto de Axentra, las actualizaciones y cómo volver atrás.";

    public UpdateViewModel Update => UpdateViewModel.Current;
    [ObservableProperty] public partial string Theme { get; set; } = Services.Settings.Theme;

    [ObservableProperty] public partial bool IsGlass { get; set; } = Services.Settings.Glass;
    public static string GlassText => "Cristal líquido en el dock, la barra, los paneles y la ventana de Axentra. La ventana deja ver lo que tiene detrás si Windows tiene encendidos sus efectos de transparencia; si no, enseña tu fondo de escritorio.";

    partial void OnIsGlassChanged(bool value) => _ = RunAsync("", async () =>
    {
        Services.Settings.Glass = value;
        Status = Services.SaveSettings() ?? "";
        if (Application.Current!.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }) Glass.Refresh(window);
        // El dock lee el estilo al abrirse.
        if (Dock.DockControl.IsRunning) await Dock.DockControl.ApplyAsync();
    });

    public IReadOnlyList<AccentChoice> Accents { get; } = Axentra.Accents.All.Select(a => new AccentChoice(a) { IsActive = a.Id == Services.Settings.Accent }).ToList();

    [RelayCommand]
    private Task ChooseAccent(AccentChoice choice) => SetAccentAsync(choice.Color.Id);

    [ObservableProperty] public partial bool IsWallpaperAccent { get; set; } = WallpaperAccent.IsOn;

    /// <summary>Pulsarlo otra vez vuelve a mirar el fondo, por si es uno animado y se ha cambiado.</summary>
    [RelayCommand] private Task ChooseWallpaperAccent() => SetAccentAsync(WallpaperAccent.Id);

    private Task SetAccentAsync(string id) => RunAsync("", async () =>
    {
        foreach (var accent in Accents) accent.IsActive = accent.Color.Id == id;
        IsWallpaperAccent = id == WallpaperAccent.Id;
        if (IsWallpaperAccent) await WallpaperAccent.CheckAsync(isFresh: true);
        Services.Settings.Accent = id;
        Axentra.Accents.Apply(id);
        Status = Services.SaveSettings() ?? "";
        if (Dock.DockControl.IsRunning) await Dock.DockControl.ApplyAsync();
    });

    [ObservableProperty] public partial bool IsMacFont { get; set; } = Services.Settings.MacFont;

    [RelayCommand]
    private Task ChooseFont(string font) => RunAsync("", async () =>
    {
        Services.Settings.MacFont = IsMacFont = font == "mac";
        ApplyFont();
        Status = Services.SaveSettings() ?? "";
        if (Dock.DockControl.IsRunning) await Dock.DockControl.ApplyAsync();
    });

    /// <summary>Pone la letra elegida en todas las ventanas de este proceso.</summary>
    public static void ApplyFont()
    {
        const string key = "ContentControlThemeFontFamily", windows = "Segoe UI Variable Text, Segoe UI, $Default";
        var wanted = new FontFamily(Services.Settings.MacFont ? $"fonts:Inter#Inter, {windows}" : windows);
        if (!Equals(Application.Current!.Resources[key], wanted)) Application.Current.Resources[key] = wanted;
    }

    public static void ApplyTheme(string theme) => Application.Current!.RequestedThemeVariant = theme switch
    {
        "claro" => ThemeVariant.Light,
        "oscuro" => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    [RelayCommand]
    private void ChooseTheme(string theme)
    {
        Theme = theme;
        ApplyTheme(theme);
        Services.Settings.Theme = theme;
        Status = Services.SaveSettings() ?? "";
    }

    public static string AdminText => IsAdmin ? "Ya lo has dado y vale hasta que apagues el PC. Al cerrar la ventana, Axentra se queda esperando para no volver a preguntar."
        : "Axentra se abre sin ellos y los pide solo cuando una opción los necesita. Aquí se los puedes dar para todo, y valen hasta que apagues el PC.";

    [RelayCommand] private static void DropPermissions() => Environment.Exit(0);

    [RelayCommand]
    private static void GetPermissions()
    {
        if (Services.RestartAsAdmin("ajustes")) Environment.Exit(0);
    }

    [RelayCommand]
    private async Task RestorePoint()
    {
        if (!IsAdmin) { await Permissions.OfferAsync("Crear un punto de restauración"); return; }
        await RunAsync("Creando un punto de restauración…", async () => Status = await RestorePoints.CreateAsync());
    }

    [RelayCommand]
    private async Task RevertAll()
    {
        var changed = TweakCatalog.All.Where(Services.Runner.HasBackup).ToList();
        if (changed.Count == 0) { Status = "Axentra no ha cambiado ningún ajuste."; return; }
        var pending = changed.Where(t => IsAdmin || !t.NeedsAdmin).ToList();
        if (pending.Count == 0) { await Permissions.OfferAsync("Deshacer estos ajustes"); return; }
        if (!await Dialogs.Current.AskAsync("¿Deshacer los ajustes?",
                $"Privacidad, Rendimiento y Teclado vuelven a como estaban antes de usar Axentra ({Format.Count(pending.Count, "ajuste", "ajustes")}).", "Deshacer")) return;
        await RunAsync("Deshaciendo…", async () =>
        {
            await Task.Run(async () => { foreach (var tweak in pending) await Services.Runner.RevertAsync(tweak); });
            Services.Log.Write($"Ajustes deshechos: {pending.Count}");
            Status = pending.Count == changed.Count ? "Todo ha vuelto a como estaba."
                : $"Hecho, menos {Format.Count(changed.Count - pending.Count, "ajuste que necesita", "ajustes que necesitan")} permisos de administrador.";
        });
    }

    [RelayCommand]
    private void OpenLog()
    {
        if (!File.Exists(Services.Log.FilePath)) { Status = "Todavía no hay nada en el registro."; return; }
        Process.Start(new ProcessStartInfo(Services.Log.FilePath) { UseShellExecute = true })?.Dispose();
    }
}
