using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Axentra.Dock;

public sealed class LaunchpadApp(LaunchItem item)
{
    public LaunchItem Item { get; } = item;
    public string Name => Item.Name;
    public string Initial => Name[..1].ToUpperInvariant();
    public LazyIcon Icon { get; } = new(() => IconReader.LargeForPath(item.Path, huge: false));
}

public partial class LaunchpadModel : ObservableObject
{
    // Se guarda entre aperturas para que la segunda vez salga al instante.
    private static IReadOnlyList<LaunchpadApp> _all = [];
    public ObservableCollection<LaunchpadApp> Apps { get; } = [];
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    partial void OnSearchChanged(string value) => Filter();

    public async Task LoadAsync()
    {
        if (_all.Count > 0) Filter();
        var items = await Task.Run(Core.Launcher.StartMenu);
        if (_all.Select(a => a.Item).SequenceEqual(items)) return;
        _all = items.Select(i => new LaunchpadApp(i)).ToList();
        Filter();
    }

    private void Filter()
    {
        Apps.Clear();
        foreach (var app in _all.Where(a => a.Name.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase))) Apps.Add(app);
        IsEmpty = Apps.Count == 0 && _all.Count > 0;
    }
}

public partial class LaunchpadWindow : Window
{
    private readonly LaunchpadModel _model = new();
    private bool _leaving;

    public LaunchpadWindow()
    {
        InitializeComponent();
        DataContext = _model;
        if (Motion.IsEnabled)
            Sheet.Transitions =
            [
                new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new CubicEaseOut() },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(260), Easing = new CubicEaseOut() },
            ];
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Leave();
            else if (e.Key == Key.Enter && _model.Apps.Count > 0) Open(_model.Apps[0]);
        };
        PointerPressed += (_, _) => Leave(); // los iconos y el buscador se quedan con sus propias pulsaciones
        Deactivated += (_, _) => Leave();
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        SearchBox.Focus();
        (Sheet.Opacity, Sheet.RenderTransform) = (1, TransformOperations.Parse("scale(1)"));
        await _model.LoadAsync();
    }

    public async void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        (Sheet.Opacity, Sheet.RenderTransform) = (0, TransformOperations.Parse("scale(1.12)"));
        if (Motion.IsEnabled) await Task.Delay(180);
        Close();
    }

    private void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: LaunchpadApp app }) Open(app);
    }

    private void Open(LaunchpadApp app)
    {
        _ = Task.Run(() =>
        {
            try { Core.Launcher.Open(app.Item); }
            catch (Exception e) when (e is FileNotFoundException or System.ComponentModel.Win32Exception) { Services.Log.Write($"Error al abrir {app.Name}: {e.Message}"); }
        });
        Leave();
    }
}
