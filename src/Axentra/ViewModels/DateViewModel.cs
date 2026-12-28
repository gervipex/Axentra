using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Axentra.Core;
using Axentra.Dock;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class ColorChoice(string code, string name) : ObservableObject
{
    public string Code { get; } = code;
    public string Name { get; } = name;
    public IBrush Fill { get; } = Brush.Parse(code);
    [ObservableProperty] public partial bool IsActive { get; set; }
}

public partial class DateViewModel : PageViewModel
{
    public override string Title => "Widgets";
    public override string Subtitle => "Lo que quieras tener a la vista sobre tu fondo de pantalla, detrás de las ventanas.";

    private bool _loading = true;

    public IReadOnlyList<ColorChoice> Colors { get; } = [new(WidgetSettings.DefaultColor, "Frambuesa"), new("#FFFFFF", "Blanco"), new("#15181D", "Negro"), new("#35D0E6", "Turquesa"), new("#3E8BFF", "Azul"),
        new("#7C6CF2", "Violeta"), new("#F2B431", "Ámbar"), new("#52C58A", "Verde")];
    [ObservableProperty] public partial Bitmap? Scene { get; set; }
    /// <summary>Lo elegido, para el dibujo de muestra.</summary>
    [ObservableProperty] public partial WidgetSettings Shown { get; set; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText), nameof(ActionText))] public partial bool IsOn { get; set; }
    public string StateText => IsOn ? "Activado" : "Fecha y hora en el escritorio";
    public string ActionText => IsOn ? "Quitar" : "Poner";
    public string Detail => IsLocked ? "Está bloqueada en su sitio y los clics pasan al escritorio." : "Arrástrala a donde quieras. Con el botón derecho la editas o la quitas.";

    [ObservableProperty] public partial bool Day { get; set; }
    [ObservableProperty] public partial bool Date { get; set; }
    [ObservableProperty] public partial bool Time { get; set; }
    [ObservableProperty] public partial bool Sky { get; set; }
    [ObservableProperty] public partial bool Processor { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCut), nameof(IsRound), nameof(IsMac), nameof(NeedsFont))] public partial string Letters { get; set; } = WidgetSettings.Cut;
    public bool IsCut => Letters == WidgetSettings.Cut;
    public bool IsRound => Letters == WidgetSettings.Round;
    public bool IsMac => Letters == WidgetSettings.Mac;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NeedsFont), nameof(LettersText))] public partial bool HasFont { get; set; }
    public bool NeedsFont => IsCut && !HasFont;
    public string LettersText => HasFont ? "La cortada es Anurati, la que hay en tu PC." : "Anurati no está en este PC. Mientras tanto se usa una parecida.";
    [ObservableProperty] public partial double Hue { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SizeText))] public partial int Size { get; set; } = 100;
    public string SizeText => $"{Size} %";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ClearText))] public partial int Clear { get; set; }
    public string ClearText => $"{Clear} %";
    [ObservableProperty] public partial bool Hours24 { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Detail))] public partial bool IsLocked { get; set; }

    [ObservableProperty] public partial bool ShowsPc { get; set; }
    [ObservableProperty] public partial bool ShowsWeather { get; set; }
    [ObservableProperty] public partial bool CardsAreLocked { get; set; }

    public override async Task ShowAsync()
    {
        Load();
        Scene = await Backdrop.PreviewAsync();
        if (!HasFont) HasFont = await Task.Run(() => CutLetters.Find(Services.LettersFile)) && DateDrawing.LoadCut(Services.LettersFile);
        Load();
    }

    private void Load()
    {
        var saved = WidgetSettings.Load(Services.WidgetFile);
        _loading = true;
        (IsOn, Day, Date, Time, Sky, Processor) = (saved.Enabled, saved.Day, saved.Date, saved.Time, saved.Sky, saved.Processor);
        (Letters, Size, Clear, Hours24, IsLocked) = (saved.Letters, saved.Size, saved.Clear, saved.Hours24, saved.Locked);
        (ShowsPc, ShowsWeather, CardsAreLocked) = (saved.Pc.Enabled, saved.Weather.Enabled, saved.Pc.Locked && saved.Weather.Locked);
        if (Color.TryParse(saved.Color, out var color)) Hue = color.ToHsv().H;
        _loading = false;
        Show(saved);
    }

    private void Show(WidgetSettings settings)
    {
        foreach (var color in Colors) color.IsActive = color.Code.Equals(settings.Color, StringComparison.OrdinalIgnoreCase);
        Shown = settings;
    }

    [RelayCommand]
    private Task Toggle() => RunAsync("", async () =>
    {
        var on = !IsOn;
        SharedFile.Change<WidgetSettings>(Services.WidgetFile, s => s.Enabled = on);
        try { await DockControl.ApplyAsync(); }
        finally { Load(); }
        Services.Log.Write(on ? "Fecha en el escritorio puesta" : "Fecha en el escritorio quitada");
        Status = on ? "Listo. Está en tu escritorio, detrás de las ventanas." : "Quitada. No queda nada en el escritorio.";
    });

    [RelayCommand]
    private Task ChooseFont() => RunAsync("", async () =>
    {
        var files = await LauncherViewModel.Storage.OpenFilePickerAsync(new() { Title = "Elige el archivo de la letra", FileTypeFilter = [new("Letras") { Patterns = ["*.otf", "*.ttf"] }] });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        CutLetters.Keep(path, Services.LettersFile);
        HasFont = DateDrawing.LoadCut(Services.LettersFile, again: true);
        if (!HasFont) { File.Delete(Services.LettersFile); Status = "Ese archivo no es una letra que se pueda usar."; return; }
        Load();
        if (IsOn) await DockControl.ApplyAsync();
    });

    [RelayCommand] private void ChooseLetters(string letters) => Letters = letters;
    [RelayCommand] private void ChooseColor(ColorChoice color) => Apply(s => s.Color = color.Code);
    [RelayCommand] private Task Center() => RunAsync("", async () => { SharedFile.Change<WidgetSettings>(Services.WidgetFile, s => (s.X, s.Y) = (null, null)); await DockControl.ApplyAsync(); });

    partial void OnShowsPcChanged(bool value) => ApplyCards(s => s.Pc.Enabled = value);
    partial void OnShowsWeatherChanged(bool value) => ApplyCards(s => s.Weather.Enabled = value);
    partial void OnCardsAreLockedChanged(bool value) => ApplyCards(s => s.Pc.Locked = s.Weather.Locked = value);

    private async void ApplyCards(Action<WidgetSettings> change)
    {
        if (_loading) return;
        try
        {
            SharedFile.Change(Services.WidgetFile, change);
            await DockControl.ApplyAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Status = $"No se ha podido cambiar: {e.Message}"; }
    }

    partial void OnDayChanged(bool value) => Apply(s => s.Day = value);
    partial void OnDateChanged(bool value) => Apply(s => s.Date = value);
    partial void OnTimeChanged(bool value) => Apply(s => s.Time = value);
    partial void OnSkyChanged(bool value) => Apply(s => s.Sky = value);
    partial void OnProcessorChanged(bool value) => Apply(s => s.Processor = value);
    partial void OnLettersChanged(string value) => Apply(s => s.Letters = value);
    partial void OnHueChanged(double value) => Apply(s => s.Color = $"#{new HsvColor(1, Math.Clamp(value, 0, 359), 0.75, 0.9).ToRgb().ToUInt32() & 0xFFFFFF:X6}");
    partial void OnSizeChanged(int value) => Apply(s => s.Size = value);
    partial void OnClearChanged(int value) => Apply(s => s.Clear = value);
    partial void OnHours24Changed(bool value) => Apply(s => s.Hours24 = value);
    partial void OnIsLockedChanged(bool value) => Apply(s => s.Locked = value);

    private async void Apply(Action<WidgetSettings> change)
    {
        if (_loading) return;
        try
        {
            Show(SharedFile.Change(Services.WidgetFile, change));
            if (IsOn) await DockControl.ApplyAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Status = $"No se ha podido cambiar: {e.Message}"; }
    }
}
