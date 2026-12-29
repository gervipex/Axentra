using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Unas pocas opciones en fila, de las que hay una puesta.</summary>
public sealed class ChoiceRow : Border
{
    private readonly UniformGrid _row = new() { Rows = 1 };
    private IReadOnlyList<string> _names = [];

    public event Action<int>? Chosen;
    protected override Type StyleKeyOverride => typeof(Border);

    public ChoiceRow()
    {
        Classes.AddRange(["choices", "strong"]);
        Child = _row;
        IsVisible = false;
    }

    /// <param name="tips">Los nombres enteros, si no caben.</param>
    public void Show(IReadOnlyList<string> names, int current, IReadOnlyList<string>? tips = null)
    {
        IsVisible = names.Count > 1;
        if (!names.SequenceEqual(_names))
        {
            _names = names;
            _row.Children.Clear();
            for (var i = 0; i < names.Count; i++)
            {
                var at = i;
                var name = new FineText { Text = names[i], FontSize = 12, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
                var button = new Button { Classes = { "choice" }, Content = name, MinWidth = 0, MinHeight = 0, Height = 28, Padding = new(4, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
                AutomationProperties.SetName(button, tips?[i] ?? names[i]);
                ToolTip.SetTip(button, tips?[i]);
                button.Click += (_, _) => { if (!button.Classes.Contains("active")) Chosen?.Invoke(at); };
                _row.Children.Add(button);
            }
        }
        for (var i = 0; i < names.Count; i++)
        {
            _row.Children[i].Classes.Set("active", i == current);
            AutomationProperties.SetItemStatus(_row.Children[i], i == current ? "Puesto" : "");
        }
    }
}

/// <summary>Una línea con lo que hay puesto. Al pulsarla se despliega debajo lo que se puede elegir.</summary>
public sealed class UnfoldRow : StackPanel
{
    private readonly FineText _value = new() { TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Right };
    private readonly StackPanel _list = new() { Spacing = 1, Margin = new(0, 2, 0, 4) };
    private readonly ScrollViewer _frame;
    private readonly Avalonia.Controls.Shapes.Path _arrow = new() { Data = Geometry.Parse("M0,0 L4,4 L0,8"), Width = 8, Height = 8, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _head;
    private readonly string _title;
    private IReadOnlyList<string> _names = [];
    private int _current = -1;

    public event Action<int>? Chosen;

    public UnfoldRow(string title)
    {
        _title = title;
        IsVisible = false;
        _value.Classes.Add("muted");
        _arrow.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, _arrow.GetResourceObservable("Muted"));
        var name = new FineText { Text = title };
        Grid.SetColumn(_value, 1);
        Grid.SetColumn(_arrow, 2);
        _head = new Button { Classes = { "flat" }, Height = 32, MinHeight = 0, Padding = new(6, 0), CornerRadius = new(BarPanel.ItemCorner), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10, Children = { name, _value, _arrow } } };
        _frame = new ScrollViewer { MaxHeight = 200, Content = _list, IsVisible = false };
        _head.Click += (_, _) => Open(!_frame.IsVisible);
        Children.AddRange([_head, _frame]);
    }

    private void Open(bool open)
    {
        _frame.IsVisible = open;
        _arrow.RenderTransform = open ? new RotateTransform(90) : null;
        if (open && _current >= 0) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_current < _list.Children.Count) _frame.Offset = new(0, Math.Max(0, _list.Children[_current].Bounds.Y - 60)); }, Avalonia.Threading.DispatcherPriority.Background);
    }

    public void Show(IReadOnlyList<string> names, int current)
    {
        IsVisible = names.Count > 0;
        if (names.SequenceEqual(_names) && current == _current) return;
        (_names, _current) = (names, current);
        _value.Text = current >= 0 && current < names.Count ? names[current] : "";
        ToolTip.SetTip(_head, _value.Text);
        AutomationProperties.SetName(_head, $"{_title}: {_value.Text}");
        _arrow.IsVisible = _head.IsHitTestVisible = names.Count > 1;
        _list.Children.Clear();
        for (var i = 0; i < names.Count; i++)
        {
            var at = i;
            var text = new FineText { Text = names[i], FontWeight = i == current ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
            var mark = new FineText { Text = i == current ? "✓" : "", Width = 16 };
            Grid.SetColumn(text, 1);
            var row = new Button { Classes = { "flat" }, Height = 28, MinHeight = 0, Padding = new(6, 0), CornerRadius = new(BarPanel.ItemCorner), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 4, Children = { mark, text } } };
            AutomationProperties.SetName(row, names[i]);
            row.Click += (_, _) => { Open(false); if (at != _current) Chosen?.Invoke(at); };
            _list.Children.Add(row);
        }
    }
}

/// <summary>Después de cambiar la pantalla pregunta si se ve bien. Si no se contesta, porque no se ve nada, vuelve a como estaba.</summary>
public sealed class ScreenTrial : BarPanel
{
    private const int Patience = 15;
    private readonly TextBlock _left = Text("", "muted");
    private readonly DateTime _until = DateTime.UtcNow.AddSeconds(Patience);
    private readonly Action _undo;
    private bool _isAnswered;

    private ScreenTrial(Action undo) : base("¿Se ve bien la pantalla?", 300, TimeSpan.FromSeconds(0.5))
    {
        (_undo, Stays) = (undo, true);
        var (keep, back) = (new Button { Content = "Dejarlo así", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch }, new Button { Content = "Volver", HorizontalAlignment = HorizontalAlignment.Stretch });
        keep.Click += (_, _) => { _isAnswered = true; Close(); };
        back.Click += (_, _) => Close();
        Grid.SetColumn(keep, 1);
        Body.Children.AddRange([Text("¿Se ve bien la pantalla?", "h2"), _left, new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, Children = { back, keep } }]);
        // Con Esc, con «Volver» o al acabarse el tiempo.
        Closed += (_, _) =>
        {
            if (_isAnswered) return;
            _isAnswered = true;
            _ = Task.Run(_undo);
        };
    }

    /// <summary>Lo cambia y pregunta, en medio de la pantalla principal.</summary>
    public static async Task TryAsync(Func<bool> change, Action undo)
    {
        if (!await Task.Run(change)) { Desktop.OpenSettings("ms-settings:display"); return; }
        await Task.Delay(1200); // Windows tarda en recolocarlo todo
        if (Core.Monitor.All().FirstOrDefault() is not { } screen) return;
        var trial = new ScreenTrial(undo);
        trial.ShowUnder((screen.Area.Left + screen.Area.Right) / 2, screen.Area.Top + screen.Area.Height / 3, new(screen.Area.Left, screen.Area.Top, screen.Area.Width, screen.Area.Height), screen.Scale, DockSettings.NormalBar, above: false, isCentered: true);
    }

    protected override void Refresh()
    {
        var left = (int)Math.Ceiling((_until - DateTime.UtcNow).TotalSeconds);
        _left.Text = $"Si no contestas, vuelve a como estaba en {Math.Max(0, left)} s.";
        if (left <= 0) Close();
    }
}
