using System.Collections.ObjectModel;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class StartupItem : ObservableObject
{
    private readonly Action<string> _report;
    private bool _loading;

    public StartupItem(StartupEntry entry, Action<string> report)
    {
        (Entry, _report) = (entry, report);
        Load(entry.Enabled);
    }

    public StartupEntry Entry { get; }
    public string Name => Path.GetExtension(Entry.Name) is ".lnk" or ".url" ? Path.GetFileNameWithoutExtension(Entry.Name) : Entry.Name;
    public string Command => Entry.Command;
    public bool CanChange => !Entry.NeedsAdmin || Shell.IsAdmin;
    public bool ShowAdminTag => !CanChange;
    [ObservableProperty] public partial bool IsOn { get; set; }

    private void Load(bool value)
    {
        _loading = true;
        IsOn = value;
        _loading = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (_loading) return;
        try
        {
            Services.Startup.SetEnabled(Entry, value);
            Services.Log.Write($"Arranque {(value ? "activado" : "desactivado")}: {Name}");
            _report(value ? $"{Name} se abrirá con Windows." : $"{Name} ya no se abrirá con Windows.");
        }
        catch (Exception e)
        {
            _report($"No se ha podido cambiar {Name}: {e.Message}");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Load(!value));
        }
    }
}

public partial class StartupViewModel : PageViewModel
{
    public override string Title => "Arranque";
    public override string Subtitle => "Elige qué se abre al encender el PC. Apagar un programa aquí no lo desinstala.";

    public ObservableCollection<StartupItem> Items { get; } = [];
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public override Task ShowAsync() => Refresh();

    [RelayCommand]
    private Task Refresh() => RunAsync("Leyendo programas de inicio…", async () =>
    {
        var entries = await Task.Run(Services.Startup.List);
        Items.Clear();
        foreach (var entry in entries) Items.Add(new(entry, s => Status = s));
        IsEmpty = Items.Count == 0;
    });
}
