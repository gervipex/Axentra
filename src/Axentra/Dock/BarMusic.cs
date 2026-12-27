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
    private readonly FineText _title = new() { FontSize = 11.5, FontWeight = FontWeight.SemiBold }, _artist = new() { FontSize = 10, Opacity = 0.75 };
    private readonly StackPanel _texts;
    private readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    private readonly BarGlyph _toggleGlyph = new(BarDrawing.Pause) { Width = 14, Height = 14 };
    private readonly Button _back, _toggle, _next;
    private MusicNow? _shown;
    private bool _hasRoom = true;

    public BarMusic()
    {
        (Orientation, Spacing, VerticalAlignment, IsVisible) = (Orientation.Horizontal, 2, VerticalAlignment.Center, false);
        foreach (var text in new[] { _title, _artist }) (text.TextWrapping, text.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var note = new BarGlyph(BarDrawing.Note) { HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapInterpolationMode(_cover, BitmapInterpolationMode.HighQuality);
        var picture = new Border { Width = Side, Height = Side, CornerRadius = new(6), ClipToBounds = true, Child = new Panel { Children = { note, _cover } } };
        picture.Bind(Border.BackgroundProperty, picture.GetResourceObservable("Groove"));
        _texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(7, 0, 4, 0), Children = { _title, _artist } };
        _back = Make(new BarGlyph(BarDrawing.Previous) { Width = 14, Height = 14 }, "Canción anterior", Music.Previous);
        _toggle = Make(_toggleGlyph, "Pausa", Music.Toggle);
        _next = Make(new BarGlyph(BarDrawing.Next) { Width = 14, Height = 14 }, "Canción siguiente", Music.Next);
        Children.AddRange([picture, _texts, _back, _toggle, _next]);
    }

    public IEnumerable<Button> Buttons => [_back, _toggle, _next];

    /// <summary>En una pantalla estrecha el nombre se acorta, y en una muy estrecha se quita.</summary>
    /// <param name="wide">Ancho de la barra a su tamaño normal.</param>
    public void Fit(double wide)
    {
        const double roomy = 1700, least = 1250;
        _title.MaxWidth = _artist.MaxWidth = wide >= roomy ? 170 : 110;
        _hasRoom = wide >= least;
        _texts.IsVisible = _hasRoom;
    }

    private Button Make(Control icon, string name, Action act)
    {
        var button = new Button { Classes = { "flat" }, Content = icon, Width = 24, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(7), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Label(button, name);
        button.Click += async (_, _) =>
        {
            await Task.Run(act);
            await Task.Delay(250); // el programa tarda un poco en decir que ha cambiado
            if (IsVisible && await Task.Run(Music.Read) is { } now) Show(now);
        };
        return button;
    }

    private static void Label(Button button, string name)
    {
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
    }

    public async void Show(MusicNow? now)
    {
        if (now == _shown) return;
        var isOther = now?.Title != _shown?.Title || now?.Artist != _shown?.Artist || now?.App != _shown?.App;
        _shown = now;
        IsVisible = now is not null;
        if (now is not null)
        {
            (_title.Text, _artist.Text, _artist.IsVisible) = (now.Title, now.Artist, now.Artist.Length > 0);
            ToolTip.SetTip(_texts, now.Artist.Length > 0 ? $"{now.Title}, {now.Artist}" : now.Title);
            (_back.IsEnabled, _next.IsEnabled) = (now.CanGoBack, now.CanGoOn);
            _toggleGlyph.Drawing = now.IsPlaying ? BarDrawing.Pause : BarDrawing.Play;
            Label(_toggle, now.IsPlaying ? "Pausa" : "Reproducir");
        }
        if (!isOther) return;
        var cover = now is null ? null : await Task.Run(Picture);
        if (_shown?.Title != now?.Title || _shown?.Artist != now?.Artist) { cover?.Dispose(); return; } // ya suena otra
        var old = _cover.Source as Bitmap;
        _cover.Source = cover;
        old?.Dispose();
    }

    // Se guarda al tamaño al que se ve: las hay de miles de píxeles.
    private static Bitmap? Picture()
    {
        if (Music.Cover() is not { } bytes) return null;
        try { return Bitmap.DecodeToWidth(new MemoryStream(bytes), (int)Side * 3, BitmapInterpolationMode.HighQuality); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException) { return null; }
    }
}
