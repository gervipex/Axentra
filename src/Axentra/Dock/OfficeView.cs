using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Dibuja lo que se ha leído de un documento o de una hoja, para mirarlo sin abrirlo.</summary>
internal static class OfficeView
{
    public static Control Document(IReadOnlyList<DocBlock> blocks)
    {
        const double pageWidth = 660;
        var page = new StackPanel { Spacing = 7, MaxWidth = pageWidth, Margin = new(34, 26) };
        foreach (var block in blocks) page.Children.Add(block.Table is { } rows ? Table(rows) : Paragraph(block));
        return new ScrollViewer { Content = page };
    }

    private static TextBlock Paragraph(DocBlock block)
    {
        var text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = block.Level switch { 1 => 22, 2 => 18, 3 => 16, _ => 14 }, LineHeight = block.Level > 0 ? double.NaN : 21,
            TextAlignment = block.IsCentered ? TextAlignment.Center : TextAlignment.Left, Margin = new(block.IsListed ? 20 : 0, block.Level > 0 ? 8 : 0, 0, 0),
        };
        if (block.IsListed) text.Inlines!.Add(new Run("•  "));
        foreach (var part in block.Parts)
            text.Inlines!.Add(new Run(part.Text) { FontWeight = part.IsBold || block.Level > 0 ? FontWeight.SemiBold : FontWeight.Normal, FontStyle = part.IsItalic ? FontStyle.Italic : FontStyle.Normal });
        Avalonia.Automation.AutomationProperties.SetName(text, block.Text);
        return text;
    }

    private static Border Table(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var columns = Math.Max(1, rows.Count == 0 ? 1 : rows.Max(r => r.Count));
        var grid = new Grid();
        for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new(GridLength.Star));
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new(GridLength.Auto));
            for (var c = 0; c < rows[r].Count; c++) grid.Children.Add(At(Cell(new TextBlock { Text = rows[r][c], TextWrapping = TextWrapping.Wrap, FontSize = 13 }), r, c));
        }
        var frame = new Border { Child = grid, BorderThickness = new(1, 1, 0, 0), Margin = new(0, 6) };
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("Line"));
        return frame;
    }

    private const double Numbers = 44, RowHeight = 25, FootHeight = 32;
    private static double WideOf(double letters) => letters == 0 ? 0 : Math.Clamp(letters * 7.6, 34, 360);
    private static string NoteOf(SheetPage page) =>
        $"{(page.Sheets > 1 ? $"Hoja «{page.Name}», la primera de {page.Sheets}. " : "")}{(page.HasMore ? "Hay más datos: ábrelo para verlo entero." : "")}".TrimEnd();

    /// <summary>Lo que ocupa la hoja entera, con sitio para la barra de desplazamiento.</summary>
    public static Size SizeOf(SheetPage page) => new(Numbers + page.Widths.Sum(WideOf) + 14, (page.Rows + 1) * RowHeight + (NoteOf(page).Length > 0 ? FootHeight : 0) + 14);

    public static Control Sheet(SheetPage page)
    {
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        grid.ColumnDefinitions.Add(new(Numbers, GridUnitType.Pixel));
        foreach (var width in page.Widths) grid.ColumnDefinitions.Add(new(WideOf(width), GridUnitType.Pixel));
        for (var r = 0; r <= page.Rows; r++) grid.RowDefinitions.Add(new(RowHeight, GridUnitType.Pixel));
        for (var c = 0; c < page.Widths.Count; c++) grid.Children.Add(At(Head(((char)('A' + c)).ToString()), 0, c + 1));
        var rows = page.Cells.ToLookup(c => c.Row);
        for (var r = 0; r < page.Rows; r++)
        {
            grid.Children.Add(At(Head((r + 1).ToString()), r + 1, 0));
            var cells = rows[r].OrderBy(c => c.Column).ToList();
            var next = 0;
            for (var i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                Empty(r, next, cell.Column);
                // Como en Excel, un texto largo sigue por encima de las casillas vacías de al lado.
                var end = cell.IsNumber ? cell.Column + 1 : i + 1 < cells.Count ? cells[i + 1].Column : page.Widths.Count;
                var text = new TextBlock
                {
                    Text = cell.Text.ReplaceLineEndings(" "), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = cell.IsBold ? FontWeight.SemiBold : FontWeight.Normal,
                    TextAlignment = cell.IsNumber ? TextAlignment.Right : TextAlignment.Left,
                };
                var box = At(Cell(text), r + 1, cell.Column + 1);
                Grid.SetColumnSpan(box, Math.Max(1, end - cell.Column));
                grid.Children.Add(box);
                next = Math.Max(end, cell.Column + 1);
            }
            Empty(r, next, page.Widths.Count);
        }
        var note = NoteOf(page);
        var body = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid };
        if (note.Length == 0) return body;
        var foot = new TextBlock { Text = note, FontSize = 12.5, Opacity = 0.8, Height = FootHeight, Padding = new(12, 7) };
        DockPanel.SetDock(foot, Avalonia.Controls.Dock.Bottom);
        return new DockPanel { Children = { foot, body } };

        void Empty(int row, int from, int to)
        {
            for (var c = from; c < to; c++) grid.Children.Add(At(Cell(null), row + 1, c + 1));
        }
    }

    private static Border Head(string text)
    {
        var head = Cell(new TextBlock { Text = text, FontSize = 12, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        head.Background = new SolidColorBrush(Colors.Gray, 0.12);
        return head;
    }

    private static Border Cell(Control? inside)
    {
        var cell = new Border { Child = inside, Padding = new(7, 3), BorderThickness = new(0, 0, 1, 1) };
        cell.Bind(Border.BorderBrushProperty, cell.GetResourceObservable("Line"));
        return cell;
    }

    private static Border At(Border cell, int row, int column)
    {
        Grid.SetRow(cell, row);
        Grid.SetColumn(cell, column);
        return cell;
    }
}
