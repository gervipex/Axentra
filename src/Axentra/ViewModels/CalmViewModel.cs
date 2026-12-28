using System.Collections.ObjectModel;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Axentra.ViewModels;

/// <summary>Un programa abierto que se puede calmar.</summary>
public partial class CalmItem : ObservableObject
{
    private readonly bool _isReady;

    public CalmItem(string path, bool allows)
    {
        (Path, Name, Icon) = (path, TrayApps.NameOf(path), new(() => IconReader.ForPath(path)));
        Allows = allows;
        _isReady = true;
    }

    public string Path { get; }
    public string Name { get; }
    public LazyIcon Icon { get; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(State))] public partial bool IsCalm { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(State))] public partial bool Allows { get; set; }
    public string State => !Allows ? "Siempre normal" : IsCalm ? "En calma: gasta menos hasta que vuelvas a él" : "Normal";

    partial void OnAllowsChanged(bool value)
    {
        if (!_isReady) return;
        SharedFile.Change<CalmSettings>(Services.CalmFile, s =>
        {
            s.Except.RemoveAll(p => p.Equals(Path, StringComparison.OrdinalIgnoreCase));
            if (!value) s.Except.Add(Path);
        });
        if (!value) IsCalm = false;
    }
}

/// <summary>Los programas que no se ven gastan menos. Lo hace la parte de Axentra que lleva la barra y el dock.</summary>
public partial class CalmViewModel : ObservableObject
{
    private bool _reading, _isReady;
    [ObservableProperty] public partial bool IsOn { get; set; }
    [ObservableProperty] public partial string Note { get; set; } = "";
    public ObservableCollection<CalmItem> Items { get; } = [];

    partial void OnIsOnChanged(bool value)
    {
        if (!_isReady) return;
        SharedFile.Change<CalmSettings>(Services.CalmFile, s => s.Enabled = value);
        Services.Log.Write(value ? "Calmar lo que no se usa: activado" : "Calmar lo que no se usa: desactivado");
        _ = ReadAsync();
    }

    public async Task ReadAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var (settings, running, apps) = await Task.Run(() => (SharedFile.Load<CalmSettings>(Services.CalmFile), Dock.DockControl.IsRunning,
                OpenWindows.List().Where(w => CalmRules.MayCalm(w.Path, windows)).GroupBy(w => w.Path, StringComparer.OrdinalIgnoreCase)
                    .Select(g => (Path: g.Key, IsCalm: g.Any(w => CalmKeeper.IsCalm(w.ProcessId)))).ToList()));
            _isReady = false;
            IsOn = settings.Enabled;
            _isReady = true;
            Note = !running ? "Funciona mientras esté puesta la barra o el dock de Axentra." : settings.Enabled && apps.Count == 0 ? "Ahora no hay ningún programa abierto que se pueda calmar." : "";
            if (!settings.Enabled || !running) apps.Clear();
            foreach (var gone in Items.Where(i => !apps.Any(a => a.Path.Equals(i.Path, StringComparison.OrdinalIgnoreCase))).ToList()) Items.Remove(gone);
            foreach (var app in apps)
            {
                var item = Items.FirstOrDefault(i => i.Path.Equals(app.Path, StringComparison.OrdinalIgnoreCase));
                if (item is null) Items.Add(item = new(app.Path, !settings.Except.Contains(app.Path, StringComparer.OrdinalIgnoreCase)));
                item.IsCalm = app.IsCalm;
            }
        }
        finally { _reading = false; }
    }
}

public sealed class FindingItem(PcFinding finding)
{
    public string Title => finding.Title;
    public string Detail => finding.Detail;
    public bool IsFine => finding.IsFine;
    public string? Action => finding.IsFine ? null : finding.Page is not null ? "Abrir ajuste" : finding.Help is not null ? "Ver cómo" : null;
    public bool HasAction => Action is not null;
    public bool NeedsLook => !finding.IsFine && !HasAction;
    public PcFinding Finding => finding;
}
