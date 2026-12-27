using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>
/// Menú que cuelga de un título de la barra de arriba. No coge el foco: el programa sigue activo, con su texto elegido, y la orden le llega a él.
/// </summary>
public sealed class TitleMenu : BarPanel
{
    private const double RowHeight = 28;
    private readonly StackPanel _rows = new() { Spacing = 0 };
    private readonly ScrollViewer _scroll;

    public static string TitleFor(string name) => $"Menú {name}";

    /// <param name="tallest">Lo que cabe en la pantalla; si hay más, se desplaza.</param>
    public TitleMenu(string name, IReadOnlyList<MenuEntry> entries, double tallest) : base(TitleFor(name), WidthFor(entries), TimeSpan.FromMinutes(1))
    {
        Body.Margin = new(6);
        Body.Children.Add(_scroll = new ScrollViewer { MaxHeight = tallest, Content = _rows });
        Fill(entries, null, null);
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle() is { } handle) OpenWindows.MakePanel(handle.Handle);
            MenuGuard.Watch(Close, withEscape: true);
        };
    }

    public double CardWidth => Width - 2 * 14;

    private static double WidthFor(IReadOnlyList<MenuEntry> entries)
    {
        const double letter = 7.1, sides = 64;
        return Math.Clamp(entries.Select(e => e.Text.Length * letter + (e.Keys.Length > 0 ? 24 + e.Keys.Length * letter : 0)).DefaultIfEmpty().Max() + sides, 200, 380);
    }

    /// <param name="back">Vuelve al menú de antes; null en el primero.</param>
    private void Fill(IReadOnlyList<MenuEntry> entries, string? title, Action? back)
    {
        _rows.Children.Clear();
        if (back is not null)
        {
            _rows.Children.Add(Row(new(title!), "‹", isStrong: true, back));
            _rows.Children.Add(Line());
        }
        foreach (var entry in entries)
        {
            if (entry.IsLine) { _rows.Children.Add(Line()); continue; }
            Action? action = entry.More is { } more ? () => _ = OpenAsync(entry.Text, more, () => Fill(entries, title, back)) : entry.Do is { } work ? () => { Close(); Run(work); } : null;
            _rows.Children.Add(Row(entry, entry.IsChecked ? "✓" : "", isStrong: false, action));
        }
        if (entries.Count == 0) _rows.Children.Add(Row(new("Vacío"), "", isStrong: false, null));
        _scroll.Offset = default;
    }

    private async Task OpenAsync(string title, Func<IReadOnlyList<MenuEntry>> more, Action back)
    {
        try { Fill(await Task.Run(more), title, back); }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error al leer el menú {title}: {e.Message}"); }
    }

    private static void Run(Action action) => Task.Run(() =>
    {
        try { action(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error en un menú de la barra: {e.Message}"); }
    });

    private static Border Line()
    {
        var line = new Border { Height = 1, Margin = new(10, 4) };
        line.Bind(Border.BackgroundProperty, line.GetResourceObservable("Line"));
        return line;
    }

    private static Button Row(MenuEntry entry, string mark, bool isStrong, Action? action)
    {
        var (text, keys, sign) = (Text(entry.Text), Text(entry.More is null ? entry.Keys : "›", "muted"), Text(mark));
        foreach (var part in new[] { text, keys, sign }) (part.FontSize, part.TextWrapping) = (13, TextWrapping.NoWrap);
        (text.TextTrimming, text.FontWeight) = (TextTrimming.CharacterEllipsis, isStrong ? FontWeight.SemiBold : FontWeight.Normal);
        Grid.SetColumn(text, 1);
        Grid.SetColumn(keys, 2);
        var row = new Button
        {
            Classes = { "flat" }, Height = RowHeight, MinHeight = 0, Padding = new(6, 0, 10, 0), CornerRadius = new(8), IsEnabled = action is not null,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new Grid { ColumnDefinitions = new("18,*,Auto"), ColumnSpacing = 4, Children = { sign, text, keys } },
        };
        Avalonia.Automation.AutomationProperties.SetName(row, entry.Text);
        if (action is not null) row.Click += (_, _) => action();
        return row;
    }

    protected override void Refresh() { }
}
