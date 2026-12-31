using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>
/// Las notificaciones recién llegadas, junto a la hora. Entran desde la derecha, las de un programa se juntan en un montón que se abre al pulsarlo, y se van solas, menos con el ratón encima.
/// No quitan el foco a lo que se esté haciendo.
/// </summary>
public sealed class NoticeToast : Window
{
    private const double Edge = 12, Space = 10, Wide = 356, Tallest = 620;
    private const int MostPiles = 3;
    private static readonly TimeSpan Stay = TimeSpan.FromSeconds(6), Linger = TimeSpan.FromSeconds(2);
    private static readonly Dictionary<ScreenRect, NoticeToast> Shown = [];

    /// <summary>Se ha pedido ver una más tarde. Sin nadie que se encargue, no se ofrece.</summary>
    public static Action<Notice>? Later { get; set; }

    private readonly StackPanel _list;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly bool _isBelow;
    private readonly double _size, _scale;
    private readonly Backdrop? _behind;
    private double _used;
    private int _moves;

    /// <param name="bar">Alto de la barra de cristal, que está abajo. Null con la de arriba.</param>
    /// <param name="edge">Borde de la barra, en píxeles: de ahí sale.</param>
    /// <param name="open">Lo que hace al pulsarla, si no es de otro programa.</param>
    public static NoticeToast Show(Notice notice, Core.Monitor screen, int? bar, int edge, Action? open = null)
    {
        if (!Shown.TryGetValue(screen.Area, out var toast))
        {
            toast = Shown[screen.Area] = new NoticeToast(screen, bar, edge);
            toast.Closed += (_, _) => { if (Shown.GetValueOrDefault(screen.Area) == toast) Shown.Remove(screen.Area); };
            toast.Show();
            OpenWindows.MakePanel(toast.TryGetPlatformHandle()!.Handle);
        }
        toast.Add(notice, open);
        return toast;
    }

    /// <summary>Con el panel abierto o un juego delante sobran.</summary>
    public static void CloseAll() { foreach (var toast in Shown.Values.ToList()) toast.Close(); }

    private NoticeToast(Core.Monitor screen, int? bar, int edge)
    {
        _isBelow = bar is not null;
        _size = BarPanel.SizeFor(bar ?? DockSettings.NormalBar);
        _scale = screen.Scale;
        Title = "Notificación de Axentra";
        WindowDecorations = WindowDecorations.None;
        (CanResize, ShowInTaskbar, ShowActivated, Topmost) = (false, false, false, true);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));
        // La ventana no cambia de tamaño: lo que se mueve va dentro, y solo cuenta la parte en la que hay algo.
        var room = (_isBelow ? edge - screen.Area.Top : screen.Area.Bottom - edge) / _scale;
        (Width, Height) = (Math.Min(Wide * _size + 2 * Edge, screen.Area.Width / _scale), Math.Max(100, Math.Min(Tallest, room)));
        var (width, height) = ((int)Math.Round(Width * _scale), (int)Math.Round(Height * _scale));
        var place = new PixelRect(screen.Area.Right - width, _isBelow ? edge - height : edge, width, height);
        Position = place.Position;
        _behind = Backdrop.Capture(place);
        if (_behind is { } behind) RequestedThemeVariant = behind.Light < 0.55 ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        _list = new StackPanel { Spacing = Space, Margin = new(Edge), VerticalAlignment = _isBelow ? VerticalAlignment.Bottom : VerticalAlignment.Top };
        Content = _list;
        _timer.Tick += (_, _) => Look();
        Opened += (_, _) => Clip();
        Closed += (_, _) => _timer.Stop();
    }

    private IEnumerable<NoticePile> Piles => _list.Children.OfType<NoticePile>().Where(p => !p.IsLeaving);

    private void Add(Notice notice, Action? open)
    {
        var pile = Piles.FirstOrDefault(p => p.App == notice.App);
        if (pile is not null && pile.Has(notice)) return;
        Rearrange(() =>
        {
            if (pile is null)
            {
                pile = new NoticePile(notice.App, _behind, _size, _scale, Drop, Rearrange);
                if (Piles.Count() >= MostPiles) _list.Children.Remove(_isBelow ? Piles.First() : Piles.Last());
                // La más nueva, junto a la barra.
                _list.Children.Insert(_isBelow ? _list.Children.Count : 0, pile);
            }
            else if (!pile.IsOpen && _list.Children.IndexOf(pile) != (_isBelow ? _list.Children.Count - 1 : 0))
            {
                _list.Children.Remove(pile);
                _list.Children.Insert(_isBelow ? _list.Children.Count : 0, pile);
            }
            pile.Add(notice, open);
            pile.Until = DateTime.UtcNow + Stay;
        });
        pile!.Enter(Width);
        _timer.Start();
    }

    // Se va hacia la derecha, por donde ha venido.
    private async void Drop(NoticePile pile)
    {
        if (pile.IsLeaving) return;
        pile.IsLeaving = true;
        pile.IsHitTestVisible = false;
        if (Motion.IsEnabled)
        {
            Glide.Slide(pile, Width, true);
            await Task.Delay(Glide.SlideTime(true));
        }
        if (!Piles.Any()) { Close(); return; }
        Rearrange(() => _list.Children.Remove(pile));
    }

    private void Look()
    {
        var now = DateTime.UtcNow;
        if (IsPointerOver) { foreach (var pile in Piles) if (pile.Until < now + Linger) pile.Until = now + Linger; return; }
        foreach (var pile in Piles.Where(p => p.Until <= now).ToList()) Drop(pile);
    }

    /// <summary>Cambia algo de sitio, y lo demás se corre con suavidad.</summary>
    private void Rearrange(Action change)
    {
        var before = Piles.ToDictionary(p => p, Top);
        change();
        UpdateLayout();
        if (Motion.IsEnabled) foreach (var (pile, top) in before) if (pile.Parent is not null && Math.Abs(top - Top(pile)) > 0.5) Glide.Shift(pile, top - Top(pile));
        Clip();
    }

    // De abajo arriba, lo que no se mueve es el borde de abajo.
    private double Top(NoticePile pile) => _isBelow ? pile.Bounds.Bottom + _list.Bounds.Top : pile.Bounds.Top + _list.Bounds.Top;

    // El resto de la ventana no está: los clics llegan a lo que hay detrás. Mientras algo se mueve cuenta también lo de antes.
    private new void Clip()
    {
        if (TryGetPlatformHandle() is not { } own) return;
        var used = _list.Children.Count == 0 ? 0 : Math.Min(Height, _list.Bounds.Height + 2 * Edge);
        Put(Math.Max(used, _used));
        _used = used;
        var move = ++_moves;
        if (Motion.IsEnabled) DispatcherTimer.RunOnce(() => { if (move == _moves && IsVisible) Put(used); }, Glide.SlideTime(false));
        else Put(used);

        void Put(double tall)
        {
            var (width, height, part) = ((int)Math.Round(Width * _scale), (int)Math.Round(Height * _scale), (int)Math.Ceiling(tall * _scale));
            OpenWindows.Clip(own.Handle, new ScreenRect { Right = width, Top = _isBelow ? height - part : 0, Bottom = _isBelow ? height : part });
        }
    }
}

/// <summary>Las recién llegadas de un programa: una tarjeta, con las demás asomando por debajo, o todas al abrirlo.</summary>
public sealed class NoticePile : StackPanel
{
    private const double Corner = 18, Peek = 7;
    private const int Most = 4;
    private readonly List<(Notice Notice, Action? Open)> _all = [];
    private readonly Backdrop? _behind;
    private readonly double _size, _scale;
    private readonly Action<NoticePile> _drop;
    private readonly Action<Action> _rearrange;
    private int _count;
    private bool _isOpen;
    public bool IsOpen => _isOpen;

    public string App { get; }
    public DateTime Until { get; set; }
    public bool IsLeaving { get; set; }

    public NoticePile(string app, Backdrop? behind, double size, double scale, Action<NoticePile> drop, Action<Action> rearrange)
    {
        (App, _behind, _size, _scale, _drop, _rearrange) = (app, behind, size, scale, drop, rearrange);
        Spacing = 10;
    }

    public bool Has(Notice notice) => notice.Id != Notice.Own && _all.Any(n => n.Notice.Id == notice.Id);

    public void Add(Notice notice, Action? open)
    {
        _count++;
        _all.Insert(0, (notice, open));
        if (_all.Count > Most) _all.RemoveAt(Most);
        Draw();
    }

    /// <summary>La que acaba de llegar entra desde la derecha.</summary>
    public void Enter(double from)
    {
        if (!Motion.IsEnabled) return;
        var fresh = _all.Count == 1 ? this : _isOpen ? Children[1] : ((Panel)Children[0]).Children[^1];
        Dispatcher.UIThread.Post(() => Glide.Slide(fresh, from, false), DispatcherPriority.Loaded);
    }

    private void Draw()
    {
        Children.Clear();
        if (_isOpen && _all.Count > 1)
        {
            var less = new Button { Classes = { "flat" }, Content = new FineText { Text = "Ver menos", FontSize = 12 * _size, FontWeight = FontWeight.SemiBold }, Height = 28 * _size, Padding = new(14 * _size, 0), CornerRadius = new(14 * _size) };
            less.Click += (_, _) => _rearrange(() => { _isOpen = false; Draw(); });
            Children.Add(new Panel { HorizontalAlignment = HorizontalAlignment.Right, Children = { Glass(14 * _size), less } });
            foreach (var one in _all) Children.Add(Card(one.Notice, one.Open, 1));
            return;
        }
        var (last, open) = _all[0];
        var pile = new Panel();
        for (var i = Math.Min(2, _all.Count - 1); i > 0; i--)
        {
            var slab = Glass(Corner * _size);
            slab.Margin = new(10 * i * _size, 24 * _size, 10 * i * _size, (Math.Min(2, _all.Count - 1) - i) * Peek * _size);
            pile.Children.Add(slab);
        }
        var card = Card(last, open, _all.Count > 1 ? _count : 1);
        card.Margin = new(0, 0, 0, Math.Min(2, _all.Count - 1) * Peek * _size);
        pile.Children.Add(card);
        Children.Add(pile);
    }

    private Panel Glass(double radius)
    {
        var glass = new LiquidGlass { Radius = radius, Strength = BarPanel.Cover, Adapts = true, Behind = _behind };
        glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("Card"));
        glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        return new Panel { Children = { new Border { CornerRadius = new(radius), BoxShadow = BoxShadows.Parse("0 2 10 0 #3A000000") }, glass } };
    }

    private Panel Card(Notice notice, Action? open, int count)
    {
        var isPile = count > 1;
        void Remove(IReadOnlyList<Notice> gone)
        {
            if (gone.Where(n => n.Id != Notice.Own).ToList() is { Count: > 0 } known) _ = Task.Run(() => NoticeBoard.Remove(known));
        }
        void Leave()
        {
            if (isPile || _all.Count == 1) { _drop(this); return; }
            _rearrange(() => { _all.RemoveAll(n => ReferenceEquals(n.Notice, notice)); _count = _all.Count; Draw(); });
        }
        var content = NoticeCard.MakeToast(notice, count, _scale * _size,
            pressed: () =>
            {
                if (isPile) { _rearrange(() => { _isOpen = true; Draw(); }); return; }
                open?.Invoke();
                NoticeCard.Open(notice);
                Leave();
            },
            dropped: () => { Remove(isPile ? [.. _all.Select(n => n.Notice)] : [notice]); Leave(); },
            later: isPile || NoticeToast.Later is not { } later ? null : () => { later(notice); Leave(); },
            resized: _rearrange, corner: Corner);
        CrispText.SetScale(content, _size * _scale);
        var card = Glass(Corner * _size);
        card.Children.Add(new LayoutTransformControl { LayoutTransform = new ScaleTransform(_size, _size), ClipToBounds = false, Child = content });
        return card;
    }
}
