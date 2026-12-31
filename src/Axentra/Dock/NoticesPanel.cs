using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Con los avisos de Axentra, Windows no enseña los suyos.</summary>
public static class Banners
{
    private static readonly Lock Turn = new();
    private static bool _isOver;

    /// <param name="isOurs">Los enseña Axentra.</param>
    public static void Follow(bool isOurs) => Task.Run(() =>
    {
        lock (Turn)
            try
            {
                if (_isOver) return;
                if (isOurs) WindowsBanners.Quiet(Notices.Apps(), Notices.Calls(), Services.BannersFile, Services.Registry);
                else WindowsBanners.Restore(Services.BannersFile, Services.Registry);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException) { Services.Log.Write($"Error en los avisos de Windows: {e.Message}"); }
    });

    /// <summary>Axentra se cierra: todo como estaba.</summary>
    public static void GiveBack()
    {
        lock (Turn)
            try { _isOver = true; WindowsBanners.Restore(Services.BannersFile, Services.Registry); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException) { Services.Log.Write($"Error al devolver los avisos de Windows: {e.Message}"); }
    }
}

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
        var fresh = _known is null || SharedFile.Load<BannerNotes>(Services.BannersFile) is not { } banners ? [] : all.Where(n => !_known.Contains(n.Id) && DateTime.Now - n.At < TimeSpan.FromMinutes(1) && WindowsBanners.MayShow(n.App, banners, Services.Registry)).Reverse().ToList();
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

/// <summary>El centro de notificaciones: las de cada programa juntas y, debajo, los widgets elegidos.</summary>
public sealed class NoticesPanel : BarPanel
{
    public const string PanelName = "Notificaciones";
    private readonly StackPanel _list = new() { Spacing = 10 };
    private readonly TextBlock _none = Text("No tienes notificaciones.", "muted");
    private readonly Button _clear = new() { Content = "Borrar todas", MinWidth = 0, MinHeight = 0, Height = 28, Padding = new(12, 0) };
    private readonly Dictionary<string, NoticeGroup> _groups = [];
    private readonly ToggleSwitch _arrive = new(), _quiet = new();
    private readonly WidgetBoard _widgets;
    private readonly double _scale;
    private bool _isReading;

    /// <param name="tallest">Lo más alto que cabe.</param>
    public NoticesPanel(double scale, double tallest, Weather weather) : base(PanelName, 348, TimeSpan.FromSeconds(1))
    {
        _scale = scale;
        _widgets = new(weather);
        var settings = DockSettings.Load(Services.DockFile);
        Avalonia.Automation.AutomationProperties.SetName(_clear, "Borrar todas las notificaciones");
        Avalonia.Automation.AutomationProperties.SetName(_arrive, "Avisos con el diseño de Axentra");
        Avalonia.Automation.AutomationProperties.SetName(_quiet, "No molestar");
        _clear.Click += (_, _) => Drop(NoticeBoard.Now ?? []);
        (_arrive.IsChecked, _quiet.IsChecked) = (settings.ShowsNotices, settings.Silent);
        _arrive.IsCheckedChanged += (_, _) => { var on = _arrive.IsChecked == true; _ = Task.Run(() => DockSettings.Change(Services.DockFile, s => s.ShowsNotices = on)); Banners.Follow(on); };
        _quiet.IsCheckedChanged += async (_, _) =>
        {
            var on = _quiet.IsChecked == true;
            await Task.Run(() => DockSettings.Change(Services.DockFile, s => s.Silent = on));
            _ = DockControl.ApplyAsync();
        };
        // El margen va dentro de lo que se desplaza: así la barra de desplazamiento no pisa las tarjetas.
        var all = new StackPanel { Spacing = 10, Margin = new(Around), Children = { Head(PanelName, _clear), Card(Row(Text("No molestar"), _quiet), 12), _none, _list, _widgets, Card(Row(Text("Avisos con el diseño de Axentra"), _arrive), 12), SettingsLink("Ajustes de notificaciones", "ms-settings:notifications") } };
        Body.Margin = new(0);
        _none.Margin = new(8, 0);
        Body.Children.Add(new ScrollViewer { MaxHeight = tallest, Content = all });
        _ = Task.Run(NoticeBoard.MarkSeen);
    }

    protected override async void Refresh()
    {
        _widgets.Update();
        Show(NoticeBoard.Now ?? []);
        if (_isReading) return;
        _isReading = true;
        await Task.Run(NoticeBoard.Read);
        _isReading = false;
        Show(NoticeBoard.Now ?? []);
    }

    // El programa de la más nueva va primero. Solo se hace lo nuevo y se quita lo que ya no está: así no parpadea.
    private void Show(IReadOnlyList<Notice> notices)
    {
        (_none.IsVisible, _clear.IsVisible) = (notices.Count == 0, notices.Count > 0);
        var groups = notices.GroupBy(n => n.App).ToList();
        foreach (var gone in _groups.Keys.Except(groups.Select(g => g.Key)).ToList())
        {
            _list.Children.Remove(_groups[gone]);
            _groups.Remove(gone);
        }
        for (var i = 0; i < groups.Count; i++)
        {
            if (!_groups.TryGetValue(groups[i].Key, out var group)) _list.Children.Insert(Math.Min(i, _list.Children.Count), _groups[groups[i].Key] = group = new(_scale, Close, Drop));
            else if (_list.Children.IndexOf(group) is var at && at != i) _list.Children.Move(at, i);
            group.Show([.. groups[i]]);
        }
    }

    // Se apagan al momento, y mientras tanto se quitan de Windows.
    private async void Drop(IReadOnlyList<Notice> gone)
    {
        foreach (var group in _groups.Values) group.Fade(gone);
        var removing = Task.Run(() => NoticeBoard.Remove(gone));
        await Task.WhenAll(removing, Task.Delay(Motion.IsEnabled ? 120 : 0));
        Show(NoticeBoard.Now ?? []);
    }
}

/// <summary>Las de un programa. Con varias enseña la última y cuántas hay más; se despliega y se vuelve a juntar.</summary>
public sealed class NoticeGroup : StackPanel
{
    private readonly StackPanel _cards = new() { Spacing = 6 };
    private readonly Dictionary<long, (Control Card, TextBlock Ago)> _made = [];
    private readonly FineText _more = new() { FontSize = 12 };
    private readonly Button _open, _remove;
    private readonly Grid _foot;
    private readonly double _scale;
    private readonly Action _opened;
    private readonly Action<IReadOnlyList<Notice>> _drop;
    private IReadOnlyList<Notice> _all = [];
    private bool _isOpen;

    public NoticeGroup(double scale, Action opened, Action<IReadOnlyList<Notice>> drop)
    {
        (_scale, _opened, _drop, Spacing) = (scale, opened, drop, 2);
        _more.Classes.Add("muted");
        _open = new Button { Classes = { "flat" }, Content = _more, Height = 26, MinHeight = 0, MinWidth = 0, Padding = new(10, 0), CornerRadius = new(BarPanel.ItemCorner), HorizontalAlignment = HorizontalAlignment.Left };
        _open.Click += (_, _) => { _isOpen = !_isOpen; Show(_all); };
        _remove = new Button { Classes = { "flat" }, Content = new FineText { Text = "Borrar grupo", FontSize = 12 }, Height = 26, MinHeight = 0, MinWidth = 0, Padding = new(10, 0), CornerRadius = new(BarPanel.ItemCorner) };
        _remove.Click += (_, _) => _drop(_all);
        _foot = BarPanel.Row(_open, _remove);
        Children.AddRange([_cards, _foot]);
    }

    public void Show(IReadOnlyList<Notice> all)
    {
        _all = all;
        _foot.IsVisible = all.Count > 1;
        var name = all[0].AppName;
        _more.Text = _isOpen ? "Juntar" : $"{all.Count - 1} más de {name}";
        Avalonia.Automation.AutomationProperties.SetName(_open, _isOpen ? $"Juntar las de {name}" : $"Ver {all.Count - 1} más de {name}");
        Avalonia.Automation.AutomationProperties.SetName(_remove, $"Borrar todas las de {name}");
        var shown = _isOpen ? all : [all[0]];
        var ids = shown.Select(n => n.Id).ToHashSet();
        foreach (var id in _made.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            _cards.Children.Remove(_made[id].Card);
            _made.Remove(id);
        }
        for (var i = 0; i < shown.Count; i++)
        {
            var notice = shown[i];
            if (!_made.TryGetValue(notice.Id, out var made)) _cards.Children.Insert(Math.Min(i, _cards.Children.Count), (_made[notice.Id] = made = Make(notice)).Card);
            made.Ago.Text = Format.Ago(notice.At, DateTime.Now);
        }
    }

    private (Control, TextBlock) Make(Notice notice)
    {
        var (card, ago) = NoticeCard.Make(notice, _scale, _opened, () => _drop([notice]));
        ToolTip.SetTip(ago, notice.At.ToString("f")); // el día y la hora completos
        if (Motion.IsEnabled) card.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];
        return (card, ago);
    }

    public void Fade(IReadOnlyList<Notice> gone)
    {
        foreach (var notice in gone) if (_made.TryGetValue(notice.Id, out var made)) made.Card.Opacity = 0;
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
            Open(notice);
        };
        var close = new Button { Margin = new(0, 5, 6, 0), VerticalAlignment = VerticalAlignment.Top };
        BarPanel.MakeCross(close, $"Quitar {notice.Title}", "Quitar");
        close.Click += (_, _) => dropped();
        return (new Panel { Children = { open, close } }, ago);
    }

    /// <summary>Abre lo suyo en su programa y la quita. Las de Axentra las abre quien las enseña.</summary>
    public static void Open(Notice notice)
    {
        if (notice.Id == Notice.Own) return;
        _ = Task.Run(() =>
        {
            try { Notices.Open(notice); }
            catch (Exception e) when (e is IOException or Win32Exception or InvalidOperationException) { Services.Log.Write($"Error al abrir una notificación de {notice.AppName}: {e.Message}"); }
            NoticeBoard.Remove([notice]);
        });
    }

    /// <summary>La recién llegada: el mismo margen por los cuatro lados, el icono centrado, y la cruz y los botones solo con el ratón encima.</summary>
    /// <param name="count">Cuántas hay en su montón.</param>
    /// <param name="later">Verla más tarde; null si no se ofrece.</param>
    /// <param name="resized">Cambia lo que ocupa.</param>
    public static Panel MakeToast(Notice notice, int count, double scale, Action pressed, Action dropped, Action? later, Action<Action> resized, double corner)
    {
        const double margin = 14, side = 40;
        var (title, ago) = (BarPanel.Text(notice.Title.Length > 0 ? notice.Title : notice.AppName, "strong"), BarPanel.Text(count > 1 ? $"{count} avisos" : "ahora", "muted"));
        (title.TextWrapping, ago.FontSize, ago.Margin) = (TextWrapping.NoWrap, 12, new(10, 0, 0, 0));
        var words = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { BarPanel.Row(Cut(title, 1), ago) } };
        if (notice.Text.Length > 0) words.Children.Add(Cut(BarPanel.Text(notice.Text), 2));
        var picture = Picture(notice.App, scale, side);
        picture.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(words, 1);
        var open = new Button
        {
            Classes = { "flat", "bare" }, Content = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { picture, words } },
            Padding = new(margin), CornerRadius = new(corner), Height = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Avalonia.Automation.AutomationProperties.SetName(open, count > 1 ? $"{notice.AppName}: {count} avisos" : $"{notice.AppName}: {notice.Title}");
        ToolTip.SetTip(ago, notice.AppName);
        open.Click += (_, _) => pressed();
        var rows = new StackPanel { Children = { open } };
        if (count == 1)
        {
            Button Choice(string text, Action act)
            {
                var button = new Button { Content = new FineText { Text = text, FontSize = 13, FontWeight = FontWeight.SemiBold }, Height = 32, MinHeight = 0, MinWidth = 0, Padding = new(8, 0), CornerRadius = new(10), HorizontalAlignment = HorizontalAlignment.Stretch };
                button.Click += (_, _) => act();
                return button;
            }
            var choices = new Grid { ColumnDefinitions = new(later is null ? "*" : "*,*"), ColumnSpacing = 8, Margin = new(margin, 0, margin, margin), IsVisible = false, Children = { Choice("Abrir", pressed) } };
            if (later is not null)
            {
                var wait = Choice("Más tarde", later);
                ToolTip.SetTip(wait, "Vuelve a salir en diez minutos");
                Grid.SetColumn(wait, 1);
                choices.Children.Add(wait);
            }
            rows.Children.Add(choices);
            // Al salir los botones la tarjeta crece: se espera un poco, para no mover lo que se iba a pulsar.
            rows.PointerEntered += (_, _) => Avalonia.Threading.DispatcherTimer.RunOnce(() => { if (rows.IsPointerOver && !choices.IsVisible) resized(() => choices.IsVisible = true); }, TimeSpan.FromMilliseconds(450));
            rows.PointerExited += (_, _) => { if (choices.IsVisible) resized(() => choices.IsVisible = false); };
        }
        var close = new Button { Margin = new(-7, -7, 0, 0), VerticalAlignment = VerticalAlignment.Top, Opacity = 0 };
        BarPanel.MakeCross(close, count > 1 ? $"Quitar los {count} de {notice.AppName}" : $"Quitar {notice.Title}", "Quitar");
        close.Classes.Add("bare");
        close.Content = new Border
        {
            Width = 22, Height = 22, CornerRadius = new(11), Background = new SolidColorBrush(Color.Parse("#F4F6F8")), BoxShadow = BoxShadows.Parse("0 1 4 0 #50000000"),
            Child = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L7,7 M7,0 L0,7"), Stroke = new SolidColorBrush(Color.Parse("#1B2733")), StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        (close.HorizontalAlignment, close.Width, close.Height, close.CornerRadius) = (HorizontalAlignment.Left, 22, 22, new(11));
        close.Click += (_, _) => dropped();
        if (Motion.IsEnabled) close.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];
        var all = new Panel { Children = { rows, close } };
        all.PointerEntered += (_, _) => close.Opacity = 1;
        all.PointerExited += (_, _) => close.Opacity = 0;
        return all;
    }

    private static TextBlock Cut(TextBlock text, int lines)
    {
        (text.MaxLines, text.TextTrimming) = (lines, TextTrimming.CharacterEllipsis);
        return text;
    }

    private static Control Picture(string app, double scale, double side = PictureSide)
    {
        var pixels = (int)Math.Round(side * scale);
        var image = new Image { Width = pixels / scale, Height = pixels / scale };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        var stand = new BarGlyph(BarDrawing.Bell) { HorizontalAlignment = HorizontalAlignment.Center };
        if (!Pictures.TryGetValue((app, pixels), out var lazy)) Pictures[(app, pixels)] = lazy = app.Length == 0 ? new(() => IconReader.LargeForPath(Environment.ProcessPath!)) : LazyIcon.ForNotice(app, pixels);
        void Put() => (image.Source, stand.IsVisible) = (lazy.Image, lazy.IsMissing);
        Put();
        if (lazy.IsMissing) lazy.PropertyChanged += (_, _) => Put();
        return new Panel { Width = side, VerticalAlignment = VerticalAlignment.Center, Children = { stand, image } };
    }
}
