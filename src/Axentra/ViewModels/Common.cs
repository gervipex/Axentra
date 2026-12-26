using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public abstract partial class PageViewModel : ObservableObject
{
    public abstract string Title { get; }
    public abstract string Subtitle { get; }
    public static bool IsAdmin => Core.Shell.IsAdmin;
    public static bool IsNotAdmin => !IsAdmin;

    /// <summary>Aviso breve de la parte de abajo. Se quita solo cuando no hay nada en marcha.</summary>
    [ObservableProperty] public partial string Status { get; set; } = "";

    partial void OnStatusChanged(string value)
    {
        if (value.Length > 0) DispatcherTimer.RunOnce(() => { if (!IsBusy && Status == value) Status = ""; }, TimeSpan.FromSeconds(7));
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))] public partial bool IsBusy { get; set; }
    public bool IsIdle => !IsBusy;

    /// <summary>Hay a quién enseñárselo: con la ventana minimizada o tapada, medir solo gastaría.</summary>
    protected static bool IsSeen => !OperatingSystem.IsWindows() || Avalonia.Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }
        || window.TryGetPlatformHandle() is not { } handle || Core.OpenWindows.IsSeen(handle.Handle);

    public virtual Task ShowAsync() => Task.CompletedTask;
    public virtual void Hide() { }

    /// <summary>Ejecuta una acción mostrando el progreso y explicando el fallo si lo hay.</summary>
    protected async Task RunAsync(string busyText, Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = busyText;
        try
        {
            await action();
            if (Status == busyText) Status = "";
        }
        catch (Exception e)
        {
            Status = "";
            Services.Log.Write($"Error en {Title}: {e.Message}");
            await Dialogs.Current.ShowAsync("No se ha podido completar", Explain(e));
        }
        finally { IsBusy = false; }
    }

    private static string Explain(Exception e) => e is UnauthorizedAccessException or System.Security.SecurityException
        ? "Windows ha denegado el acceso. Prueba a reiniciar Axentra como administrador."
        : e.Message;
}

public partial class DialogItem(string text) : ObservableObject
{
    public string Text { get; } = text;
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>Diálogo único de la ventana principal.</summary>
public partial class Dialogs : ObservableObject
{
    public static Dialogs Current { get; } = new();

    private TaskCompletionSource<bool>? _answer;

    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial string AcceptText { get; set; } = "";
    [ObservableProperty] public partial string CancelText { get; set; } = "";
    [ObservableProperty] public partial bool HasCancel { get; set; }
    [ObservableProperty] public partial bool IsDanger { get; set; }
    public ObservableCollection<DialogItem> Items { get; } = [];

    public Task ShowAsync(string title, string message) => OpenAsync(title, message, "Entendido", null, false, []);

    public Task<bool> AskAsync(string title, string message, string accept, bool danger = false, IEnumerable<DialogItem>? items = null) =>
        OpenAsync(title, message, accept, "Cancelar", danger, items ?? []);

    private async Task<bool> OpenAsync(string title, string message, string accept, string? cancel, bool danger, IEnumerable<DialogItem> items)
    {
        while (_answer is { } open) await open.Task; // espera a que se cierre el anterior
        var answer = _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (Title, Message, AcceptText, CancelText, HasCancel, IsDanger) = (title, message, accept, cancel ?? "", cancel is not null, danger);
        Items.Clear();
        foreach (var item in items) Items.Add(item);
        IsOpen = true;
        return await answer.Task;
    }

    [RelayCommand] private void Accept() => Close(true);
    [RelayCommand] private void Cancel() => Close(false);

    private void Close(bool result)
    {
        var answer = _answer;
        _answer = null;
        IsOpen = false;
        answer?.TrySetResult(result);
    }
}

/// <summary>Los interruptores que necesitan permisos siguen respondiendo: explican qué falta y lo ofrecen.</summary>
public static class Permissions
{
    /// <summary>Sección abierta, para volver a ella después de reiniciar.</summary>
    public static string Page { get; set; } = "inicio";

    public static async Task OfferAsync(string action)
    {
        if (await Dialogs.Current.AskAsync("Hacen falta permisos", $"{action} necesita permisos de administrador. Axentra se cerrará y se volverá a abrir en esta misma sección.",
                "Reiniciar con permisos") && Services.RestartAsAdmin(Page)) Environment.Exit(0);
    }
}
