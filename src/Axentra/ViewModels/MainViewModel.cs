using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class NavItem(string key, string label, string icon, PageViewModel page) : ObservableObject
{
    public string Key { get; } = key;
    public string Label { get; } = label;
    public Avalonia.Media.Geometry Icon { get; } = Avalonia.Media.Geometry.Parse(icon);
    public PageViewModel Page { get; } = page;
    [ObservableProperty] public partial bool IsActive { get; set; }
}

public sealed record NavGroup(string Label, IReadOnlyList<NavItem> Items);

public partial class MainViewModel : ObservableObject
{
    public IReadOnlyList<NavGroup> Groups { get; }
    public UpdateViewModel Update => UpdateViewModel.Current;
    public Dialogs Dialogs => Dialogs.Current;
    public bool IsNotAdmin => PageViewModel.IsNotAdmin;

    [ObservableProperty] public partial PageViewModel? CurrentPage { get; set; }

    public MainViewModel()
    {
        Groups =
        [
            new("General",
            [
                new("inicio", "Inicio", "M3,10 L10,3.5 L17,10 M5,8.5 V16.5 H15 V8.5", new HomeViewModel(Go)),
                new("rendimiento", "Rendimiento", "M2.5,10 H6 L8.5,4 L11.5,16 L14,10 H17.5", new PerformanceViewModel()),
                new("procesos", "Procesos", "M3,3.5 H17 V8.5 H3 Z M3,11.5 H17 V16.5 H3 Z M6,6 H6.5 M6,14 H6.5", new ProcessesViewModel()),
            ]),
            new("Mantenimiento",
            [
                new("limpieza", "Limpieza", "M3.5,5.5 H16.5 M8,5.5 V3 H12 V5.5 M5,5.5 L6,17 H14 L15,5.5 M8.5,8.5 V14 M11.5,8.5 V14", new CleaningViewModel()),
                new("privacidad", "Privacidad", "M10,2.5 L16.5,5 V10 C16.5,14 13.5,16.5 10,17.5 C6.5,16.5 3.5,14 3.5,10 V5 Z", new PrivacyViewModel()),
                new("aplicaciones", "Aplicaciones", "M3,3 H8.5 V8.5 H3 Z M11.5,3 H17 V8.5 H11.5 Z M3,11.5 H8.5 V17 H3 Z M11.5,11.5 H17 V17 H11.5 Z", new ApplicationsViewModel()),
                new("arranque", "Arranque", "M10,2.5 V9.5 M6,5 A7,7 0 1 0 14,5", new StartupViewModel()),
            ]),
            new("Axentra",
            [
                new("acerca", "Acerca de", "M10,2.5 A7.5,7.5 0 1 1 9.99,2.5 M10,9 V14 M10,6 V6.5", new AboutViewModel()),
            ]),
        ];
    }

    public void Start(string? page)
    {
        Go(page ?? "inicio");
        _ = Update.StartAsync();
    }

    private void Go(string key)
    {
        var item = Groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Key == key) ?? Groups[0].Items[0];
        NavigateCommand.Execute(item);
    }

    [RelayCommand]
    private async Task Navigate(NavItem item)
    {
        if (CurrentPage == item.Page) return;
        CurrentPage?.Hide();
        foreach (var other in Groups.SelectMany(g => g.Items)) other.IsActive = other == item;
        CurrentPage = item.Page;
        await item.Page.ShowAsync();
    }

    [RelayCommand]
    private static void RestartAsAdmin()
    {
        if (Services.RestartAsAdmin()) Environment.Exit(0);
    }
}
