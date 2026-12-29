using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>El buscador flotante: apps, ventanas, archivos, ajustes, cuentas y fechas.</summary>
public sealed class SpotlightWindow : Window
{
    private const double Wide = 660, Shadow = 26, TallestList = 430, Corner = 20;
    private readonly SpotlightModel _model = new();
    private readonly LiquidGlass _glass = new() { Radius = Corner, Strength = 0.34, Adapts = true };
    private readonly TextBox _box = new() { FontSize = 21, Padding = new(0), PlaceholderText = "Buscar en este PC" };
    private readonly StackPanel _list = new() { Margin = new(10, 0, 10, 10) };
    private readonly ScrollViewer _scroll;
    private readonly Border _line = new() { Height = 1, Opacity = 0.16 };
    private readonly Panel _card;
    private readonly List<(SpotlightHit Hit, Border Row)> _rows = [];
    private readonly TextBlock _hint;
    private SpotlightHit? _chosen;
    private bool _hasMoved, _isLeaving;

    public SpotlightWindow(Core.Monitor? screen)
    {
        Title = "Spotlight";
        WindowDecorations = WindowDecorations.None;
        (CanResize, ShowInTaskbar, Topmost) = (false, false, true);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.Height;
        Width = Wide + 2 * Shadow;
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));
        _glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("Card"));
        _glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        _line.Bind(Border.BackgroundProperty, this.GetResourceObservable("Ink"));
        _box.Classes.Add("glass");
        _box.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));
        _box.Bind(TextBox.PlaceholderForegroundProperty, this.GetResourceObservable("Muted"));
        AutomationProperties.SetName(_box, "Buscar en Spotlight");

        var glass = BarPanel.Line(Icons.Search);
        (glass.VerticalAlignment, glass.RenderTransform) = (VerticalAlignment.Center, new ScaleTransform(1.15, 1.15));
        var gear = new Button();
        BarPanel.MakeSign(gear, Icons.Gear, "Ajustes de Spotlight");
        gear.Click += (_, _) => { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--page lanzador") { UseShellExecute = false })?.Dispose(); Leave(); };
        var top = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 14, Margin = new(20, 0, 16, 0), Height = 60 };
        Grid.SetColumn(_box, 1);
        Grid.SetColumn(gear, 2);
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        top.Children.AddRange([glass, _box, gear]);
        _hint = BarPanel.Text("", "muted");
        (_hint.FontSize, _hint.Margin, _hint.HorizontalAlignment) = (11.5, new(20, 8, 20, 10), HorizontalAlignment.Left);
        _scroll = new ScrollViewer { Content = _list, MaxHeight = TallestList, Margin = new(0, 4, 0, 0) };
        var foot = new Border { Child = _hint, BorderThickness = new(0) };
        _card = new Panel
        {
            Margin = new(Shadow),
            Children = { new Border { CornerRadius = new(Corner), BoxShadow = BoxShadows.Parse("0 10 26 0 #66000000") }, _glass, new StackPanel { Children = { top, _line, _scroll, foot } } },
        };
        Content = _card;
        _box.TextChanged += (_, _) => { _hasMoved = false; _model.Search(_box.Text ?? ""); };
        _model.Changed += Draw;
        _model.Copies += Copy;
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => { if (IsVisible) Leave(); };

        if (Motion.IsEnabled)
        {
            (_card.Opacity, _card.RenderTransform, _card.RenderTransformOrigin) = (0, TransformOperations.Parse("scale(0.96)"), new(0.5, 0, RelativeUnit.Relative));
            _card.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(110) }, new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new CubicEaseOut() }];
        }
        if (screen is not { Area: var area }) return;
        var scale = screen.Scale;
        var (width, height) = ((int)Math.Round(Width * scale), (int)Math.Round((60 + TallestList + 90 + 2 * Shadow) * scale));
        Position = new(area.Left + (area.Width - width) / 2, area.Top + (int)Math.Round(area.Height * 0.17));
        // Se mira lo que hay debajo justo antes de taparlo.
        _glass.Behind = Backdrop.Capture(new PixelRect(Position.X, Position.Y, width, Math.Min(height, area.Bottom - Position.Y)));
        if (_glass.Behind is { } behind) RequestedThemeVariant = behind.Light < 0.55 ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        (_card.Opacity, _card.RenderTransform) = (1, TransformOperations.Parse("scale(1)"));
        _box.Focus();
        TakeFront();
        await _model.LoadAsync();
    }

    // Windows no siempre deja ponerse delante a un programa que está en segundo plano.
    private async void TakeFront()
    {
        const int tries = 5, pause = 60;
        for (var i = 0; i < tries && !_isLeaving; i++)
        {
            await Task.Delay(pause);
            if (KeyHook.OwnWindowIsActive) return;
            KeySender.MuteWindowsKey(); // quien manda una tecla puede pasar delante
            if (TryGetPlatformHandle()?.Handle is { } own) OpenWindows.Activate(own);
            Activate();
        }
    }

    public async void Leave()
    {
        if (_isLeaving) return;
        _isLeaving = true;
        _model.Stop();
        (_card.Opacity, _card.RenderTransform) = (0, TransformOperations.Parse("scale(0.97)"));
        if (Motion.IsEnabled) await Task.Delay(110);
        Close();
    }

    private async void Copy(string text)
    {
        if (Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
        Leave();
    }

    private void Use(SpotlightHit hit)
    {
        hit.Run();
        Leave();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Key == Key.Escape) Leave();
        else if (e.Key is Key.Down or Key.Up && _rows.Count > 0)
        {
            var next = _rows.FindIndex(r => r.Hit == _chosen) + (e.Key == Key.Down ? 1 : -1);
            _hasMoved = true;
            Choose(_rows[(next + _rows.Count) % _rows.Count].Hit, scrolls: true);
        }
        else if (e.Key == Key.Enter && control && _chosen?.Path is { } place) ShowPlace(place);
        else if (e.Key == Key.Enter && _chosen is { } chosen) Use(chosen);
        else if (e.Key == Key.C && control && e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _chosen?.Path is { } path) Copy(path);
        else return;
        e.Handled = true;
    }

    private void ShowPlace(string path)
    {
        Task.Run(() => Shell.ShowInExplorer(path));
        Leave();
    }

    private void Draw()
    {
        _rows.Clear();
        _list.Children.Clear();
        string? section = null;
        foreach (var hit in _model.Hits)
        {
            if (hit.Section != section)
            {
                section = hit.Section;
                var title = BarPanel.Text(section, "muted");
                (title.FontSize, title.FontWeight, title.Margin) = (11.5, FontWeight.SemiBold, new(10, _rows.Count == 0 ? 8 : 12, 10, 4));
                _list.Children.Add(title);
            }
            var row = RowFor(hit);
            _rows.Add((hit, row));
            _list.Children.Add(row);
        }
        var hasSearch = !string.IsNullOrWhiteSpace(_box.Text);
        if (_rows.Count == 0 && hasSearch)
        {
            var none = BarPanel.Text(_model.IsLooking ? "Buscando…" : "No hay nada con ese nombre.", "muted");
            (none.Margin, none.HorizontalAlignment) = (new(10, 18), HorizontalAlignment.Center);
            _list.Children.Add(none);
        }
        _line.IsVisible = _scroll.IsVisible = _list.Children.Count > 0;
        var kept = _hasMoved ? _rows.Find(r => r.Hit.Key == _chosen?.Key).Hit : null;
        Choose(kept ?? (_rows.Count > 0 ? _rows[0].Hit : null), scrolls: false);
        if (!_hasMoved) _scroll.Offset = default;
    }

    private Border RowFor(SpotlightHit hit)
    {
        var isBest = hit.Section is SpotlightModel.Best or SpotlightModel.Math or SpotlightModel.Dates;
        var side = isBest ? 40 : 28;
        Control icon;
        if (hit.Icon is { } lazy)
        {
            var image = new Image { Width = side, Height = side };
            RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
            image.Bind(Image.SourceProperty, new Avalonia.Data.Binding(nameof(LazyIcon.Image)) { Source = lazy });
            icon = image;
        }
        else
        {
            var line = BarPanel.Line(hit.Drawing ?? Icons.Search);
            (line.HorizontalAlignment, line.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
            var tile = new Border { Width = side, Height = side, CornerRadius = new(side * 0.24), Child = line };
            tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable("Pressable"));
            icon = tile;
        }
        var name = BarPanel.Text(hit.Name);
        (name.FontSize, name.FontWeight, name.TextWrapping, name.TextTrimming) = (isBest ? 16 : 13.5, isBest ? FontWeight.SemiBold : FontWeight.Medium, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var detail = BarPanel.Text(hit.Detail, "muted");
        (detail.FontSize, detail.TextWrapping, detail.TextTrimming) = (12, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var verb = BarPanel.Text(hit.Verb, "muted");
        verb.FontSize = 12;
        var grid = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 12 };
        var words = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { name, detail } };
        Grid.SetColumn(words, 1);
        Grid.SetColumn(verb, 2);
        grid.Children.AddRange([icon, words, verb]);
        var row = new Border { Child = grid, Padding = new(10, isBest ? 9 : 6), CornerRadius = new(11), Background = Brushes.Transparent, Cursor = new(StandardCursorType.Hand) };
        AutomationProperties.SetName(row, $"{hit.Name}, {hit.Detail}");
        // El ratón quieto encima de la lista no cambia lo elegido con el teclado.
        Point? was = null;
        row.PointerMoved += (_, e) =>
        {
            var at = e.GetPosition(this);
            if (was is { } old && old != at) { _hasMoved = true; Choose(hit, scrolls: false); }
            was = at;
        };
        row.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left && new Rect(row.Bounds.Size).Contains(e.GetPosition(row))) Use(hit); };
        if (MenuFor(hit) is { } menu) row.ContextMenu = menu;
        return row;
    }

    private ContextMenu? MenuFor(SpotlightHit hit)
    {
        if (hit.Path is null && hit.App is null) return null;
        var menu = new ContextMenu();
        void Add(string icon, string text, Action action)
        {
            var item = new MenuItem { Header = text, Icon = BarPanel.Line(icon) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add(Icons.Add, hit.Verb, () => Use(hit));
        if (hit.Path is { } path)
        {
            Add(Icons.Folder, "Mostrar ubicación", () => ShowPlace(path));
            Add(Icons.List, "Copiar la ruta", () => Copy(path));
        }
        if (hit.App is { } app)
        {
            if (!app.Path.StartsWith(StoreApps.Prefix, StringComparison.OrdinalIgnoreCase)) Add(Icons.Folder, "Mostrar ubicación", () => ShowPlace(Core.Apps.TargetOf(app.Path) is var target && File.Exists(target) ? target : app.Path));
            Add(Icons.Pin, DockSettings.Load(Services.DockFile).IsBar ? "Mantener en la barra" : "Mantener en el dock", () => { if (!DockWindow.HasPin(app.Path)) DockWindow.AddPin(app.Path); });
        }
        return menu;
    }

    private void Choose(SpotlightHit? hit, bool scrolls)
    {
        _chosen = hit;
        foreach (var (other, row) in _rows)
        {
            if (other == hit) row.Bind(Border.BackgroundProperty, row.GetResourceObservable("Pressable"));
            else row.Background = Brushes.Transparent;
            if (other == hit && scrolls) row.BringIntoView();
        }
        _hint.Text = hit is null ? "Escribe el nombre de algo, una cuenta o «hoy»."
            : hit.Path is not null ? "Intro abre · Ctrl + Intro enseña dónde está · Ctrl + Mayús + C copia la ruta" : $"Intro: {hit.Verb.ToLowerInvariant()} · Flechas para elegir · Esc para cerrar";
    }
}
