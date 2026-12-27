using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Axentra.Dock;

/// <summary>Menú del botón derecho, con el mismo cristal que los paneles de la barra.</summary>
public sealed class GlassMenu : BarPanel
{
    private const double RowHeight = 34;

    public GlassMenu(string title) : base(title, 236, TimeSpan.FromMinutes(1))
    {
        Body.Margin = new(8);
        Body.Spacing = 1;
    }

    /// <param name="isLast">Va aparte y en rojo: cierra o quita algo.</param>
    public void Add(string icon, string text, Action action, bool isLast = false)
    {
        var color = isLast ? "Danger" : "Ink";
        if (isLast && Body.Children.Count > 0)
        {
            var line = new Border { Height = 1, Margin = new(10, 5) };
            line.Bind(Border.BackgroundProperty, line.GetResourceObservable("Line"));
            Body.Children.Add(line);
        }
        var name = Text(text);
        (name.FontSize, name.TextWrapping) = (13, TextWrapping.NoWrap);
        name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable(color));
        var drawing = Line(icon);
        (drawing.Width, drawing.Height, drawing.VerticalAlignment) = (20, 20, VerticalAlignment.Center);
        if (isLast) drawing.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, drawing.GetResourceObservable(color));
        var row = new Button
        {
            Classes = { "flat" }, Height = RowHeight, MinHeight = 0, Padding = new(10, 0), CornerRadius = new(BarPanel.ItemCorner), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { drawing, name } },
        };
        Avalonia.Automation.AutomationProperties.SetName(row, text);
        row.Click += (_, _) => { Close(); action(); };
        Body.Children.Add(row);
    }

    protected override void Refresh() { }
}
