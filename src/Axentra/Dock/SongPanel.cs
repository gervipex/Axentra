using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Raya fina que avanza con la canción. Solo se vuelve a dibujar cuando se nota.</summary>
public sealed class SongLine : Control
{
    private double _share;

    public void Show(MusicLine? line)
    {
        IsVisible = line is not null;
        var share = line is null ? 0 : line.PlaceAt(DateTime.UtcNow) / line.Length;
        if (Math.Abs(share - _share) * Bounds.Width < 0.4) return;
        _share = share;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!this.TryFindResource("Ink", ActualThemeVariant, out var found) || found is not IBrush ink) return;
        var (wide, tall) = (Bounds.Width, Bounds.Height);
        using (context.PushOpacity(0.28)) context.DrawRectangle(ink, null, new Rect(0, 0, wide, tall), tall / 2, tall / 2);
        if (_share > 0) context.DrawRectangle(ink, null, new Rect(0, 0, Math.Max(tall, wide * _share), tall), tall / 2, tall / 2);
    }
}

/// <summary>La canción que suena: carátula, botones, por dónde va y el volumen de su programa.</summary>
public sealed class SongPanel : BarPanel
{
    public const string PanelName = "Lo que suena";
    private const double Side = 88;
    private readonly TextBlock _title = Text("", "strong"), _artist = Text("", "muted"), _at = Text("", "muted"), _length = Text("", "muted");
    private readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    private readonly BarGlyph _toggleGlyph = new(BarDrawing.Pause) { Width = 20, Height = 20 };
    private readonly Button _back, _toggle, _next;
    private readonly Slider _place = new() { Minimum = 0, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _timeRow;
    private readonly Panel _volume = new();
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly SongView _song;
    private AppVolumeRow? _row;
    private string? _rowPath;
    private DateTime _heldUntil;
    private bool _reading, _isShowing;

    public SongPanel() : base(PanelName, 330, TimeSpan.FromSeconds(1))
    {
        _song = new(Side, Write, picture => _cover.Source = picture);
        var note = new BarGlyph(BarDrawing.Note) { Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center };
        var picture = new Border { Width = Side, Height = Side, CornerRadius = new(CardCorner), ClipToBounds = true, Child = new Panel { Children = { note, _cover } } };
        picture.Bind(BackgroundProperty, picture.GetResourceObservable("Groove"));
        RenderOptions.SetBitmapInterpolationMode(_cover, BitmapInterpolationMode.HighQuality);
        (_title.TextWrapping, _title.TextTrimming, _title.MaxLines) = (TextWrapping.Wrap, TextTrimming.CharacterEllipsis, 2);
        (_artist.TextWrapping, _artist.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        _back = Make(new BarGlyph(BarDrawing.Previous) { Width = 18, Height = 18 }, "Canción anterior", Music.Previous, SongView.Same);
        _toggle = Make(_toggleGlyph, "Pausa", Music.Toggle, SongView.Turned);
        _next = Make(new BarGlyph(BarDrawing.Next) { Width = 18, Height = 18 }, "Canción siguiente", Music.Next, SongView.Same);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new(-8, 4, 0, 0), Children = { _back, _toggle, _next } };
        var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist, buttons } };
        Grid.SetColumn(texts, 1);
        AutomationProperties.SetName(_place, "Por dónde va la canción");
        _place.RenderTransform = new TranslateTransform(0, -4.5); // su raya va más baja que el centro
        (_at.MinWidth, _length.MinWidth, _length.TextAlignment) = (30, 30, TextAlignment.Right);
        Grid.SetColumn(_place, 1);
        Grid.SetColumn(_length, 2);
        _timeRow = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Height = 36, Margin = new(0, -5, 0, -8), Children = { _at, _place, _length } };
        Body.Children.AddRange([new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14, Children = { picture, texts } }, _timeRow, _volume]);
        // Al arrastrar solo se le pide el último sitio, cuando se para.
        _place.ValueChanged += (_, e) =>
        {
            if (_isShowing) return;
            _at.Text = Clock(TimeSpan.FromSeconds(e.NewValue));
            _heldUntil = DateTime.UtcNow.AddSeconds(1.5);
            _settle.Stop();
            _settle.Start();
        };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            var place = TimeSpan.FromSeconds(_place.Value);
            _heldUntil = DateTime.UtcNow.AddSeconds(1.5); // el programa tarda en decir el sitio nuevo
            _ = Task.Run(() => Music.Move(place));
        };
        Closed += (_, _) => _settle.Stop();
    }

    private Button Make(Control icon, string name, Action act, Func<MusicNow, MusicNow> guess)
    {
        var button = new Button { Classes = { "flat" }, Content = icon, Width = 36, Height = 34, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(ItemCorner), HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += async (_, _) => await _song.PressAsync(act, guess, () => MusicFeed.Latest);
        return button;
    }

    public static string Clock(TimeSpan time) => time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    protected override async void Refresh()
    {
        if (_reading) return;
        _reading = true;
        var (now, apps) = await Task.Run(() => (MusicFeed.Read(TimeSpan.FromSeconds(0.9)), Volume.Apps()));
        _reading = false;
        if (now is null) { Close(); return; }
        _song.Show(now);
        ShowPlace(MusicFeed.Line);
        ShowVolume(MusicApp.Find(now.App, apps));
    }

    private void ShowPlace(MusicLine? line)
    {
        _timeRow.IsVisible = line is not null;
        if (line is null || DateTime.UtcNow < _heldUntil) return;
        var at = line.PlaceAt(DateTime.UtcNow);
        _isShowing = true;
        (_place.Maximum, _place.IsEnabled) = (line.Length.TotalSeconds, line.CanSeek);
        _place.Value = at.TotalSeconds;
        _isShowing = false;
        (_at.Text, _length.Text) = (Clock(at), Clock(line.Length));
    }

    private void ShowVolume(AppVolume? app)
    {
        _volume.IsVisible = app is not null;
        if (app is null) return;
        if (_rowPath != app.Path)
        {
            (_rowPath, _row) = (app.Path, new(app));
            _volume.Children.Clear();
            _volume.Children.Add(_row);
        }
        _row!.Show(app);
    }

    private void Write(MusicNow? now)
    {
        if (now is null) return;
        (_title.Text, _artist.Text, _artist.IsVisible) = (now.Title, now.Artist, now.Artist.Length > 0);
        (_back.IsEnabled, _next.IsEnabled) = (now.CanGoBack, now.CanGoOn);
        _toggleGlyph.Drawing = now.IsPlaying ? BarDrawing.Pause : BarDrawing.Play;
        var name = now.IsPlaying ? "Pausa" : "Reproducir";
        AutomationProperties.SetName(_toggle, name);
        ToolTip.SetTip(_toggle, name);
    }
}
