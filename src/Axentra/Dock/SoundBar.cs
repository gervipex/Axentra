using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Controls;

namespace Axentra.Dock;

/// <summary>Barra ancha del volumen: se arrastra desde cualquier sitio, y al pulsar el altavoz se silencia.</summary>
public sealed class SoundBar : RangeBase
{
    private const double Tall = 38, SignWidth = 42;
    private static readonly IBrush White = new SolidColorBrush(Color.Parse("#F2FFFFFF")).ToImmutable(), Dark = new SolidColorBrush(Color.Parse("#1B2233")).ToImmutable();
    private readonly Border _fill = new() { Background = White, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly RectangleGeometry _covered = new();
    private readonly (BarGlyph Sign, FineText Text) _over, _under;
    private readonly Button _mute = new() { Classes = { "flat" }, Width = SignWidth, MinWidth = 0, MinHeight = 0, Height = double.NaN, CornerRadius = new(BarPanel.CardCorner), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch };
    private bool _isMuted, _isDragging, _isShowing;

    /// <summary>Lo ha movido la persona.</summary>
    public event Action<int>? Moved;
    public event Action? MutePressed;
    public bool IsDragging => _isDragging;

    public SoundBar()
    {
        (Minimum, Maximum, SmallChange, LargeChange, Height, Focusable) = (0, 100, 2, 10, Tall, true);
        AutomationProperties.SetName(this, "Volumen");
        _over = Make();
        _under = Make(Dark);
        _under.Text.Foreground = Dark;
        // Lo mismo dos veces: en oscuro donde llega la parte llena, y con el color del tema en lo demás.
        var covered = Row(_under);
        covered.Clip = _covered;
        var body = new Border { CornerRadius = new(BarPanel.CardCorner), ClipToBounds = true, Child = new Panel { Children = { _fill, Row(_over), covered, _mute } } };
        body.Bind(BackgroundProperty, body.GetResourceObservable("Groove"));
        Template = new FuncControlTemplate<SoundBar>((_, _) => body);
        _mute.Click += (_, _) => MutePressed?.Invoke();
        Paint();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(SoundBar owner) : RangeBaseAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
    }

    private static (BarGlyph, FineText) Make(IBrush? ink = null) => (new(BarDrawing.Loud, ink) { Width = 18, Height = 18 },
        new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right });

    private static Panel Row((BarGlyph Sign, FineText Text) parts)
    {
        parts.Sign.HorizontalAlignment = HorizontalAlignment.Left;
        return new() { IsHitTestVisible = false, Children = { new Border { Padding = new(12, 0), Child = new Panel { Children = { parts.Sign, parts.Text } } } } };
    }

    public void Show(int percent, bool isMuted)
    {
        if (_isDragging) return;
        _isShowing = true;
        Value = percent;
        _isShowing = false;
        _isMuted = isMuted;
        Paint();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty) Paint();
        if (change.Property != ValueProperty || _isShowing || _mute is null) return;
        _isMuted = false;
        Paint();
        Moved?.Invoke((int)Math.Round(Value));
    }

    private void Paint()
    {
        var percent = (int)Math.Round(Value);
        var wide = Bounds.Width * Value / Maximum;
        _fill.Width = wide;
        _fill.Opacity = _isMuted ? 0.45 : 1;
        _covered.Rect = new(0, 0, wide, Tall);
        foreach (var (sign, text) in new[] { _over, _under })
        {
            sign.Drawing = _isMuted || percent == 0 ? BarDrawing.Silent : percent < 50 ? BarDrawing.Low : BarDrawing.Loud;
            text.Text = _isMuted ? "Silenciado" : $"{percent} %";
        }
        var action = _isMuted ? "Volver a oír" : "Silenciar";
        AutomationProperties.SetName(_mute, action);
        ToolTip.SetTip(_mute, action);
    }

    private void MoveTo(PointerEventArgs e) => Value = Math.Round(Math.Clamp(e.GetPosition(this).X / Math.Max(1, Bounds.Width), 0, 1) * Maximum);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        (_isDragging, e.Handled) = (true, true);
        e.Pointer.Capture(this);
        MoveTo(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_isDragging) MoveTo(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _isDragging = false;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _isDragging = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        (Value, e.Handled) = (Value + e.Delta.Y * 4, true);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var by = e.Key switch { Key.Right or Key.Up => SmallChange, Key.Left or Key.Down => -SmallChange, Key.PageUp => LargeChange, Key.PageDown => -LargeChange, Key.Home => -Maximum, Key.End => Maximum, _ => 0 };
        if (by != 0) (Value, e.Handled) = (Value + by, true);
    }
}
