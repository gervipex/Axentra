using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Los recordatorios, los mismos para todos los paneles. No mira el reloj cada poco: espera justo hasta el siguiente.</summary>
public static class ReminderBook
{
    private static readonly DispatcherTimer Timer = new();
    private static Reminders _now = new();

    public static IReadOnlyList<Reminder> Items => _now.Ordered();
    public static event Action? Changed;
    /// <summary>Ha llegado la hora de estos.</summary>
    public static event Action<IReadOnlyList<Reminder>>? Due;

    static ReminderBook() => Timer.Tick += (_, _) => Look();

    public static async Task OpenAsync()
    {
        _now = await Task.Run(() => SharedFile.Load<Reminders>(Services.RemindersFile));
        Look();
    }

    public static void Change(Action<Reminders> change)
    {
        try { _now = SharedFile.Change(Services.RemindersFile, change); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Services.Log.Write($"No se han podido guardar los recordatorios: {e.Message}"); return; }
        Changed?.Invoke();
        Wait();
    }

    private static void Look()
    {
        Timer.Stop();
        if (_now.Next <= DateTime.Now)
        {
            IReadOnlyList<Reminder> due = [];
            Change(r => due = r.TakeDue(DateTime.Now));
            if (due.Count > 0) Due?.Invoke(due);
        }
        else Wait();
    }

    private static void Wait()
    {
        Timer.Stop();
        if (_now.Next is not { } next) return;
        // Como mucho una hora: si se suspende el PC o se cambia la hora, no se queda esperando de más.
        var left = next - DateTime.Now;
        Timer.Interval = left <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(50) : left < TimeSpan.FromHours(1) ? left + TimeSpan.FromMilliseconds(200) : TimeSpan.FromHours(1);
        Timer.Start();
    }
}

/// <summary>La lista de recordatorios y dónde apuntar otro.</summary>
public sealed class ReminderList : StackPanel
{
    private readonly StackPanel _items = new() { Spacing = 2 }, _more = new() { Spacing = 2, IsVisible = false };
    private readonly FineText _none = new() { Text = "Nada apuntado." };
    private readonly TextBox _text = new() { PlaceholderText = "Recordarme…", MaxLength = Reminders.Longest, Classes = { "onglass" } };
    private readonly UnfoldRow _day = new("Día"), _hour = new("Hora");
    private readonly bool _hours24;
    private int _dayAt, _hourAt;
    private DateTime _today = DateTime.Today;

    public ReminderList(bool hours24)
    {
        (_hours24, Spacing) = (hours24, 6);
        _none.Classes.Add("muted");
        AutomationProperties.SetName(_text, "Recordatorio nuevo");
        var add = new Button { Content = "Apuntar", HorizontalAlignment = HorizontalAlignment.Stretch };
        add.Click += (_, _) => Add();
        _text.TextChanged += (_, _) => _more.IsVisible = _text.Text?.Trim().Length > 0;
        _text.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; Add(); } };
        _day.Chosen += i => { _dayAt = i; ShowWhen(); };
        _hour.Chosen += i => { _hourAt = i; ShowWhen(); };
        _more.Children.AddRange([_day, _hour, add]);
        Children.AddRange([_items, _none, _text, _more]);
        AttachedToVisualTree += (_, _) => { ReminderBook.Changed += Fill; Fill(); };
        DetachedFromVisualTree += (_, _) => ReminderBook.Changed -= Fill;
        ShowWhen();
    }

    private void ShowWhen()
    {
        _today = DateTime.Today;
        _day.Show([.. Enumerable.Range(0, 14).Select(i => i switch { 0 => "Hoy", 1 => "Mañana", _ => char.ToUpper(_today.AddDays(i).ToString("dddd d 'de' MMMM")[0]) + _today.AddDays(i).ToString("dddd d 'de' MMMM")[1..] })], _dayAt);
        _hour.Show(["Sin aviso", .. Enumerable.Range(0, 48).Select(i => Format.Time(_today.AddMinutes(i * 30), _hours24))], _hourAt);
    }

    private void Add()
    {
        DateTime? at = _hourAt == 0 ? null : _today.AddDays(_dayAt).AddMinutes((_hourAt - 1) * 30);
        if (at <= DateTime.Now) at = at.Value.AddDays(1); // esa hora de hoy ya ha pasado
        var text = _text.Text;
        var done = false;
        ReminderBook.Change(r => done = r.Add(text, at));
        if (!done) return;
        (_dayAt, _hourAt, _text.Text) = (0, 0, "");
        ShowWhen();
    }

    private void Fill()
    {
        _items.Children.Clear();
        var now = DateTime.Now;
        foreach (var reminder in ReminderBook.Items)
        {
            var text = BarPanel.Text(reminder.Text);
            (text.MaxLines, text.TextTrimming) = (2, TextTrimming.CharacterEllipsis);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { text } };
            if (reminder.At is { } at)
            {
                var when = BarPanel.Text(Reminders.When(at, now, _hours24), "muted");
                when.FontSize = 12;
                words.Children.Add(when);
            }
            // El círculo se marca al terminarlo, y desaparece.
            var ring = new Border { Width = 16, Height = 16, CornerRadius = new(8), BorderThickness = new(1.5) };
            ring.Bind(Border.BorderBrushProperty, ring.GetResourceObservable("Accent"));
            var done = new Button { Classes = { "flat" }, Content = ring, Width = 28, Height = 28, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(14), HorizontalContentAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(done, $"Hecho: {reminder.Text}");
            ToolTip.SetTip(done, "Hecho");
            done.Click += (_, _) => ReminderBook.Change(r => r.Remove(reminder.Id));
            Grid.SetColumn(words, 1);
            _items.Children.Add(new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 6, MinHeight = 32, Margin = new(-6, 0, 0, 0), Children = { done, words } });
        }
        _none.IsVisible = _items.Children.Count == 0;
    }
}
