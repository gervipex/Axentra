using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Una notificación recién llegada, junto a la hora. Se va sola, menos con el ratón encima, y no quita el foco a lo que se esté haciendo.</summary>
public sealed class NoticeToast : Window
{
    private const double Shadow = 14, Wide = 340;
    private const int Most = 3;
    private static readonly TimeSpan Stay = TimeSpan.FromSeconds(6);
    private static readonly List<NoticeToast> Open = [];

    private readonly Panel _card;
    private readonly DispatcherTimer _timer = new() { Interval = Stay };
    private readonly Core.Monitor _screen;
    private readonly bool _isBelow;
    private readonly int _edge;
    private bool _isLeaving;

    /// <param name="bar">Alto de la barra de cristal, que está abajo. Null con la de arriba.</param>
    /// <param name="edge">Borde de la barra, en píxeles: de ahí sale.</param>
    /// <param name="open">Lo que hace al pulsarla, si no es de otro programa.</param>
    public static NoticeToast Show(Notice notice, Core.Monitor screen, int? bar, int edge, Action? open = null)
    {
        while (Open.Count >= Most) Open[0].Leave(false);
        var toast = new NoticeToast(notice, screen, bar, edge, open);
        toast.Appear();
        return toast;
    }

    /// <summary>Con el panel abierto o un juego delante sobran.</summary>
    public static void CloseAll() { foreach (var toast in Open.ToList()) toast.Leave(false); }

    private NoticeToast(Notice notice, Core.Monitor screen, int? bar, int edge, Action? open)
    {
        (_screen, _isBelow, _edge) = (screen, bar is not null, edge);
        var size = BarPanel.SizeFor(bar ?? DockSettings.NormalBar);
        Title = "Notificación de Axentra";
        WindowDecorations = WindowDecorations.None;
        (CanResize, ShowInTaskbar, ShowActivated, Topmost) = (false, false, false, true);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.Height;
        Width = Wide * size + 2 * Shadow;
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));
        Position = new PixelPoint(screen.Area.Left, screen.Area.Top); // así nace con la escala de su pantalla
        var glass = new LiquidGlass { Radius = BarPanel.Corner * size, Strength = BarPanel.Cover, Adapts = true };
        glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("Card"));
        glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        var (card, ago) = NoticeCard.Make(notice, screen.Scale * size, () => { open?.Invoke(); Leave(false); }, () => { Leave(true); if (notice.Id != Notice.Own) _ = Task.Run(() => NoticeBoard.Remove([notice])); });
        ago.Text = Format.Ago(notice.At, DateTime.Now);
        card.Margin = new(6);
        CrispText.SetScale(card, size * screen.Scale);
        _card = new Panel
        {
            Margin = new(Shadow, 6, Shadow, Shadow), Children =
            {
                new Border { CornerRadius = new(BarPanel.Corner * size), BoxShadow = BoxShadows.Parse("0 4 12 0 #40000000") }, glass,
                new LayoutTransformControl { LayoutTransform = new ScaleTransform(size, size), Child = card },
            },
        };
        Content = _card;
        var width = (int)Math.Round(Width * screen.Scale);
        var sideMargin = (int)Math.Round((Shadow - 10) * screen.Scale);
        const double tallest = 220;
        var tallestPixels = (int)(tallest * screen.Scale);
        var place = new PixelRect(screen.Area.Right - width + sideMargin, _isBelow ? edge - tallestPixels : edge, width, tallestPixels);
        Position = place.Position;
        glass.Behind = Backdrop.Capture(place);
        if (glass.Behind is { } behind) RequestedThemeVariant = behind.Light < 0.55 ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        _timer.Tick += (_, _) => { if (!IsPointerOver) Leave(true); };
        PointerExited += (_, _) => { _timer.Stop(); _timer.Interval = TimeSpan.FromSeconds(2); _timer.Start(); };
        SizeChanged += (_, _) => Stack();
    }

    private void Appear()
    {
        Open.Add(this);
        if (Motion.IsEnabled) _card.Opacity = 0;
        Show();
        OpenWindows.MakePanel(TryGetPlatformHandle()!.Handle);
        Stack();
        if (Motion.IsEnabled)
        {
            _card.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = Glide.TimeFor(false) }];
            Glide.Move(_card, _isBelow ? 16 : -16, true);
            Dispatcher.UIThread.Post(() => { _card.Opacity = 1; Glide.Move(_card, 0, false); }, DispatcherPriority.Background);
        }
        _timer.Start();
    }

    // La más nueva, junto a la barra; las anteriores se apartan.
    private static void Stack()
    {
        double used = 0;
        foreach (var toast in Enumerable.Reverse(Open))
        {
            var tall = (toast.Bounds.Height - Shadow) * toast._screen.Scale;
            var y = toast._isBelow ? toast._edge - used - toast.Bounds.Height * toast._screen.Scale : toast._edge + used;
            toast.Position = toast.Position.WithY((int)Math.Round(y));
            used += tall;
        }
    }

    private async void Leave(bool slowly)
    {
        if (_isLeaving) return;
        _isLeaving = true;
        _timer.Stop();
        Open.Remove(this);
        if (slowly && Motion.IsEnabled)
        {
            _card.Opacity = 0;
            await Task.Delay(Glide.TimeFor(false));
        }
        Close();
        Stack();
    }
}
