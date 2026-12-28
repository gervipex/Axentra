using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>El volumen de cada programa que está sonando. Al pulsar su icono se silencia.</summary>
public sealed class AppVolumeList : StackPanel
{
    private const double Tallest = 232;
    private readonly StackPanel _rows = new() { Spacing = 2 };
    private readonly Dictionary<string, AppVolumeRow> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly PlayingApps _playing = new();
    private bool _reading;

    public AppVolumeList()
    {
        (Spacing, IsVisible) = (4, false);
        var title = new FineText { Text = "Sonando ahora" };
        title.Classes.Add("muted");
        Children.AddRange([title, new ScrollViewer { MaxHeight = Tallest, Content = _rows, Margin = new(-(AppVolumeRow.Button - AppVolumeRow.Side) / 2, 0, 0, 0) }]);
    }

    public async void Refresh()
    {
        if (_reading) return;
        _reading = true;
        var apps = await Task.Run(Volume.Apps);
        _reading = false;
        Show(_playing.Shown(apps, DateTime.UtcNow));
    }

    // Las filas que siguen se quedan: así no se suelta la que se está arrastrando.
    private void Show(IReadOnlyList<AppVolume> apps)
    {
        IsVisible = apps.Count > 0;
        foreach (var gone in _known.Keys.Except(apps.Select(a => a.Path), StringComparer.OrdinalIgnoreCase).ToList())
        {
            _rows.Children.Remove(_known[gone]);
            _known.Remove(gone);
        }
        for (var i = 0; i < apps.Count; i++)
        {
            if (!_known.TryGetValue(apps[i].Path, out var row)) _rows.Children.Insert(Math.Min(i, _rows.Children.Count), _known[apps[i].Path] = row = new(apps[i]));
            row.Show(apps[i]);
        }
    }
}

public sealed class AppVolumeRow : Grid
{
    /// <summary>El icono, y el botón que lo lleva dentro.</summary>
    public const double Side = 20, Button = 30;
    private readonly string _path, _name;
    private readonly Slider _level = new() { Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center, RenderTransform = new TranslateTransform(0, -4.5) }; // su raya va más baja que el centro
    private readonly FineText _percent = new() { TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _heard = new() { Orientation = Orientation.Horizontal, Spacing = 2, Height = 13, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Opacity = 0 };
    private readonly Button _mute;
    private readonly Control _picture;
    private long _lastHeard = -Quiet;
    private bool _showing, _muted, _sending;
    private long _touched = -Settles;
    private int? _wanted;

    /// <summary>Tras moverlo, lo que se lee puede ser todavía lo de antes.</summary>
    private const int Settles = 1500;
    /// <summary>Un silencio entre dos frases no quita las rayitas.</summary>
    private const int Quiet = 3000;

    public AppVolumeRow(AppVolume app)
    {
        (_path, _name) = (app.Path, app.Name);
        (ColumnDefinitions, ColumnSpacing, Height) = (new("Auto,*,Auto,120,30"), 8, 36);
        _picture = Picture(app.Path);
        _mute = new Button { Content = _picture, Classes = { "flat" }, Width = Button, Height = Button, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(BarPanel.ItemCorner), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var name = new FineText { Text = app.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(name, app.Name);
        AutomationProperties.SetName(_level, $"Volumen de {app.Name}");
        SetColumn(name, 1);
        SetColumn(_heard, 2);
        SetColumn(_level, 3);
        SetColumn(_percent, 4);
        foreach (var tall in new[] { 7, 13, 9 })
        {
            var bar = new Border { Width = 3, Height = tall, CornerRadius = new(1.5), VerticalAlignment = VerticalAlignment.Bottom };
            bar.Bind(Border.BackgroundProperty, bar.GetResourceObservable("Accent"));
            _heard.Children.Add(bar);
        }
        ToolTip.SetTip(_heard, "Está sonando");
        Children.AddRange([_mute, name, _heard, _level, _percent]);
        _level.ValueChanged += (_, e) => { if (!_showing) Send((int)Math.Round(e.NewValue)); };
        _mute.Click += (_, _) =>
        {
            var mute = !_muted;
            _touched = Environment.TickCount64;
            Paint((int)_level.Value, mute);
            _ = Task.Run(() => Volume.MuteApp(_path, mute));
        };
    }

    public void Show(AppVolume app)
    {
        if (app.IsHeard) _lastHeard = Environment.TickCount64;
        _heard.Opacity = !app.Muted && Environment.TickCount64 - _lastHeard < Quiet ? 1 : 0;
        if (Environment.TickCount64 - _touched < Settles) return;
        _showing = true;
        if ((int)Math.Round(_level.Value) != app.Percent) _level.Value = app.Percent;
        _showing = false;
        Paint(app.Percent, app.Muted);
    }

    // Al arrastrar llegan muchos niveles seguidos: a Windows solo va el último.
    private async void Send(int percent)
    {
        (_wanted, _touched) = (percent, Environment.TickCount64);
        var wasMuted = _muted;
        Paint(percent, false);
        if (wasMuted) _ = Task.Run(() => Volume.MuteApp(_path, false));
        if (_sending) return;
        _sending = true;
        while (_wanted is { } next)
        {
            _wanted = null;
            await Task.Run(() => Volume.SetApp(_path, next));
        }
        _sending = false;
    }

    private void Paint(int percent, bool muted)
    {
        _muted = muted;
        _percent.Text = $"{(muted ? 0 : percent)}";
        _level.Opacity = _picture.Opacity = muted ? 0.45 : 1;
        var action = muted ? "Volver a oír" : "Silenciar";
        AutomationProperties.SetName(_mute, $"{action} {_name}");
        ToolTip.SetTip(_mute, action);
    }

    private static Control Picture(string path)
    {
        if (path.Length == 0) return new BarGlyph(BarDrawing.Loud);
        var icon = Icons.TryGetValue(path, out var known) ? known : Icons[path] = LazyIcon.ForLauncher(path, likeMac: false, size: 48);
        var image = new Image { Width = Side, Height = Side, Source = icon.Image };
        RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.MediumQuality);
        if (icon.IsMissing) icon.PropertyChanged += (_, _) => image.Source = icon.Image;
        return image;
    }

    private static readonly Dictionary<string, LazyIcon> Icons = new(StringComparer.OrdinalIgnoreCase);
}
