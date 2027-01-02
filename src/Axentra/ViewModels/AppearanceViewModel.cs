using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Axentra.Core;
using Axentra.Dock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public sealed record SceneItem(Artwork.Scene Scene, Bitmap Preview)
{
    public string Name => Scene.Name;
}

public partial class AccentItem(string name, int color) : ObservableObject
{
    public string Name { get; } = name;
    public int Color { get; } = color;
    public Avalonia.Media.IBrush Fill { get; } = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(0xFF000000 | (uint)color);
    [ObservableProperty] public partial bool IsActive { get; set; }
}

/// <summary>Una pantalla en la que puede salir el dock.</summary>
/// <param name="Device">null en la principal: si cambia cuál lo es, va con ella.</param>
public partial class ScreenItem(string name, string detail, string? device) : ObservableObject
{
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public string? Device { get; } = device;
    [ObservableProperty] public partial bool IsChosen { get; set; }
}

/// <summary>Un material que se puede elegir, con su muestra.</summary>
public partial class MaterialItem(Material material) : ObservableObject
{
    public Material Material { get; } = material;
    public string Name => Material.Name;
    public string Detail => Material.Detail;
    public Avalonia.Media.IBrush Fill { get; } = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.FromUInt32(material.Tint), material.Cover);
    public Avalonia.Media.IBrush Edge { get; } = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Colors.White, material.Edge / 100.0);
    [ObservableProperty] public partial bool IsChosen { get; set; }
}

public sealed record FolderItem(string Name, string Path);

public partial class AppearanceViewModel : PageViewModel
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    public override string Title => "Apariencia";
    public override string Subtitle => "Dale a Windows un aire a Mac, o una barra más pequeña. No se modifica ningún archivo de Windows y se quita con un botón.";

    // Hasta leer lo guardado no se guarda nada: los controles nacen en su mínimo y lo escribirían encima.
    private bool _loading = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMac), nameof(IsBar), nameof(MacAction), nameof(BarAction))] public partial bool IsOn { get; set; }
    /// <summary>El estilo puesto, o el último que lo estuvo.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMac), nameof(IsBar), nameof(MacAction), nameof(BarAction), nameof(ShowsMacOptions), nameof(ShowsTopOptions), nameof(ShowsBarOptions))] public partial string Style { get; set; } = DockSettings.Mac;
    public bool IsMac => IsOn && Style == DockSettings.Mac;
    public bool IsBar => IsOn && Style == DockSettings.GlassBar;
    public bool ShowsMacOptions => Style == DockSettings.Mac;
    public bool ShowsBarOptions => Style == DockSettings.GlassBar;
    public string MacAction => IsMac ? "Quitar" : "Activar";
    public string BarAction => IsBar ? "Quitar" : "Activar";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsTopOptions))] public partial bool TopBar { get; set; }
    [ObservableProperty] public partial bool AllScreens { get; set; }
    [ObservableProperty] public partial bool IsWithoutGlass { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DockStays), nameof(DockStepsAside), nameof(DockWaits))] public partial string DockHides { get; set; } = DockSettings.WhenMaximized;
    public bool DockStays => DockHides == DockSettings.Never;
    public bool DockStepsAside => DockHides == DockSettings.WhenMaximized;
    public bool DockWaits => DockHides == DockSettings.Always;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DockIsFromWallpaper), nameof(DockIsLight), nameof(DockIsDark), nameof(DockIsAccent))] public partial string DockColor { get; set; } = DockSettings.FromWallpaper;
    public bool DockIsFromWallpaper => DockColor == DockSettings.FromWallpaper;
    public bool DockIsLight => DockColor == DockSettings.Light;
    public bool DockIsDark => DockColor == DockSettings.Dark;
    public bool DockIsAccent => DockColor == DockSettings.Accent;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShadowIsOff), nameof(ShadowIsSoft), nameof(ShadowIsStrong))] public partial string DockShadow { get; set; } = DockSettings.SoftShadow;
    public bool ShadowIsOff => DockShadow == DockSettings.NoShadow;
    public bool ShadowIsSoft => DockShadow == DockSettings.SoftShadow;
    public bool ShadowIsStrong => DockShadow == DockSettings.StrongShadow;
    [ObservableProperty] public partial int DockClear { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAtBottom), nameof(IsAtLeft), nameof(IsAtRight))] public partial string DockPlace { get; set; } = DockSettings.AtBottom;
    public bool IsAtBottom => DockPlace == DockSettings.AtBottom;
    public bool IsAtLeft => DockPlace == DockSettings.AtLeft;
    public bool IsAtRight => DockPlace == DockSettings.AtRight;
    [ObservableProperty] public partial int DockBlur { get; set; }
    [ObservableProperty] public partial int DockSpeed { get; set; } = 100;
    [ObservableProperty] public partial bool ShowsDots { get; set; }
    [ObservableProperty] public partial bool ShowsRecent { get; set; }
    [ObservableProperty] public partial bool ShowsMinimized { get; set; }
    [ObservableProperty] public partial bool Genie { get; set; }
    /// <summary>Las pantallas encendidas, para elegir una cuando no sale en todas.</summary>
    public ObservableCollection<ScreenItem> Screens { get; } = [];
    public bool ChoosesScreen => !AllScreens && Screens.Count > 1;
    /// <summary>Las carpetas propias del dock.</summary>
    public ObservableCollection<FolderItem> Folders { get; } = [];
    public bool HasFolders => Folders.Count > 0;
    [ObservableProperty] public partial int DockSpace { get; set; } = 100;
    [ObservableProperty] public partial int DockAir { get; set; }
    [ObservableProperty] public partial int DockRound { get; set; }
    [ObservableProperty] public partial int DockEdge { get; set; }
    [ObservableProperty] public partial int ZoomSize { get; set; } = DockSettings.NormalZoom;
    [ObservableProperty] public partial bool ShowsDownloads { get; set; }
    [ObservableProperty] public partial bool ShowsDocuments { get; set; }
    [ObservableProperty] public partial bool ShowsTrash { get; set; }
    [ObservableProperty] public partial bool ShowsFinder { get; set; }
    [ObservableProperty] public partial bool ShowsMission { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HidesInFullScreen), nameof(HidesWhenMaximized), nameof(HidesAlways), nameof(HidesNever))] public partial string BarHides { get; set; } = DockSettings.InFullScreen;
    public bool HidesInFullScreen => BarHides == DockSettings.InFullScreen;
    public bool HidesWhenMaximized => BarHides == DockSettings.WhenMaximized;
    public bool HidesAlways => BarHides == DockSettings.Always;
    public bool HidesNever => BarHides == DockSettings.Never;
    public bool ShowsTopOptions => ShowsMacOptions && TopBar;
    [ObservableProperty] public partial int TopSize { get; set; } = DockSettings.NormalTop;
    [ObservableProperty] public partial int TopClear { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ColorIsFromWallpaper), nameof(ColorIsLight), nameof(ColorIsDark), nameof(ColorIsAccent))] public partial string TopColor { get; set; } = DockSettings.FromWallpaper;
    public bool ColorIsFromWallpaper => TopColor == DockSettings.FromWallpaper;
    public bool ColorIsLight => TopColor == DockSettings.Light;
    public bool ColorIsDark => TopColor == DockSettings.Dark;
    public bool ColorIsAccent => TopColor == DockSettings.Accent;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SpaceIsTight), nameof(SpaceIsNormal), nameof(SpaceIsWide))] public partial string TopSpace { get; set; } = DockSettings.Normal;
    public bool SpaceIsTight => TopSpace == DockSettings.Tight;
    public bool SpaceIsNormal => TopSpace == DockSettings.Normal;
    public bool SpaceIsWide => TopSpace == DockSettings.Wide;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LogoIsApp), nameof(LogoIsOwn), nameof(LogoIsPicture))] public partial string Logo { get; set; } = DockSettings.AppLogo;
    public bool LogoIsApp => Logo == DockSettings.AppLogo;
    public bool LogoIsOwn => Logo == DockSettings.OwnLogo;
    public bool LogoIsPicture => Logo == DockSettings.PictureLogo;
    /// <summary>Lo que se puede poner o quitar de la barra.</summary>
    public IReadOnlyList<Indicator> Indicators { get; private set; } = [];
    [ObservableProperty] public partial int SignSize { get; set; } = 100;
    [ObservableProperty] public partial bool PanelsFollow { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DateIsShort), nameof(DateIsLong), nameof(DateIsNumber), nameof(DateIsOff))] public partial string DateStyle { get; set; } = DockSettings.ShortDate;
    public bool DateIsShort => DateStyle == DockSettings.ShortDate;
    public bool DateIsLong => DateStyle == DockSettings.LongDate;
    public bool DateIsNumber => DateStyle == DockSettings.NumberDate;
    public bool DateIsOff => DateStyle == DockSettings.NoDate;
    [ObservableProperty] public partial bool HideTaskbar { get; set; }
    [ObservableProperty] public partial bool Zoom { get; set; }
    [ObservableProperty] public partial bool MacIcons { get; set; }
    [ObservableProperty] public partial bool WindowsKey { get; set; }
    [ObservableProperty] public partial bool OpensWithWindows { get; set; }
    [ObservableProperty] public partial int IconSize { get; set; }
    [ObservableProperty] public partial int BarSize { get; set; }
    [ObservableProperty] public partial int BarClear { get; set; }
    /// <summary>Los cristales de la barra completa.</summary>
    [ObservableProperty] public partial bool BarAtLeft { get; set; }
    [ObservableProperty] public partial bool BarMusic { get; set; }
    [ObservableProperty] public partial bool BarCounts { get; set; }
    [ObservableProperty] public partial bool BarWheel { get; set; }
    [ObservableProperty] public partial bool BarCorner { get; set; }
    [ObservableProperty] public partial bool BarStepsAside { get; set; }
    public IReadOnlyList<MaterialItem> Kinds { get; } = [.. Material.All.Select(m => new MaterialItem(m))];
    [ObservableProperty] public partial bool MaterialIsEverywhere { get; set; } = true;
    /// <summary>La barra y el dock llevan un material: su transparencia y su color los pone él.</summary>
    [ObservableProperty] public partial bool MaterialRules { get; set; }
    [ObservableProperty] public partial int MaterialClear { get; set; }
    [ObservableProperty] public partial int MaterialBlur { get; set; }
    [ObservableProperty] public partial int MaterialEdge { get; set; }
    [ObservableProperty] public partial int MaterialShade { get; set; }
    [ObservableProperty] public partial int MaterialColor { get; set; } = Material.LeastColor;
    [ObservableProperty] public partial int MaterialContrast { get; set; } = Material.LeastContrast;
    /// <summary>Lado de los iconos del panel «Programas activos».</summary>
    [ObservableProperty] public partial int TraySize { get; set; } = DockSettings.SmallestTray;
    [ObservableProperty] public partial bool Hours24 { get; set; }
    [ObservableProperty] public partial bool HasOldWallpaper { get; set; }
    [ObservableProperty] public partial IReadOnlyList<SceneItem> Scenes { get; set; } = [];

    /// <summary>El fondo de este PC, para los dibujos de los dos estilos.</summary>
    [ObservableProperty] public partial Bitmap? Scene { get; set; }

    public override async Task ShowAsync()
    {
        Load();
        Scene = await Backdrop.PreviewAsync();
        if (Scenes.Count > 0) return;
        // De una en una, dejando que la pantalla siga entre dibujo y dibujo.
        var made = new List<SceneItem>();
        foreach (var scene in Artwork.Scenes)
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => made.Add(new(scene, Artwork.Wallpaper(scene, 320, 180))), Avalonia.Threading.DispatcherPriority.Background);
        }
        Scenes = made;
    }

    /// <summary>Windows guarda qué iconos están siempre junto al reloj y cuáles dentro de la flecha.</summary>
    [RelayCommand]
    private void ChooseIcons() => Process.Start(new ProcessStartInfo("explorer.exe", "ms-settings:taskbar"))?.Dispose();

    private void Load()
    {
        var settings = DockSettings.Load(Services.DockFile);
        _loading = true;
        (Style, IsOn) = (settings.Style, settings.Enabled);
        (TopBar, HideTaskbar, Zoom, IconSize) = (settings.TopBar, settings.HideTaskbar, settings.Zoom, settings.IconSize);
        (BarSize, BarClear, BarAtLeft, Hours24) = (settings.BarTall, settings.BarClear, settings.BarAtLeft, settings.Hours24);
        LoadBar(settings);
        (OpensWithWindows, MacIcons, WindowsKey, AllScreens) = (settings.AtLogin, settings.MacIcons, settings.WindowsKey, settings.AllScreens);
        LoadDock(settings);
        LoadMaterial(settings.Material);
        (BarHides, TraySize) = (settings.BarHides, settings.TraySide);
        (TopSize, TopClear, TopColor, TopSpace, Logo) = (settings.TopTall, settings.TopClear, settings.TopColor, settings.TopSpace, settings.ShownLogo);
        ShowOrder(settings);
        (SignSize, DateStyle, PanelsFollow) = ((int)Math.Round(settings.SignScale * 100), settings.DateStyle, settings.PanelsFollow);
        IsWithoutGlass = !Glass.IsLiquid;
        LoadColors();
        HasOldWallpaper = settings.OriginalWallpaper is not null;
        _loading = false;
    }

    [RelayCommand]
    private Task Toggle(string style) => RunAsync("", async () =>
    {
        try
        {
            var on = !IsOn || Style != style;
            var name = style == DockSettings.Mac ? "El estilo Mac" : "La barra pequeña";
            // El lanzador viene con los dos estilos; al quitarlo se pregunta, porque también sirve sin él.
            var launcher = !IsOn || DockControl.HasLauncher; // al pasar de un estilo a otro se queda como esté
            if (!on && DockControl.HasLauncher)
            {
                var also = new DialogItem("Desactivar también el lanzador") { IsSelected = true };
                if (!await Dialogs.Current.AskAsync(style == DockSettings.Mac ? "¿Quitar el estilo Mac?" : "¿Quitar la barra pequeña?", "Vuelve la barra de Windows. Si dejas el lanzador, la tecla Windows lo sigue abriendo.", "Quitar", items: [also])) return;
                launcher = !also.IsSelected;
            }
            DockControl.Save(on, launcher);
            // Al activarlo se trae otra vez todo lo de la barra de Windows; al pasar de un estilo a otro ya está.
            if (on) DockSettings.Change(Services.DockFile, s => (s.Style, s.HasTaskbarPins) = (style, s.HasTaskbarPins && IsOn));
            await DockControl.ApplyAsync();
            if (!on)
            {
                Services.Log.Write($"{name}: quitado");
                Status = launcher ? "Listo. El lanzador sigue activado." : "Windows vuelve a estar como antes.";
                return;
            }
            Services.Log.Write($"{name}: activado");
            Status = $"Listo. Puedes cerrar Axentra: {char.ToLower(name[0])}{name[1..]} seguirá ahí.";
        }
        finally { Load(); }
    });

    [RelayCommand]
    private Task TurnGlassOn() => RunAsync("", async () =>
    {
        Services.Settings.Glass = true;
        if (Services.SaveSettings() is { } problem) { Status = problem; return; }
        if (Avalonia.Application.Current!.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }) Glass.Refresh(window);
        if (DockControl.IsRunning) await DockControl.ApplyAsync();
        Services.Log.Write("Cristal encendido");
        Load();
        Status = "Listo. El dock y la barra vuelven a ser transparentes.";
    });

    private void LoadMaterial(MaterialChoice choice)
    {
        var (before, shown) = (_loading, choice.Shown);
        _loading = true;
        foreach (var kind in Kinds) kind.IsChosen = kind.Material.Kind == shown.Kind;
        (MaterialIsEverywhere, MaterialRules) = (choice.Everywhere, choice.Everywhere && choice.Resolve() is not null);
        (MaterialClear, MaterialBlur, MaterialEdge, MaterialShade, MaterialColor, MaterialContrast) = (shown.Clear, shown.Blur, shown.Edge, shown.Shade, shown.Color, shown.Contrast);
        _loading = before;
    }

    private void ChangeMaterial(Action<MaterialChoice> change)
    {
        if (_loading) return;
        Apply(s => change(s.Material));
        var settings = DockSettings.Load(Services.DockFile);
        LoadMaterial(settings.Material);
        // La ventana de Axentra cambia también, sin esperar.
        if (Avalonia.Application.Current!.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: Views.MainWindow window }) window.SeeBehind();
    }

    /// <summary>Al cambiar de material, cada control vuelve a lo suyo.</summary>
    [RelayCommand] private void ChooseMaterial(MaterialItem item) => ChangeMaterial(m => (m.Kind, m.Clear, m.Blur, m.Edge, m.Shade, m.Color, m.Contrast) = (item.Material.Kind, null, null, null, null, null, null));
    [RelayCommand] private void PlaceMaterial(string where) => ChangeMaterial(m => m.Everywhere = where == "todo");

    [RelayCommand]
    private void ResetMaterial()
    {
        ChooseMaterial(Kinds[0]);
        Status = "La barra, el dock y los paneles vuelven a verse como venían.";
    }

    partial void OnMaterialClearChanged(int value) => ChangeMaterial(m => m.Clear = value);
    partial void OnMaterialBlurChanged(int value) => ChangeMaterial(m => m.Blur = value);
    partial void OnMaterialEdgeChanged(int value) => ChangeMaterial(m => m.Edge = value);
    partial void OnMaterialShadeChanged(int value) => ChangeMaterial(m => m.Shade = value);
    partial void OnMaterialColorChanged(int value) => ChangeMaterial(m => m.Color = value);
    partial void OnMaterialContrastChanged(int value) => ChangeMaterial(m => m.Contrast = value);

    partial void OnTopBarChanged(bool value) => Apply(s => s.TopBar = value);
    partial void OnAllScreensChanged(bool value)
    {
        OnPropertyChanged(nameof(ChoosesScreen));
        Apply(s => s.AllScreens = value);
    }
    partial void OnDockBlurChanged(int value) => Apply(s => s.DockBlur = value);
    partial void OnDockSpeedChanged(int value) => Apply(s => s.DockSpeed = value);
    partial void OnShowsDotsChanged(bool value) => Apply(s => s.ShowsDots = value);
    partial void OnShowsRecentChanged(bool value) => Apply(s => s.ShowsRecent = value);
    partial void OnShowsMinimizedChanged(bool value) => Apply(s => s.ShowsMinimized = value);
    partial void OnGenieChanged(bool value) => Apply(s => s.StyleGenie = value);

    [RelayCommand]
    private void PlaceDock(string where)
    {
        DockPlace = where;
        Apply(s => s.DockPlace = where);
    }

    [RelayCommand]
    private void ChooseScreen(ScreenItem item)
    {
        foreach (var screen in Screens) screen.IsChosen = screen == item;
        Apply(s => s.DockScreen = item.Device);
    }

    private void LoadScreens(string? chosen)
    {
        Screens.Clear();
        var all = Core.Monitor.All();
        for (var i = 0; i < all.Count; i++) Screens.Add(new(all[i].IsPrimary ? "Principal" : $"Pantalla {i + 1}", $"{all[i].Area.Width} × {all[i].Area.Height}", all[i].IsPrimary ? null : all[i].Device));
        var now = Screens.FirstOrDefault(s => s.Device is not null && s.Device == chosen) ?? Screens.FirstOrDefault();
        if (now is not null) now.IsChosen = true;
        OnPropertyChanged(nameof(ChoosesScreen));
    }

    private void LoadFolders(IEnumerable<string> paths)
    {
        Folders.Clear();
        foreach (var path in paths) Folders.Add(new(Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : path, path));
        OnPropertyChanged(nameof(HasFolders));
    }

    [RelayCommand]
    private async Task AddFolder()
    {
        var picked = await LauncherViewModel.Storage.OpenFolderPickerAsync(new() { Title = "Elige una carpeta para el dock" });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } path || Folders.Any(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
        LoadFolders([.. Folders.Select(f => f.Path), path]);
        SaveFolders();
    }

    [RelayCommand]
    private void RemoveFolder(FolderItem item)
    {
        LoadFolders([.. Folders.Where(f => f != item).Select(f => f.Path)]);
        SaveFolders();
    }

    private void SaveFolders()
    {
        List<string> paths = [.. Folders.Select(f => f.Path)];
        Apply(s => s.Folders = paths);
    }
    partial void OnDockClearChanged(int value) => Apply(s => s.DockClear = value);
    partial void OnDockSpaceChanged(int value) => Apply(s => s.DockSpace = value);
    partial void OnDockAirChanged(int value) => Apply(s => s.DockAir = value);
    partial void OnDockRoundChanged(int value) => Apply(s => s.DockRound = value);
    partial void OnDockEdgeChanged(int value) => Apply(s => s.DockEdge = value);
    partial void OnZoomSizeChanged(int value) => Apply(s => s.ZoomSize = value);
    partial void OnShowsDownloadsChanged(bool value) => Apply(s => s.ShowsDownloads = value);
    partial void OnShowsDocumentsChanged(bool value) => Apply(s => s.ShowsDocuments = value);
    partial void OnShowsTrashChanged(bool value) => Apply(s => s.ShowsTrash = value);
    partial void OnShowsFinderChanged(bool value) => Apply(s => s.ShowsFinder = value);
    partial void OnShowsMissionChanged(bool value) => Apply(s => s.ShowsMission = value);
    partial void OnHideTaskbarChanged(bool value) => Apply(s => s.HideTaskbar = value);
    partial void OnZoomChanged(bool value) => Apply(s => s.Zoom = value);
    partial void OnMacIconsChanged(bool value) => Apply(s => s.MacIcons = value);
    partial void OnWindowsKeyChanged(bool value)
    {
        if (_loading) return;
        // Es el mismo lanzador de su página: si no, uno diría activado y el otro no.
        SharedFile.Change<LauncherSettings>(Services.LauncherFile, s => s.Enabled = value);
        Apply(s => s.WindowsKey = value);
    }
    partial void OnIconSizeChanged(int value) => Apply(s => s.IconSize = value);
    partial void OnBarSizeChanged(int value) => Apply(s => s.BarSize = value);
    partial void OnBarClearChanged(int value) => Apply(s => s.BarClear = value);
    partial void OnBarMusicChanged(bool value) => Apply(s => s.BarMusic = value);
    partial void OnBarCountsChanged(bool value) => Apply(s => s.BarCounts = value);
    partial void OnBarWheelChanged(bool value) => Apply(s => s.BarWheel = value);
    partial void OnBarCornerChanged(bool value) => Apply(s => s.BarCorner = value);
    partial void OnBarStepsAsideChanged(bool value) => Apply(s => s.BarStepsAside = value);

    private void LoadBar(DockSettings from) =>
        (BarMusic, BarCounts, BarWheel, BarCorner, BarStepsAside) = (from.BarMusic, from.BarCounts, from.BarWheel, from.BarCorner, from.BarStepsAside);

    [RelayCommand]
    private void PlaceApps(string where)
    {
        BarAtLeft = where == "izquierda";
        Apply(s => s.BarAtLeft = BarAtLeft);
    }

    [RelayCommand]
    private void HideBar(string when)
    {
        BarHides = when;
        Apply(s => s.BarHides = when);
    }

    private void ShowOrder(DockSettings settings)
    {
        Indicators = [.. settings.OrderedIndicators.Select(name => new Indicator(name, !settings.HiddenIndicators.Contains(name), ShowIndicator))];
        OnPropertyChanged(nameof(Indicators));
    }

    [RelayCommand] private void MoveBefore(Indicator indicator) => Shift(indicator, -1);
    [RelayCommand] private void MoveAfter(Indicator indicator) => Shift(indicator, 1);

    private void Shift(Indicator indicator, int by)
    {
        Apply(s =>
        {
            var order = s.OrderedIndicators.ToList();
            var (from, to) = (order.IndexOf(indicator.Name), order.IndexOf(indicator.Name) + by);
            if (from < 0 || to < 0 || to >= order.Count) return;
            (order[from], order[to]) = (order[to], order[from]);
            s.IndicatorOrder = order;
        });
        ShowOrder(DockSettings.Load(Services.DockFile));
    }

    partial void OnSignSizeChanged(int value) => Apply(s => s.SignSize = value);
    partial void OnPanelsFollowChanged(bool value) => Apply(s => s.PanelsFollow = value);

    [RelayCommand]
    private void ChooseDate(string style)
    {
        DateStyle = style;
        Apply(s => s.DateStyle = style);
    }

    private void ShowIndicator(string name, bool isShown) => Apply(s =>
    {
        s.HiddenIndicators.Remove(name);
        if (!isShown) s.HiddenIndicators.Add(name);
    });

    partial void OnTopSizeChanged(int value) => Apply(s => s.TopSize = value);
    partial void OnTraySizeChanged(int value) => Apply(s => s.TrayIcon = value);
    partial void OnTopClearChanged(int value) => Apply(s => s.TopClear = value);

    [RelayCommand]
    private void ColorBar(string color)
    {
        TopColor = color;
        Apply(s => s.TopColor = color);
    }

    [RelayCommand]
    private void SpaceBar(string space)
    {
        TopSpace = space;
        Apply(s => s.TopSpace = space);
    }

    [RelayCommand]
    private Task ChooseLogo() => RunAsync("", async () =>
    {
        var files = await LauncherViewModel.Storage.OpenFilePickerAsync(new() { Title = "Elige el logotipo", FileTypeFilter = [new("Imágenes") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.ico"] }] });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        try { using var test = File.OpenRead(path); using var picture = Bitmap.DecodeToHeight(test, 96); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException) { Status = "Esa imagen no se puede usar."; return; }
        File.Copy(path, Services.LogoFile, overwrite: true);
        Logo = DockSettings.PictureLogo;
        Apply(s => (s.Logo, s.LogoStamp) = (DockSettings.PictureLogo, DateTime.UtcNow.Ticks));
    });

    [RelayCommand]
    private void SetLogo(string logo)
    {
        Logo = logo;
        Apply(s => s.Logo = logo);
    }

    [RelayCommand]
    private void ChooseHours(string hours)
    {
        Hours24 = hours == "24";
        Apply(s => s.Hours24 = Hours24);
    }

    [RelayCommand]
    private void ResetBar()
    {
        var normal = new DockSettings();
        normal.TakeVivid();
        PlaceApps("centro");
        (BarSize, BarClear) = (normal.BarSize, normal.BarClear);
        LoadBar(normal);
        (Zoom, ZoomSize, DockSpeed, ShowsRecent, Genie) = (normal.Zoom, normal.ZoomSize, normal.DockSpeed, normal.ShowsRecent, normal.Genie);
        Status = "La barra vuelve a ser la de siempre.";
    }

    private void LoadDock(DockSettings settings)
    {
        (DockHides, DockColor, DockShadow, DockClear) = (settings.DockHiding, settings.DockColor, settings.DockShadow, settings.DockClear);
        (DockSpace, DockAir, DockRound, DockEdge, ZoomSize) = (settings.DockSpace, settings.ShownAir, settings.DockRound, settings.ShownEdge, settings.ZoomSize);
        (DockPlace, DockBlur, DockSpeed, ShowsDots) = (settings.DockPlace, settings.DockBlur, settings.DockSpeed, settings.ShowsDots);
        (ShowsRecent, ShowsMinimized, Genie) = (settings.ShowsRecent, settings.ShowsMinimized, settings.StyleGenie);
        LoadScreens(settings.DockScreen);
        LoadFolders(settings.Folders);
        (ShowsFinder, ShowsMission) = (settings.ShowsFinder, settings.ShowsMission);
        (ShowsDownloads, ShowsDocuments, ShowsTrash) = (settings.ShowsDownloads, settings.ShowsDocuments, settings.ShowsTrash);
    }

    [RelayCommand]
    private void HideDock(string when)
    {
        DockHides = when;
        Apply(s => s.DockHides = when);
    }

    [RelayCommand]
    private void ColorDock(string color)
    {
        DockColor = color;
        Apply(s => s.DockColor = color);
    }

    [RelayCommand]
    private void ShadeDock(string shadow)
    {
        DockShadow = shadow;
        Apply(s => s.DockShadow = shadow);
    }

    /// <summary>Vuelve al aspecto con el que viene. Las apps fijadas y sus carpetas no se tocan.</summary>
    [RelayCommand]
    private void ResetDock()
    {
        var normal = new DockSettings();
        Apply(s =>
        {
            (s.IconSize, s.Zoom, s.ZoomSize, s.DockColor, s.DockShadow, s.DockClear) = (normal.IconSize, normal.Zoom, normal.ZoomSize, normal.DockColor, normal.DockShadow, normal.DockClear);
            (s.DockPlace, s.DockBlur, s.DockSpeed, s.ShowsDots, s.ShowsRecent, s.ShowsMinimized, s.StyleGenie) = (normal.DockPlace, normal.DockBlur, normal.DockSpeed, normal.ShowsDots, normal.ShowsRecent, normal.ShowsMinimized, normal.Genie);
            (s.DockSpace, s.DockAir, s.DockRound, s.DockEdge) = (normal.DockSpace, normal.DockAir, normal.DockRound, normal.DockEdge);
        });
        Load();
        Status = "El dock vuelve a verse como venía.";
    }

    private async void Apply(Action<DockSettings> change)
    {
        if (_loading) return;
        try
        {
            DockSettings.Change(Services.DockFile, change);
            if (IsOn) await DockControl.ApplyAsync(); // el dock lo recoge al momento, sin cerrarse
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Status = $"No se ha podido cambiar: {e.Message}"; }
    }

    partial void OnOpensWithWindowsChanged(bool value)
    {
        if (_loading) return;
        DockSettings.Change(Services.DockFile, s => s.AtLogin = value);
        DockControl.SetLogin();
    }

    private void LoadColors()
    {
        (AppsAreDark, SystemIsDark, IsAutomatic, HasOldColors) = (Colors.AppsAreDark, Colors.SystemIsDark, Colors.IsAutomatic, Colors.HasBackup);
        var before = _loading;
        _loading = true;
        (ColorsTaskbar, ColorsTitles) = (Colors.ColorsTaskbar, Colors.ColorsTitles);
        _loading = before;
        foreach (var accent in Accents) accent.IsActive = !IsAutomatic && Colors.Color is { } now && now == accent.Color;
    }

    private async void ChangeColors(string text, Action change)
    {
        if (_loading) return;
        try
        {
            await Task.Run(change);
            Services.Log.Write($"Colores de Windows: {text}");
            Status = $"{text}. Las ventanas abiertas pueden tardar un momento.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Status = $"No se ha podido cambiar: {e.Message}"; }
        LoadColors();
    }

    internal static readonly WindowsColors Colors = new(Services.Registry, Path.Combine(Services.DataFolder, "colores.json"), () => LiveSettings.Broadcast("ImmersiveColorSet"));
    public IReadOnlyList<AccentItem> Accents { get; } = WindowsColors.Accents.Select(a => new AccentItem(a.Name, a.Color)).ToList();
    [ObservableProperty] public partial bool AppsAreDark { get; set; }
    [ObservableProperty] public partial bool SystemIsDark { get; set; }
    [ObservableProperty] public partial bool IsAutomatic { get; set; }
    [ObservableProperty] public partial bool ColorsTaskbar { get; set; }
    [ObservableProperty] public partial bool ColorsTitles { get; set; }
    [ObservableProperty] public partial bool HasOldColors { get; set; }

    partial void OnColorsTaskbarChanged(bool value) => ChangeColors(value ? "Color en Inicio y la barra" : "Inicio y la barra sin color", () => Colors.SetColorsTaskbar(value));
    partial void OnColorsTitlesChanged(bool value) => ChangeColors(value ? "Color en el borde de las ventanas" : "Ventanas sin color", () => Colors.SetColorsTitles(value));
    [RelayCommand] private void SetAppsDark(string dark) => ChangeColors(dark == "sí" ? "Apps en oscuro" : "Apps en claro", () => Colors.SetAppsDark(dark == "sí"));
    [RelayCommand] private void SetSystemDark(string dark) => ChangeColors(dark == "sí" ? "Windows en oscuro" : "Windows en claro", () => Colors.SetSystemDark(dark == "sí"));
    [RelayCommand] private void SetAccent(AccentItem item) => ChangeColors($"Color {item.Name.ToLower()}", () => Colors.SetColor(item.Color));
    [RelayCommand] private void RestoreColors() => ChangeColors("Has vuelto a tus colores de antes", Colors.Restore);

    [RelayCommand]
    private void SetAutomaticAccent() => ChangeColors("Color según el fondo", () =>
    {
        Colors.SetAutomatic();
        Desktop.Wallpaper = Desktop.Wallpaper; // Windows calcula el color al poner el fondo
    });

    [RelayCommand]
    private Task SetScene(SceneItem item) => RunAsync("Poniendo el fondo…", async () =>
    {
        // Ancho y alto de la pantalla principal en píxeles.
        var file = Path.Combine(Services.DataFolder, $"fondo-{item.Scene.Id}.png");
        var picture = Artwork.Wallpaper(item.Scene, Math.Max(1280, GetSystemMetrics(0)), Math.Max(720, GetSystemMetrics(1)));
        await Task.Run(() =>
        {
            Directory.CreateDirectory(Services.DataFolder);
            picture.Save(file, new PngBitmapEncoderOptions());
            DockSettings.Change(Services.DockFile, s => s.OriginalWallpaper ??= Desktop.Wallpaper);
            Desktop.Wallpaper = file;
        });
        HasOldWallpaper = true;
        Services.Log.Write($"Fondo cambiado: {item.Name}");
        Status = $"Fondo puesto: {item.Name}.";
    });

    [RelayCommand]
    private void RestoreWallpaper()
    {
        if (DockSettings.Load(Services.DockFile).OriginalWallpaper is not { } original) return;
        Desktop.Wallpaper = original;
        DockSettings.Change(Services.DockFile, s => s.OriginalWallpaper = null);
        HasOldWallpaper = false;
        Services.Log.Write("Fondo anterior restaurado");
        Status = "Has vuelto a tu fondo de antes.";
    }
}

/// <summary>Un indicador de la barra, puesto o quitado.</summary>
public sealed partial class Indicator(string name, bool isShown, Action<string, bool> change) : ObservableObject
{
    public string Name => name;
    public bool IsShown { get; set { if (SetProperty(ref field, value)) change(name, value); } } = isShown;
}
