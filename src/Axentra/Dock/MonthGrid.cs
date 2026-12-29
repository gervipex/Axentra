using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Un mes, con hoy señalado. Con botones se pasa de un mes a otro.</summary>
public sealed class MonthGrid : StackPanel
{
    private const double Tall = 29;
    private readonly FineText _title = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly UniformGrid _days = new() { Columns = 7 };
    private DateTime _month = DateTime.Today, _today;

    public MonthGrid(bool canMove)
    {
        Spacing = 6;
        var head = new Grid { ColumnDefinitions = new("*,Auto"), MinHeight = 24, Margin = new(8, 0, 4, 0), Children = { _title } };
        if (canMove)
        {
            Button Sign(string drawing, string name, Action act)
            {
                var button = new Button();
                BarPanel.MakeSign(button, drawing, name);
                button.CornerRadius = new(12);
                button.Click += (_, _) => { act(); Fill(); };
                return button;
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = {
                Sign("M6,0 L2,4 L6,8", "Mes anterior", () => _month = _month.AddMonths(-1)), Sign("M4,2.2 A1.8,1.8 0 1 1 3.99,2.2", "Este mes", () => _month = DateTime.Today), Sign("M2,0 L6,4 L2,8", "Mes siguiente", () => _month = _month.AddMonths(1)) } };
            Grid.SetColumn(buttons, 1);
            head.Children.Add(buttons);
        }
        Children.AddRange([head, _days]);
        Update();
    }

    /// <summary>Al cambiar de día se vuelve al mes de hoy.</summary>
    public void Update()
    {
        if (_today == DateTime.Today) return;
        _month = _today = DateTime.Today;
        Fill();
    }

    private void Fill()
    {
        var title = _month.ToString("MMMM yyyy");
        _title.Text = char.ToUpper(title[0]) + title[1..];
        _days.Children.Clear();
        var culture = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat;
        var first = culture.FirstDayOfWeek;
        for (var i = 0; i < 7; i++)
        {
            var letter = Number(culture.DayNames[((int)first + i) % 7][..1].ToUpper(), 11);
            letter.Classes.Add("muted");
            _days.Children.Add(letter);
        }
        foreach (var day in Months.Days(_month, first))
        {
            var number = Number(day.Day.ToString(), 12.5);
            if (day.Month != _month.Month) number.Opacity = 0.4;
            if (day != _today) { _days.Children.Add(number); continue; }
            number.FontWeight = FontWeight.Bold;
            var mark = new Border { Width = Tall - 1, Height = Tall - 1, CornerRadius = new(Tall / 2), HorizontalAlignment = HorizontalAlignment.Center, Child = number };
            mark.Bind(Border.BackgroundProperty, mark.GetResourceObservable("Accent"));
            number.Bind(TextBlock.ForegroundProperty, number.GetResourceObservable("PrimaryInk"));
            AutomationProperties.SetName(number, $"Hoy, {day.Day}");
            _days.Children.Add(mark);
        }
    }

    private static FineText Number(string text, double size) => new() { Text = text, FontSize = size, Height = Tall, LineHeight = Tall, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
}
