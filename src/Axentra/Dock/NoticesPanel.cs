using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Las notificaciones que hay ahora, sin las que ya se han quitado. Se leen fuera del hilo que dibuja.</summary>
public static class NoticeBoard
{
    private static readonly Lock Turn = new();
    private static (long, long)? _stamp;
    private static NoticeNotes? _notes;

    /// <summary>null si este Windows no deja leerlas.</summary>
    public static IReadOnlyList<Notice>? Now { get; private set; } = [];
    public static bool HasNew => Now is { Count: > 0 } now && _notes is { } notes && now[0].At.ToUniversalTime() > notes.Seen;

    /// <summary>Las que han llegado desde la última vez, la más vieja primero. Las de antes de abrir Axentra no cuentan.</summary>
    public static event Action<IReadOnlyList<Notice>>? Arrived;
    private static HashSet<long>? _known;

    private static void Tell(IReadOnlyList<Notice> all)
    {
        var fresh = _known is null ? [] : all.Where(n => !_known.Contains(n.Id) && DateTime.Now - n.At < TimeSpan.FromMinutes(1) && Notices.MayShow(n.App)).Reverse().ToList();
        _known = all.Select(n => n.Id).ToHashSet();
        if (fresh.Count > 0) Arrived?.Invoke(fresh);
    }

    public static void Read()
    {
        lock (Turn)
        {
            var stamp = Notices.Stamp;
            if (stamp == _stamp) return;
            var all = Notices.Read();
            _stamp = stamp;
            if (all is null) { Now = null; return; }
            Tell(all);
            _notes ??= SharedFile.Load<NoticeNotes>(Services.NoticesFile);
            var ids = all.Select(n => n.Id).ToHashSet();
            // Lo que había antes de estrenar esto no cuenta como nuevo, y de lo que Windows ya no tiene no hace falta acordarse.
            if (_notes.Seen == default || _notes.Hidden.Any(id => !ids.Contains(id))) Save(n => { if (n.Seen == default) n.Seen = DateTime.UtcNow; n.Hidden.RemoveAll(id => !ids.Contains(id)); });
            var hidden = _notes.Hidden.ToHashSet();
            Now = all.Where(n => !hidden.Contains(n.Id)).ToList();
        }
    }

    private static readonly Dictionary<string, LinkInfo> Links = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _linksRead;

    // Leer todos los accesos cuesta: se hace al ver un programa nuevo, y no más de una vez cada varios minutos.
    private static LinkInfo? LinkOf(string app)
    {
        if (Links.TryGetValue(app, out var known)) return known;
        if (Notices.FileOf(app) is { } file) return Links[app] = new(file, file, "", null);
        if (DateTime.UtcNow - _linksRead < TimeSpan.FromMinutes(5)) return null;
        _linksRead = DateTime.UtcNow;
        foreach (var item in Core.Launcher.StartMenu())
            if (ShellLink.Read(item.Path) is { AppId: { } id } link) Links.TryAdd(id, link);
        return Links.GetValueOrDefault(app);
    }

    /// <summary>Sin ver, por programa del dock. Puede tardar: no se llama desde el hilo de la ventana.</summary>
    public static IReadOnlyDictionary<string, int> Counts()
    {
        lock (Turn)
        {
            if (Now is not { Count: > 0 } now || _notes is not { } notes) return new Dictionary<string, int>();
            return NoticeCounts.Count(now.Where(n => n.At.ToUniversalTime() > notes.Seen).Select(n => (NoticeCounts.KeyOf(n.App, LinkOf), n.At.ToUniversalTime())), notes.Seen, notes.Opened);
        }
    }

    /// <summary>Se está usando ese programa: lo suyo ya se ha visto.</summary>
    public static void MarkOpened(string key)
    {
        lock (Turn) Save(n =>
        {
            foreach (var old in n.Opened.Where(o => DateTime.UtcNow - o.Value > TimeSpan.FromDays(30)).Select(o => o.Key).ToList()) n.Opened.Remove(old);
            n.Opened[key.ToLowerInvariant()] = DateTime.UtcNow;
        });
    }

    public static void MarkSeen() { lock (Turn) Save(n => n.Seen = DateTime.UtcNow); }

    /// <summary>Quita estas de aquí y de Windows. Las que Windows no deja quitar no vuelven a salir aquí.</summary>
    public static void Remove(IReadOnlyList<Notice> gone)
    {
        lock (Turn)
        {
            var ids = gone.Select(n => n.Id).ToHashSet();
            Save(n => n.Hidden = n.Hidden.Union(ids).ToList());
            var left = Now?.Where(n => !ids.Contains(n.Id)).ToList() ?? [];
            Now = left;
            foreach (var app in gone.GroupBy(n => n.App))
                if (left.Any(n => n.App == app.Key) || !Notices.Clear(app.Key)) foreach (var notice in app) Notices.Remove(notice);
        }
    }

    private static void Save(Action<NoticeNotes> change)
    {
        try { _notes = SharedFile.Change(Services.NoticesFile, change); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { change(_notes ??= new()); }
    }
}

/// <summary>Las notificaciones de todos los programas, con el aspecto de los demás paneles.</summary>
public sealed class NoticesPanel : BarPanel
{
    public const string PanelName = "Notificaciones";
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _none = Text("No tienes notificaciones.", "muted");
    private readonly Button _clear = new() { Content = "Vaciar", MinWidth = 0, MinHeight = 0, Height = 28, Padding = new(12, 0) };
    private readonly Dictionary<long, (Control Card, TextBlock Ago)> _cards = [];
    private readonly ToggleSwitch _arrive = new();
    private readonly double _scale;
    private bool _isReading;

    public NoticesPanel(double scale) : base(PanelName, 340, TimeSpan.FromSeconds(1))
    {
        _scale = scale;
        Avalonia.Automation.AutomationProperties.SetName(_clear, "Vaciar las notificaciones");
        _clear.Click += (_, _) => Drop(NoticeBoard.Now ?? []);
        Body.Children.AddRange([Row(Text(PanelName, "h2"), _clear), _none, new ScrollViewer { MaxHeight = 400, Content = _list }, Row(Text("Mostrarlas al llegar"), _arrive), SettingsLink("Ajustes de notificaciones", "ms-settings:notifications")]);
        Avalonia.Automation.AutomationProperties.SetName(_arrive, "Mostrarlas al llegar");
        _arrive.IsChecked = DockSettings.Load(Services.DockFile).ShowsNotices;
        _arrive.IsCheckedChanged += (_, _) => { var on = _arrive.IsChecked == true; _ = Task.Run(() => DockSettings.Change(Services.DockFile, s => s.ShowsNotices = on)); };
        _ = Task.Run(NoticeBoard.MarkSeen);
    }

    protected override async void Refresh()
    {
        Show(NoticeBoard.Now ?? []);
        if (_isReading) return;
        _isReading = true;
        await Task.Run(NoticeBoard.Read);
        _isReading = false;
        Show(NoticeBoard.Now ?? []);
    }

    // Solo se hacen las nuevas y se quitan las que ya no están: así no parpadea ni se pierde por dónde se iba leyendo.
    private void Show(IReadOnlyList<Notice> notices)
    {
        (_none.IsVisible, _clear.IsVisible) = (notices.Count == 0, notices.Count > 0);
        var ids = notices.Select(n => n.Id).ToHashSet();
        foreach (var id in _cards.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            _list.Children.Remove(_cards[id].Card);
            _cards.Remove(id);
        }
        for (var i = 0; i < notices.Count; i++)
        {
            var notice = notices[i];
            if (!_cards.TryGetValue(notice.Id, out var made)) _list.Children.Insert(Math.Min(i, _list.Children.Count), (_cards[notice.Id] = made = Card(notice)).Card);
            made.Ago.Text = Format.Ago(notice.At, DateTime.Now);
        }
    }

    private (Control, TextBlock) Card(Notice notice)
    {
        var (card, ago) = NoticeCard.Make(notice, _scale, Close, () => Drop([notice]));
        if (Motion.IsEnabled) card.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];
        return (card, ago);
    }

    // Se apagan al momento, y mientras tanto se quitan de Windows.
    private async void Drop(IReadOnlyList<Notice> gone)
    {
        foreach (var notice in gone) if (_cards.TryGetValue(notice.Id, out var made)) made.Card.Opacity = 0;
        var removing = Task.Run(() => NoticeBoard.Remove(gone));
        await Task.WhenAll(removing, Task.Delay(Motion.IsEnabled ? 120 : 0));
        Show(NoticeBoard.Now ?? []);
    }
}

/// <summary>Una notificación, igual en el panel y al llegar.</summary>
public static class NoticeCard
{
    private const double PictureSide = 28;
    private static readonly Dictionary<(string, int), LazyIcon> Pictures = [];

    /// <param name="opened">Se ha pulsado: se abre lo suyo.</param>
    /// <param name="dropped">Se ha pulsado la cruz.</param>
    public static (Panel Card, TextBlock Ago) Make(Notice notice, double scale, Action opened, Action dropped)
    {
        var (app, ago) = (BarPanel.Text(notice.AppName, "muted"), BarPanel.Text("", "muted"));
        (app.FontSize, ago.FontSize, app.TextWrapping, app.TextTrimming) = (12, 12, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        ago.Margin = new(0, 0, 26, 0);
        var words = new StackPanel { Spacing = 2, Children = { BarPanel.Row(app, ago) } };
        words.Children.Add(Cut(BarPanel.Text(notice.Title, "strong"), 2));
        if (notice.Text.Length > 0) words.Children.Add(Cut(BarPanel.Text(notice.Text), 4));
        var picture = Picture(notice.App, scale);
        Grid.SetColumn(words, 1);
        var open = new Button
        {
            Content = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10, Children = { picture, words } },
            Padding = new(10, 9), CornerRadius = new(BarPanel.CardCorner), Height = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Avalonia.Automation.AutomationProperties.SetName(open, $"{notice.AppName}: {notice.Title}");
        open.Click += (_, _) =>
        {
            opened();
            if (notice.Id == Notice.Own) return;
            _ = Task.Run(() =>
            {
                try { Notices.Open(notice); }
                catch (Exception e) when (e is IOException or Win32Exception or InvalidOperationException) { Services.Log.Write($"Error al abrir una notificación de {notice.AppName}: {e.Message}"); }
                NoticeBoard.Remove([notice]);
            });
        };
        var close = new Button { Margin = new(0, 5, 6, 0), VerticalAlignment = VerticalAlignment.Top };
        BarPanel.MakeCross(close, $"Quitar {notice.Title}", "Quitar");
        close.Click += (_, _) => dropped();
        return (new Panel { Children = { open, close } }, ago);
    }

    private static TextBlock Cut(TextBlock text, int lines)
    {
        (text.MaxLines, text.TextTrimming) = (lines, TextTrimming.CharacterEllipsis);
        return text;
    }

    private static Control Picture(string app, double scale)
    {
        var pixels = (int)Math.Round(PictureSide * scale);
        var image = new Image { Width = pixels / scale, Height = pixels / scale };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        var stand = new BarGlyph(BarDrawing.Bell) { HorizontalAlignment = HorizontalAlignment.Center };
        if (!Pictures.TryGetValue((app, pixels), out var lazy)) Pictures[(app, pixels)] = lazy = app.Length == 0 ? new(() => IconReader.LargeForPath(Environment.ProcessPath!)) : LazyIcon.ForNotice(app, pixels);
        void Put() => (image.Source, stand.IsVisible) = (lazy.Image, lazy.IsMissing);
        Put();
        if (lazy.IsMissing) lazy.PropertyChanged += (_, _) => Put();
        return new Panel { Width = PictureSide, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 2, 0, 0), Children = { stand, image } };
    }
}
