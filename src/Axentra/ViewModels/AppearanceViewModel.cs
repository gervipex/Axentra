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

public partial class AppearanceViewModel : PageViewModel
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    public override string Title => "Apariencia";
    public override string Subtitle => "Dale a Windows un aire a Mac. No se modifica ningún archivo de Windows y se quita con un botón.";

    public static int Small => 40;
    public static int Normal => 48;
    public static int Large => 60;
    private bool _loading;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText), nameof(ActionText))] public partial bool IsOn { get; set; }
    public string StateText => IsOn ? "El estilo Mac está puesto" : "Estilo Mac";
    public string ActionText => IsOn ? "Quitar" : "Activar";
    [ObservableProperty] public partial bool TopBar { get; set; }
    [ObservableProperty] public partial bool HideTaskbar { get; set; }
    [ObservableProperty] public partial bool Zoom { get; set; }
    [ObservableProperty] public partial bool OpensWithWindows { get; set; }
    [ObservableProperty] public partial int IconSize { get; set; }
    [ObservableProperty] public partial bool IsDark { get; set; }
    [ObservableProperty] public partial bool HasOldWallpaper { get; set; }
    [ObservableProperty] public partial IReadOnlyList<SceneItem> Scenes { get; set; } = [];

    public override Task ShowAsync()
    {
        Load();
        if (Scenes.Count == 0) Scenes = Artwork.Scenes.Select(s => new SceneItem(s, Artwork.Wallpaper(s, 320, 180))).ToList();
        return Task.CompletedTask;
    }

    private void Load()
    {
        var settings = DockSettings.Load(Services.DockFile);
        _loading = true;
        IsOn = settings.Enabled && DockControl.IsRunning;
        (TopBar, HideTaskbar, Zoom, IconSize) = (settings.TopBar, settings.HideTaskbar, settings.Zoom, settings.IconSize);
        OpensWithWindows = DockControl.OpensWithWindows;
        IsDark = Desktop.IsDark(Services.Registry);
        HasOldWallpaper = settings.OriginalWallpaper is not null;
        _loading = false;
    }

    [RelayCommand]
    private Task Toggle() => RunAsync("", async () =>
    {
        try
        {
            if (IsOn)
            {
                await DockControl.StopAsync();
                DockSettings.Change(Services.DockFile, s => s.Enabled = false);
                DockControl.OpensWithWindows = false;
                Services.Log.Write("Estilo Mac quitado");
                Status = "Windows vuelve a estar como antes.";
                return;
            }
            DockSettings.Change(Services.DockFile, s => s.Enabled = true);
            DockControl.Start();
            for (var i = 0; i < 50 && !DockControl.IsRunning; i++) await Task.Delay(100);
            DockControl.OpensWithWindows = true;
            Services.Log.Write("Estilo Mac activado");
            Status = "Listo. Puedes cerrar Axentra y el dock seguirá ahí.";
        }
        finally { Load(); }
    });

    partial void OnTopBarChanged(bool value) => Apply(s => s.TopBar = value);
    partial void OnHideTaskbarChanged(bool value) => Apply(s => s.HideTaskbar = value);
    partial void OnZoomChanged(bool value) => Apply(s => s.Zoom = value);
    [RelayCommand] private void SetSize(string size) { IconSize = int.Parse(size); Apply(s => s.IconSize = IconSize); }

    private void Apply(Action<DockSettings> change)
    {
        if (_loading) return;
        DockSettings.Change(Services.DockFile, change);
        // El dock lee las opciones al abrirse.
        if (IsOn) _ = RunAsync("Aplicando…", async () =>
        {
            await DockControl.StopAsync();
            DockControl.Start();
        });
    }

    partial void OnOpensWithWindowsChanged(bool value)
    {
        if (!_loading) DockControl.OpensWithWindows = value;
    }

    [RelayCommand]
    private void SetDark(string dark)
    {
        Desktop.SetDark(Services.Registry, dark == "sí");
        IsDark = dark == "sí";
        Services.Log.Write($"Modo {(IsDark ? "oscuro" : "claro")} de Windows");
    }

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
