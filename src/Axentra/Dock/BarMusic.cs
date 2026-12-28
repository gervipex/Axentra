using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Lo que suena, en la barra de cristal: carátula, canción y los botones. Si no suena nada no ocupa sitio.</summary>
public sealed class BarMusic : StackPanel
{
    private const double Side = 24;
    private readonly FineText _title = new() { FontSize = 11.5, FontWeight = FontWeight.SemiBold }, _artist = new() { FontSize = 10, Opacity = 0.75, Margin = new(0, -2, 0, 0) };
    private readonly StackPanel _texts;
    private readonly SongLine _line = new() { Height = 2, Margin = new(0, 1, 0, 0) };
    private readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    private readonly BarGlyph _toggleGlyph = new(BarDrawing.Pause) { Width = 14, Height = 14 };
    private readonly Button _back, _toggle, _next;
    private readonly SongView _song;
    private bool _hasRoom = true;

    public BarMusic()
    {
        _song = new(Side, Write, picture => _cover.Source = picture);
        (Orientation, Spacing, VerticalAlignment, IsVisible) = (Orientation.Horizontal, 2, VerticalAlignment.Center, false);
        foreach (var text in new[] { _title, _artist }) (text.TextWrapping, text.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var note = new BarGlyph(BarDrawing.Note) { HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapInterpolationMode(_cover, BitmapInterpolationMode.HighQuality);
        var picture = new Border { Width = Side, Height = Side, CornerRadius = new(6), ClipToBounds = true, Child = new Panel { Children = { note, _cover } } };
        picture.Bind(Border.BackgroundProperty, picture.GetResourceObservable("Groove"));
        _texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(7, 0, 4, 0), Children = { _title, _artist, _line } };
        Opener = new Button { Classes = { "flat" }, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { picture, _texts } }, Height = double.NaN, MinWidth = 0, MinHeight = 0, Padding = new(4, 2), CornerRadius = new(7) };
        Label(Opener, SongPanel.PanelName);
        _back = Make(new BarGlyph(BarDrawing.Previous) { Width = 14, Height = 14 }, "Canción anterior", Music.Previous, SongView.Same);
        _toggle = Make(_toggleGlyph, "Pausa", Music.Toggle, SongView.Turned);
        _next = Make(new BarGlyph(BarDrawing.Next) { Width = 14, Height = 14 }, "Canción siguiente", Music.Next, SongView.Same);
        Children.AddRange([Opener, _back, _toggle, _next]);
    }

    /// <summary>La carátula y el nombre: abre el panel de la canción.</summary>
    public Button Opener { get; }
    public IEnumerable<Button> Buttons => [Opener, _back, _toggle, _next];

    /// <summary>En una pantalla estrecha el nombre se acorta, y en una muy estrecha se quita.</summary>
    /// <param name="wide">Ancho de la barra a su tamaño normal.</param>
    public void Fit(double wide)
    {
        const double roomy = 1700, least = 1250;
        _title.MaxWidth = _artist.MaxWidth = wide >= roomy ? 170 : 110;
        _hasRoom = wide >= least;
        _texts.IsVisible = _hasRoom;
    }

    private Button Make(Control icon, string name, Action act, Func<MusicNow, MusicNow> guess)
    {
        var button = new Button { Classes = { "flat" }, Content = icon, Width = 24, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(7), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Label(button, name);
        button.Click += async (_, _) => await _song.PressAsync(act, guess, () => MusicFeed.ForBar);
        return button;
    }

    private static void Label(Button button, string name)
    {
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
    }

    public void Show(MusicNow? now)
    {
        _song.Show(now);
        if (now is not null) _line.Show(MusicFeed.Line);
    }

    private void Write(MusicNow? now)
    {
        IsVisible = now is not null;
        if (now is null) return;
        (_title.Text, _artist.Text, _artist.IsVisible) = (now.Title, now.Artist, now.Artist.Length > 0);
        ToolTip.SetTip(Opener, now.Artist.Length > 0 ? $"{now.Title}, {now.Artist}" : now.Title);
        (_back.IsEnabled, _next.IsEnabled) = (now.CanGoBack, now.CanGoOn);
        _toggleGlyph.Drawing = now.IsPlaying ? BarDrawing.Pause : BarDrawing.Play;
        Label(_toggle, now.IsPlaying ? "Pausa" : "Reproducir");
    }
}
