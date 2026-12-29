using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Lo último que se ha copiado. Al pulsar algo queda listo para pegar.</summary>
public sealed class CopiedPanel : BarPanel
{
    public const string PanelName = "Copiado";
    /// <summary>Lo que escucha mientras hay barra; null si se ha quitado.</summary>
    public static CopiedWatch? Watch { get; set; }
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly TextBlock _hint = Text("Pulsa uno y pégalo con Ctrl + V. Al apagar el PC se borra todo.", "muted"), _none = Text("Aquí sale lo que vayas copiando.", "muted");
    private readonly Button _clear = new() { Content = "Borrar todo", MinWidth = 0, MinHeight = 0, Height = 28, Padding = new(12, 0) };
    private readonly List<(CopiedItem Item, Control Row, TextBlock Ago)> _rows = [];

    public CopiedPanel() : base(PanelName, 320, TimeSpan.FromSeconds(1))
    {
        AutomationProperties.SetName(_clear, "Borrar todo lo copiado");
        _clear.Click += (_, _) => { Watch?.Clear(); Close(); };
        _hint.FontSize = 12;
        Body.Margin = new(Around);
        _hint.Margin = _none.Margin = new(8, 0, 8, 2);
        Body.Children.AddRange([Head(PanelName, _clear), _none, new ScrollViewer { MaxHeight = 380, Content = _list }, _hint]);
    }

    protected override void Refresh()
    {
        var items = Watch?.List.Items ?? [];
        (_none.IsVisible, _clear.IsVisible, _hint.IsVisible) = (items.Count == 0, items.Count > 0, items.Count > 0);
        if (!items.SequenceEqual(_rows.Select(r => r.Item)))
        {
            var known = _rows.ToDictionary(r => r.Item);
            _rows.Clear();
            _rows.AddRange(items.Select(i => known.TryGetValue(i, out var row) ? row : Make(i)));
            _list.Children.Clear();
            _list.Children.AddRange(_rows.Select(r => r.Row));
        }
        foreach (var (item, _, ago) in _rows) ago.Text = Format.Ago(item.At, DateTime.Now);
    }

    private (CopiedItem, Control, TextBlock) Make(CopiedItem item)
    {
        const double cross = 24;
        var (title, ago) = (Text(item.Title), Text("", "muted"));
        (title.TextWrapping, title.TextTrimming, title.MaxLines) = (TextWrapping.Wrap, TextTrimming.CharacterEllipsis, 2);
        (ago.FontSize, ago.TextWrapping, ago.Margin) = (12, TextWrapping.NoWrap, new(0, 0, cross, 0));
        var line = Row(title, ago);
        if (Picture(item) is { } picture)
        {
            line.ColumnDefinitions = new("Auto,*,Auto");
            Grid.SetColumn(title, 1);
            Grid.SetColumn(ago, 2);
            line.Children.Add(picture);
        }
        var use = new Button
        {
            Content = line, Padding = new(12, 8, 8, 8), MinHeight = 40, Height = double.NaN, CornerRadius = new(CardCorner),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(use, $"Pegar {item.Title}");
        if (Detail(item) is { } detail) ToolTip.SetTip(use, detail);
        use.Click += (_, _) => { Watch?.Use(item); Close(); };
        var drop = new Button { Margin = new(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        MakeCross(drop, $"Quitar {item.Title}", "Quitar");
        drop.Click += (_, _) => { Watch?.Remove(item); Refresh(); };
        return (item, new Panel { Children = { use, drop } }, ago);
    }

    private static string? Detail(CopiedItem item)
    {
        const int most = 600;
        if (item.Files.Count > 0) return string.Join('\n', item.Files.Take(12));
        return item.Text is { } text && text.Length > 40 ? text.Length > most ? text[..most] + "…" : text : null;
    }

    private static Control? Picture(CopiedItem item)
    {
        if (item.Files.Count > 0) return new BarGlyph(BarDrawing.Copied);
        if (item.Thumbnail is not { } small) return null;
        return new Border { Width = 44, Height = 30, CornerRadius = new(6), ClipToBounds = true, Child = new Image { Source = WindowsPanel.Draw(small), Stretch = Stretch.UniformToFill } };
    }
}
