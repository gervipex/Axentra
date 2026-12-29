using System.Collections.ObjectModel;
using System.Text.Json;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public sealed class DiskHealthItem(DiskHealth disk)
{
    public string Title => disk.Title;
    public string Kind => disk.Kind;
    public string? Advice => disk.Advice;
    public string Wear => disk.WearText;
    public string Temperature => disk.TemperatureText;
    public string Hours => disk.HoursText;
    public string Errors => disk.ErrorsText;
    public string State => disk.StateText;
    public bool IsFine => disk.State == DiskState.Fine;
    public bool IsLook => disk.State == DiskState.Look;
    public bool IsBad => disk.State == DiskState.Bad;
    public string Left => disk.Left is { } left ? $"{left} %" : "";
    public double Sweep => 3.6 * (disk.Left ?? 0);
    public bool HasLeft => disk.Left is not null;
    public bool HasNoLeft => !HasLeft;
}

/// <summary>La salud de los discos. Se pregunta al abrir la sección si lo último ya es viejo.</summary>
public partial class DiskHealthViewModel : ObservableObject
{
    private static readonly TimeSpan Old = TimeSpan.FromHours(12);
    private bool _isReading;

    public ObservableCollection<DiskHealthItem> Items { get; } = [];
    [ObservableProperty] public partial bool HasItems { get; set; }
    [ObservableProperty] public partial string Note { get; set; } = "";
    /// <summary>Sin permisos Windows solo dice si están bien o mal.</summary>
    public bool NeedsAdmin => !Shell.IsAdmin;

    [RelayCommand] private Task Allow() => Permissions.OfferAsync("Ver la vida que le queda a cada disco");

    public async Task ReadAsync()
    {
        if (_isReading) return;
        _isReading = true;
        try
        {
            var notes = await Task.Run(() => SharedFile.Load<DiskNotes>(Services.DisksFile));
            Show(notes.Disks);
            if ((notes.IsFull || !Shell.IsAdmin) && DateTime.UtcNow - notes.Read < Old && notes.Read <= DateTime.UtcNow) return;
            if (Items.Count == 0) Note = "Preguntando a los discos…";
            Show((await Disks.LookAsync()).Now);
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or JsonException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Services.Log.Write($"No se ha podido leer la salud de los discos: {e.Message}");
            if (Items.Count == 0) Note = "Windows no ha contestado. Se vuelve a intentar al abrir esta sección.";
        }
        finally { _isReading = false; }
    }

    private void Show(IReadOnlyList<DiskHealth> disks)
    {
        Items.Clear();
        foreach (var disk in disks) Items.Add(new(disk));
        HasItems = Items.Count > 0;
        Note = NeedsAdmin ? "Sin permisos de administrador, Windows solo dice si están bien o van a fallar." : "Lo dice el propio disco. Lo que no da, pone «No lo dice». Axentra solo avisa si algo empeora.";
    }
}
