using System.Diagnostics;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class UpdateViewModel : ObservableObject
{
    private static readonly Version Installed = typeof(UpdateViewModel).Assembly.GetName().Version!;
    // La marca existe solo si se ha apagado la comprobación automática.
    private static readonly string OffFile = Path.Combine(Services.DataFolder, "sin-buscar-actualizaciones");

    // Va después de los campos estáticos que usa el constructor.
    public static UpdateViewModel Current { get; } = new();

    private readonly UpdateService _service = UpdateService.Create("gervipex/Axentra", Installed);
    private AvailableUpdate? _update;

    [ObservableProperty] public partial bool IsAvailable { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool ChecksOnStart { get; set; } = !File.Exists(OffFile);
    public bool IsIdle => !IsBusy;

    partial void OnChecksOnStartChanged(bool value)
    {
        try
        {
            if (value) File.Delete(OffFile);
            else
            {
                Directory.CreateDirectory(Services.DataFolder);
                File.WriteAllText(OffFile, "");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = $"No se ha podido guardar: {e.Message}"; }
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
        Message = _update is null ? "" : $"Ya está la versión {_update.Version}.";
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
            Status = IsAvailable ? Message : "Tienes la última versión.";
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
            var progress = new Progress<double>(p => { if (IsBusy) Message = $"Descargando… {p:0} %"; });
            await _service.DownloadAsync(update, UpdateService.NewFile(exe), progress);
            UpdateService.Swap(exe);
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })?.Dispose(); }
            catch
            {
                UpdateService.Undo(exe);
                throw;
            }
            Services.Log.Write($"Axentra actualizado a la versión {update.Version}");
            Environment.Exit(0);
        }
        catch (Exception e)
        {
            IsBusy = false;
            Message = $"Ya está la versión {update.Version}.";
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
