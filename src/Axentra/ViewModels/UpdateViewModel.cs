using System.Diagnostics;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class UpdateViewModel : ObservableObject
{
    private static readonly Version Installed = typeof(UpdateViewModel).Assembly.GetName().Version!;

    // Va después de los campos estáticos que usa el constructor.
    public static UpdateViewModel Current { get; } = new();

    private readonly UpdateService _service = UpdateService.Create("gervipex/Axentra", Installed);
    private AvailableUpdate? _update;

    [ObservableProperty] public partial bool IsAvailable { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool IsDownloading { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool ChecksOnStart { get; set; } = Services.Settings.CheckUpdatesOnStart;
    public bool IsIdle => !IsBusy;

    partial void OnChecksOnStartChanged(bool value)
    {
        Services.Settings.CheckUpdatesOnStart = value;
        Status = Services.SaveSettings() ?? "";
    }

    public async Task StartAsync()
    {
        await UpdateService.RemoveOldAsync(Environment.ProcessPath!);
        if (!ChecksOnStart) return;
        // Sin internet la app funciona igual, así que al abrir no se avisa del fallo.
        try { await Find(); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    private async Task Find()
    {
        _update = await _service.CheckAsync(Installed);
        IsAvailable = _update is not null;
        ShowReady();
    }

    private void ShowReady() => (Title, Message) = _update is null ? ("", "") : ("Nueva versión", $"Axentra {_update.Version} está lista.");

    /// <summary>La huella de la versión que se está instalando, si es la última publicada.</summary>
    public async Task<string?> PublishedAsync()
    {
        try { return (await _service.CheckAsync(Installed))?.Sha256; }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    [RelayCommand]
    private async Task Check()
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = "Buscando…";
        try
        {
            await Find();
            Status = IsAvailable ? $"Ya está la versión {_update!.Version}." : "Tienes la última versión.";
        }
        catch (Exception e) { Status = $"No se ha podido comprobar. {Explain(e)}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task Install()
    {
        if (IsBusy || _update is not { } update) return;
        if (!await Dialogs.Current.AskAsync($"¿Actualizar a la versión {update.Version}?",
                $"Se descargan {Format.Bytes(update.Bytes)} y Axentra se vuelve a abrir. Tus ajustes se conservan.", "Actualizar")) return;
        IsBusy = true;
        var exe = Environment.ProcessPath!;
        try
        {
            (Title, Message, IsDownloading, Progress) = ("Actualizando", "Descargando… 0 %", true, 0);
            var progress = new Progress<double>(p => { if (IsDownloading) (Progress, Message) = (p, $"Descargando… {p:0} %"); });
            await _service.DownloadAsync(update, UpdateService.NewFile(exe), progress);
            Message = "Un momento, se vuelve a abrir.";
            await Dock.DockControl.StopAsync(); // usa el mismo archivo; la versión nueva lo vuelve a abrir
            UpdateService.Swap(exe);
            // La nueva hereda el permiso de administrador. Si esta siguiera atendiendo, le contestaría que ya está abierta y se cerrarían las dos.
            Resident.Current?.Leave();
            try { if (!UpdateService.StartVerified(exe, update.Sha256, Resident.Current is null ? "" : Resident.Argument)) throw new InvalidDataException("La versión nueva no ha llegado bien. Vuelve a intentarlo."); }
            catch
            {
                Resident.Current?.Stay();
                UpdateService.Undo(exe);
                throw;
            }
            Services.Log.Write($"Axentra actualizado a la versión {update.Version}");
            Environment.Exit(0);
        }
        catch (Exception e)
        {
            if (Dock.DockControl.IsNeeded) Dock.DockControl.Start();
            (IsBusy, IsDownloading) = (false, false);
            ShowReady();
            Services.Log.Write($"Error al actualizar: {e.Message}");
            await Dialogs.Current.ShowAsync("No se ha podido actualizar", Explain(e) + " Sigues con la versión que tenías.");
        }
    }

    private static string Explain(Exception e) => e switch
    {
        HttpRequestException or OperationCanceledException => "Revisa tu conexión a internet y vuelve a intentarlo.",
        UnauthorizedAccessException => "Windows no deja escribir en la carpeta de Axentra. Muévelo a otra carpeta, por ejemplo Documentos.",
        _ => e.Message,
    };
}
