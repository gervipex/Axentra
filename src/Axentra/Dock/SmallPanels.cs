using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Controls;
using Axentra.Core;
using Axentra.ViewModels;

namespace Axentra.Dock;

/// <summary>El brillo y el modo oscuro.</summary>
public sealed class LightPanel : BarPanel
{
    private readonly Slider _level = new() { Minimum = 0, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true };
    private readonly ToggleSwitch _dark = new();
    private bool _isReading;

    public LightPanel() : base("Brillo", 300, TimeSpan.FromSeconds(2))
    {
        Avalonia.Automation.AutomationProperties.SetName(_level, "Brillo");
        Avalonia.Automation.AutomationProperties.SetName(_dark, "Modo oscuro");
        Body.Children.AddRange([Text("Brillo", "h2"), _level, Row(Text("Modo oscuro"), _dark), SettingsLink("Ajustes de pantalla", "ms-settings:display")]);
        _level.ValueChanged += (_, e) => { if (!_isReading) Brightness.Set((int)e.NewValue); };
        _dark.IsCheckedChanged += (_, _) =>
        {
            if (_isReading) return;
            var on = _dark.IsChecked == true;
            _ = Task.Run(() =>
            {
                try
                {
                    AppearanceViewModel.Colors.SetSystemDark(on);
                    AppearanceViewModel.Colors.SetAppsDark(on);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Services.Log.Write($"No se ha podido cambiar el modo oscuro: {e.Message}"); }
            });
        };
    }

    protected override void Refresh()
    {
        _isReading = true;
        if (Brightness.Read() is { } level && Math.Abs(_level.Value - level) > 5) _level.Value = level;
        _dark.IsChecked = AppearanceViewModel.Colors.SystemIsDark;
        _isReading = false;
    }
}

/// <summary>Qué programas usan ahora el micrófono o la cámara.</summary>
public sealed class InUsePanel : BarPanel
{
    /// <summary>El naranja con el que se avisa.</summary>
    public static IBrush Ink { get; } = new SolidColorBrush(Color.Parse("#F08C1A")).ToImmutable();

    private readonly Func<IReadOnlyList<CaptureUse>> _read;
    private readonly StackPanel _list = new() { Spacing = 8 };
    private IReadOnlyList<CaptureUse>? _shown;

    public InUsePanel(Func<IReadOnlyList<CaptureUse>> read) : base("Micrófono y cámara", 300, TimeSpan.FromSeconds(1))
    {
        _read = read;
        Body.Children.AddRange([Text("En uso ahora", "h2"), _list, SettingsLink("Permisos del micrófono", "ms-settings:privacy-microphone"), SettingsLink("Permisos de la cámara", "ms-settings:privacy-webcam")]);
    }

    /// <summary>«Micrófono en uso: Discord».</summary>
    public static string Tell(IReadOnlyList<CaptureUse> uses) => uses.Count == 0 ? "Micrófono y cámara" :
        string.Join("\n", uses.GroupBy(u => u.IsCamera).OrderByDescending(g => g.Key).Select(g => $"{(g.Key ? "Cámara" : "Micrófono")} en uso: {string.Join(", ", g.Select(u => NameOf(u.Program)).Distinct())}"));

    private static string NameOf(string program) => program.Contains('\\') && TrayApps.NameOf(program) is { Length: > 0 } name ? name : program;

    protected override void Refresh()
    {
        var now = _read();
        if (_shown is not null && now.SequenceEqual(_shown)) return;
        _shown = now;
        _list.Children.Clear();
        if (now.Count == 0) _list.Children.Add(Text("Ya no los usa ningún programa.", "muted"));
        foreach (var use in now)
        {
            var what = use.IsCamera ? "Cámara" : "Micrófono";
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new BarGlyph(use.IsCamera ? BarDrawing.Camera : BarDrawing.Microphone, Ink), new StackPanel { Children = {
                Text(NameOf(use.Program), "strong"), Text($"{what}, desde las {Format.Time(use.Since, DockSettings.Load(Services.DockFile).Hours24)}", "muted") } } } };
            _list.Children.Add(row);
        }
    }
}
