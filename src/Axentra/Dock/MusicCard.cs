using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Lo que está sonando, con su carátula y los botones. Si no suena nada no se enseña.</summary>
public sealed class MusicCard : Border
{
    private const double Side = 46;
    private readonly TextBlock _title = BarPanel.Text("", "strong"), _artist = BarPanel.Text("", "muted");
    private readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    private readonly Avalonia.Controls.Shapes.Path _note = BarPanel.Line(Icons.Music), _play = BarPanel.Line(Icons.ForAction("reproducir"));
    private readonly Button _back, _toggle, _next;
    private MusicNow? _shown;
    private bool _reading;

    public MusicCard()
    {
        (CornerRadius, Padding, IsVisible) = (new(BarPanel.CardCorner), new(12), false);
        this.Bind(BackgroundProperty, this.GetResourceObservable("Pressable"));
        foreach (var text in new[] { _title, _artist }) (text.TextWrapping, text.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        _artist.FontSize = 12;
        (_note.Width, _note.Height, _note.HorizontalAlignment, _note.VerticalAlignment) = (20, 20, HorizontalAlignment.Center, VerticalAlignment.Center);
        var picture = new Border { Width = Side, Height = Side, CornerRadius = new(BarPanel.ItemCorner), ClipToBounds = true, Child = new Panel { Children = { _note, _cover } } };
        picture.Bind(BackgroundProperty, picture.GetResourceObservable("Groove"));
        (_back, _toggle, _next) = (Round(BarPanel.Line(Icons.ForAction("anterior")), "Canción anterior", Music.Previous), Round(_play, "Pausa", Music.Toggle), Round(BarPanel.Line(Icons.ForAction("siguiente")), "Canción siguiente", Music.Next));
        var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { _back, _toggle, _next } };
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(buttons, 2);
        Child = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Children = { picture, texts, buttons } };
    }

    private Button Round(Avalonia.Controls.Shapes.Path icon, string name, Action act)
    {
        (icon.Width, icon.Height) = (20, 20);
        var button = new Button { Classes = { "flat" }, Content = icon, Width = 34, Height = 34, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(17), HorizontalContentAlignment = HorizontalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += async (_, _) =>
        {
            await Task.Run(act);
            await Task.Delay(250); // el programa tarda un poco en decir que ha cambiado
            Refresh();
        };
        return button;
    }

    public async void Refresh()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var now = await Task.Run(Music.Read);
            if (now == _shown) return;
            var isOther = now?.Title != _shown?.Title || now?.Artist != _shown?.Artist;
            _shown = now;
            Show(now);
            if (now is null || !isOther) return;
            var cover = await Task.Run(Picture);
            (_cover.Source as Bitmap)?.Dispose();
            _cover.Source = cover;
        }
        finally { _reading = false; }
    }

    private void Show(MusicNow? now)
    {
        IsVisible = now is not null;
        if (now is null) return;
        (_title.Text, _artist.Text, _artist.IsVisible) = (now.Title, now.Artist, now.Artist.Length > 0);
        ToolTip.SetTip(_title, now.Title);
        (_back.IsEnabled, _next.IsEnabled) = (now.CanGoBack, now.CanGoOn);
        _play.Data = Geometry.Parse(now.IsPlaying ? Icons.Pause : Icons.ForAction("reproducir"));
        var name = now.IsPlaying ? "Pausa" : "Reproducir";
        Avalonia.Automation.AutomationProperties.SetName(_toggle, name);
        ToolTip.SetTip(_toggle, name);
    }

    // Se guarda al tamaño al que se ve: las hay de miles de píxeles.
    private static Bitmap? Picture()
    {
        if (Music.Cover() is not { } bytes) return null;
        try { return Bitmap.DecodeToWidth(new MemoryStream(bytes), (int)Side * 2, BitmapInterpolationMode.HighQuality); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException) { return null; }
    }
}
