using Avalonia.Media.Imaging;
using Axentra.Core;
using Axentra.Dock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class GameChoice(int number, string name) : ObservableObject
{
    public int Number { get; } = number;
    public string Name { get; } = name;
    [ObservableProperty] public partial bool IsActive { get; set; }
}

public partial class GamesViewModel : PageViewModel
{
    public override string Title => "Juegos";
    public override string Subtitle => "Los FPS y el uso del PC en letras pequeñas encima del juego.";

    // Hasta leer lo guardado no se guarda nada: los controles nacen en su mínimo y lo escribirían encima.
    private bool _loading = true;

    public IReadOnlyList<GameChoice> Designs { get; } = [new(1, "Solo FPS"), new(2, "Texto"), new(3, "Línea"), new(4, "Con gráfica")];
    public IReadOnlyList<GameChoice> Places { get; } = new[] { "Arriba a la izquierda", "Arriba en el centro", "Arriba a la derecha", "A la izquierda", "En el centro", "A la derecha", "Abajo a la izquierda", "Abajo en el centro", "Abajo a la derecha" }
        .Select((n, i) => new GameChoice(i, n)).ToList();
    [ObservableProperty] public partial Bitmap? Scene { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText), nameof(ActionText))] public partial bool IsOn { get; set; }
    public string StateText => IsOn ? "Activado" : "FPS en el juego";
    public string ActionText => IsOn ? "Desactivar" : "Activar";
    [ObservableProperty] public partial bool NeedsPermission { get; set; }
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial int Design { get; set; } = 2;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PreviewX), nameof(PreviewY))] public partial int Place { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Zoom), nameof(SizeText))] public partial int Size { get; set; } = 100;
    [ObservableProperty] public partial bool InWindows { get; set; }
    public double Zoom => Size / 100.0;
    public string SizeText => $"{Size} %";
    public Avalonia.Layout.HorizontalAlignment PreviewX => (Place % 3) switch { 0 => Avalonia.Layout.HorizontalAlignment.Left, 1 => Avalonia.Layout.HorizontalAlignment.Center, _ => Avalonia.Layout.HorizontalAlignment.Right };
    public Avalonia.Layout.VerticalAlignment PreviewY => (Place / 3) switch { 0 => Avalonia.Layout.VerticalAlignment.Top, 1 => Avalonia.Layout.VerticalAlignment.Center, _ => Avalonia.Layout.VerticalAlignment.Bottom };

    public override Task ShowAsync()
    {
        Scene ??= Artwork.Wallpaper(Artwork.Scenes[0], 960, 540);
        Load();
        return Task.CompletedTask;
    }

    private void Load()
    {
        var settings = GameSettings.Load(Services.GameFile);
        _loading = true;
        (IsOn, Design, Place, Size, InWindows) = (settings.Enabled, settings.Design, settings.Place, settings.Size, settings.InWindows);
        _loading = false;
        Mark();
        Detail = !settings.Enabled ? "Salen solos al abrir un juego. Axentra no entra en el juego ni lo modifica."
            : FramePermission.IsReady ? "Abre un juego y saldrán solos. Con Ctrl + Alt + F cambias de diseño sin salir de él."
            : settings.HasPermission ? "Falta un paso: cierra sesión en Windows y vuelve a entrar, una sola vez. Hasta entonces no saldrán los FPS."
            : "Windows todavía no deja leer los FPS. Pulsa «Dar permiso», más abajo.";
        NeedsPermission = settings.Enabled && !FramePermission.IsReady && !settings.HasPermission;
    }

    private void Mark()
    {
        foreach (var design in Designs) design.IsActive = design.Number == Design;
        foreach (var place in Places) place.IsActive = place.Number == Place;
    }

    [RelayCommand]
    private Task Toggle() => RunAsync("", async () =>
    {
        var on = !IsOn;
        if (on && !await AskPermissionAsync()) return;
        SharedFile.Change<GameSettings>(Services.GameFile, s => s.Enabled = on);
        try { await DockControl.ApplyAsync(); }
        finally { Load(); }
        Services.Log.Write(on ? "FPS en el juego activados" : "FPS en el juego desactivados");
        Status = on ? "Listo." : "Los FPS ya no saldrán en los juegos.";
    });

    [RelayCommand]
    private Task GivePermission() => RunAsync("", async () =>
    {
        if (!await AskPermissionAsync()) return;
        Load();
        Status = "Permiso dado. Cierra sesión en Windows y vuelve a entrar.";
    });

    private async Task<bool> AskPermissionAsync()
    {
        if (FramePermission.IsReady) return true;
        if (!await Dialogs.Current.AskAsync("Permiso para leer los FPS",
            "Windows solo deja leer los FPS a quien está en el grupo «Usuarios del registro de rendimiento». Axentra te añade a ese grupo y no cambia nada más. Windows te pedirá permiso ahora y después tendrás que cerrar sesión y volver a entrar una vez.", "Continuar")) return false;
        if (!await FramePermission.SetAsync(true)) { Status = "Windows no ha dado el permiso."; return false; }
        SharedFile.Change<GameSettings>(Services.GameFile, s => s.HasPermission = true);
        return true;
    }

    [RelayCommand]
    private async Task RemovePermission()
    {
        if (!await Dialogs.Current.AskAsync("¿Quitar el permiso?", "Axentra te saca del grupo de Windows que deja leer los FPS. Para volver a usarlos tendrás que darlo otra vez.", "Quitar")) return;
        await RunAsync("Quitando el permiso…", async () =>
        {
            if (!await FramePermission.SetAsync(false)) { Status = "No se ha quitado: Windows no ha dado permiso."; return; }
            SharedFile.Change<GameSettings>(Services.GameFile, s => s.HasPermission = false);
            Load();
            Status = "Permiso quitado.";
        });
    }

    [RelayCommand] private void ChooseDesign(GameChoice choice) => Design = choice.Number;
    [RelayCommand] private void ChoosePlace(GameChoice choice) => Place = choice.Number;

    partial void OnDesignChanged(int value) => Apply(s => s.Design = value);
    partial void OnPlaceChanged(int value) => Apply(s => s.Place = value);
    partial void OnSizeChanged(int value) => Apply(s => s.Size = value);
    partial void OnInWindowsChanged(bool value) => Apply(s => s.InWindows = value);

    private async void Apply(Action<GameSettings> change)
    {
        if (_loading) return;
        Mark();
        try
        {
            SharedFile.Change(Services.GameFile, change);
            if (IsOn) await DockControl.ApplyAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Status = $"No se ha podido cambiar: {e.Message}"; }
    }
}
