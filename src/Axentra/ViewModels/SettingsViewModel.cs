using System.Diagnostics;
using Avalonia;
using Avalonia.Styling;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class SettingsViewModel : PageViewModel
{
    public override string Title => "Ajustes";
    public override string Subtitle => "El aspecto de Axentra, las actualizaciones y cómo volver atrás.";

    public UpdateViewModel Update => UpdateViewModel.Current;
    [ObservableProperty] public partial string Theme { get; set; } = Services.Settings.Theme;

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

    [RelayCommand]
    private Task RestorePoint() => RunAsync("Creando un punto de restauración…", async () =>
    {
        if (!IsAdmin) { Status = "Reinicia Axentra como administrador para crear un punto de restauración."; return; }
        // Windows no crea más de un punto cada 24 horas y no avisa con un error: se comprueba si aparece uno nuevo.
        var result = await Shell.PowerShellAsync(
            "$a=@(Get-ComputerRestorePoint).Count;$m=(@(Get-ComputerRestorePoint)|Measure-Object SequenceNumber -Maximum).Maximum;" +
            "Checkpoint-Computer -Description 'Axentra' -RestorePointType MODIFY_SETTINGS -WarningAction SilentlyContinue;" +
            "$n=(@(Get-ComputerRestorePoint)|Measure-Object SequenceNumber -Maximum).Maximum;if($n -gt $m){'NUEVO'}else{'RECIENTE'}", 300);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("Windows no ha podido crearlo. Comprueba que la protección del sistema esté activada en la unidad C:.");
        var created = result.Output.Contains("NUEVO");
        if (created) Services.Log.Write("Punto de restauración creado");
        Status = created ? "Punto de restauración creado." : "Ya había un punto de restauración de las últimas 24 horas y Windows no ha creado otro.";
    });

    [RelayCommand]
    private async Task RevertAll()
    {
        var changed = TweakCatalog.All.Where(Services.Tweaks.HasBackup).ToList();
        if (changed.Count == 0) { Status = "Axentra no ha cambiado ningún ajuste."; return; }
        var pending = changed.Where(t => IsAdmin || !t.NeedsAdmin).ToList();
        if (pending.Count == 0) { Status = "Los ajustes cambiados necesitan permisos. Reinicia Axentra como administrador."; return; }
        if (!await Dialogs.Current.AskAsync("¿Deshacer los ajustes?",
                $"Privacidad, Rendimiento y Teclado vuelven a como estaban antes de usar Axentra ({Format.Count(pending.Count, "ajuste", "ajustes")}).", "Deshacer")) return;
        await RunAsync("Deshaciendo…", () =>
        {
            foreach (var tweak in pending) Services.Tweaks.Revert(tweak);
            Services.Log.Write($"Ajustes deshechos: {pending.Count}");
            Status = pending.Count == changed.Count ? "Todo ha vuelto a como estaba."
                : $"Hecho, menos {Format.Count(changed.Count - pending.Count, "ajuste que necesita", "ajustes que necesitan")} permisos de administrador.";
            return Task.CompletedTask;
        });
    }

    [RelayCommand]
    private void OpenLog()
    {
        if (!File.Exists(Services.Log.FilePath)) { Status = "Todavía no hay nada en el registro."; return; }
        Process.Start(new ProcessStartInfo(Services.Log.FilePath) { UseShellExecute = true })?.Dispose();
    }
}
