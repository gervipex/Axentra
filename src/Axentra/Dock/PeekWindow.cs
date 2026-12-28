using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>
/// La barra espaciadora enseña el archivo marcado en el Explorador, sin abrirlo. Otra vez, o Escape, lo cierra; con las flechas pasa al siguiente.
/// La ventana no coge el foco: el Explorador sigue mandando.
/// </summary>
public sealed class Peek
{
    private const int Space = 0x20, Escape = 0x1B;
    private readonly HashSet<int> _held = [];
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private PeekWindow? _window;
    private nint _explorer;
    private volatile bool _isOpen;
    private long _typed;
    private bool _asking;

    public bool IsOn { get; set; }

    public Peek() => _follow.Tick += (_, _) => Follow();

    /// <summary>Se llama en el hilo del teclado. True si la tecla era para esto.</summary>
    public bool Handle(int key, bool down)
    {
        const long pause = 900;
        if (!down)
        {
            if (_held.Remove(key)) return true;
            if (_isOpen && key is >= 0x21 and <= 0x28) Dispatcher.UIThread.Post(Follow); // flechas, inicio, fin y páginas
            return false;
        }
        if (_held.Contains(key)) return true; // sigue pulsada
        if (!IsOn || key is not (Space or Escape))
        {
            if (IsLetter(key)) _typed = Environment.TickCount64;
            return false;
        }
        if (key == Escape && !_isOpen || KeyHook.AnyModifier || !ExplorerPick.IsInList(OpenWindows.Foreground)) return false;
        // Escribiendo el nombre de un archivo para saltar a él, el espacio es parte del nombre.
        if (!_isOpen && Environment.TickCount64 - _typed < pause) { _typed = Environment.TickCount64; return false; }
        _held.Add(key);
        Dispatcher.UIThread.Post(() => Toggle(key == Space));
        return true;
    }

    private static bool IsLetter(int key) => key is >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xE2;

    private void Toggle(bool opens)
    {
        if (_window is not null) Close();
        else if (opens) _ = AskAsync(OpenWindows.Foreground);
    }

    /// <summary>Hay otra ventana delante.</summary>
    public void Front(nint window)
    {
        if (_window is not null && window != _explorer && OpenWindows.ProcessOf(window) != Environment.ProcessId) Close();
    }

    public void Close()
    {
        _follow.Stop();
        _window?.Leave();
        (_window, _isOpen) = (null, false);
    }

    private void Follow()
    {
        if (_window is not null) _ = AskAsync(_explorer);
    }

    private async Task AskAsync(nint explorer)
    {
        if (_asking) return;
        _asking = true;
        try
        {
            var path = await OnShellThread(() => ExplorerPick.Selected(explorer));
            if (path is null || path == _window?.Path) return;
            if (_window is null)
            {
                if (OpenWindows.Foreground != explorer || OpenWindows.AreaOf(explorer) is not { } area) return;
                var screens = Core.Monitor.All();
                if ((screens.FirstOrDefault(s => s.Holds(area)) ?? screens.FirstOrDefault(s => s.IsPrimary)) is not { } screen) return;
                _explorer = explorer;
                _window = new PeekWindow(screen, Close);
                _isOpen = true;
                _follow.Start();
            }
            await _window.ShowAsync(path);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Services.Log.Write($"Error al enseñar un archivo: {e.Message}");
            Close();
        }
        finally { _asking = false; }
    }

    /// <summary>Lo del Explorador y las miniaturas piden un hilo como el de una ventana.</summary>
    public static Task<T> OnShellThread<T>(Func<T> read)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(read()); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true, Name = "Vista de archivo" };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}

public sealed class PeekWindow : Window
{
    private const double Shadow = 14, HeadHeight = 52, Edge = 12;
    private const int MostPages = 5;
    private readonly Core.Monitor _screen;
    private readonly LiquidGlass _glass = new() { Radius = BarPanel.Corner, Strength = 0.4, Adapts = true };
    private readonly FineText _name = new() { FontSize = 14.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, _detail = new() { FontSize = 12.5, Opacity = 0.8, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _place = new() { CornerRadius = new(BarPanel.CardCorner), ClipToBounds = true, Margin = new(Edge, 0, Edge, Edge) };
    private readonly Panel _card;
    private CancellationTokenSource _reading = new();
    private bool _isLeaving;

    /// <summary>El archivo que enseña.</summary>
    public string? Path { get; private set; }

    public PeekWindow(Core.Monitor screen, Action close)
    {
        _screen = screen;
        Title = "Vista de archivo de Axentra";
        WindowDecorations = WindowDecorations.None;
        (CanResize, ShowInTaskbar, ShowActivated, Topmost) = (false, false, false, true);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        this.Bind(ForegroundProperty, this.GetResourceObservable("Ink"));
        _glass.Bind(LiquidGlass.PlainProperty, this.GetResourceObservable("Card"));
        _glass.Bind(LiquidGlass.TintProperty, this.GetResourceObservable("GlassTint"));
        var open = new Button { Content = "Abrir", MinWidth = 84, VerticalAlignment = VerticalAlignment.Center };
        open.Click += (_, _) => { if (Path is { } path) Services.OpenFile(path); close(); };
        var cross = new Button { Content = BarPanel.Line(Icons.Close), Classes = { "flat", "square" }, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(cross, "Cerrar");
        cross.Click += (_, _) => close();
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1, Children = { _name, _detail } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { open, cross } };
        DockPanel.SetDock(buttons, Avalonia.Controls.Dock.Right);
        var head = new DockPanel { Height = HeadHeight, Margin = new(16, 0, 10, 0), Children = { buttons, words } };
        DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
        _card = new Panel
        {
            Margin = new(Shadow), Children =
            {
                new Border { CornerRadius = new(BarPanel.Corner), BoxShadow = BoxShadows.Parse("0 5 13 0 #4D000000") }, _glass, new DockPanel { Children = { head, _place } },
            },
        };
        Content = _card;
        // Lo que hay detrás se mira una vez, de toda la pantalla: al cambiar de archivo cambia de tamaño y ya no se podría sin salir ella misma.
        var area = new PixelRect(screen.Area.Left, screen.Area.Top, screen.Area.Width, screen.Area.Height);
        Position = area.Position;
        _glass.Behind = Backdrop.Capture(area);
        if (_glass.Behind is { } behind) RequestedThemeVariant = behind.LightAt(new(area.X + area.Width / 4, area.Y + area.Height / 4, area.Width / 2, area.Height / 2)) < 0.55 ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        if (Motion.IsEnabled) _card.Opacity = 0;
    }

    private double MostWide => _screen.Area.Width / _screen.Scale * 0.7;
    private double MostTall => _screen.Area.Height / _screen.Scale * 0.76 - HeadHeight - Edge;

    public async Task ShowAsync(string path)
    {
        _reading.Cancel();
        var reading = _reading = new();
        Path = path;
        var side = (int)(Math.Max(MostWide, MostTall) * _screen.Scale);
        var detail = await Task.Run(() => FilePreview.Describe(path));
        // Un archivo que está solo en la nube no se baja para enseñarlo.
        var kind = await Task.Run(() => Directory.Exists(path) || FileFinder.IsInCloud(path) ? PreviewKind.Plain : FilePreview.KindOf(path));
        Control? shown = null;
        var size = new Size(440, 150);
        if (kind == PreviewKind.Text && await Task.Run(() => FilePreview.ReadText(path)) is { } text)
        {
            shown = Paper(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Padding = new(18, 14), Content = new TextBlock { Text = text, FontFamily = new("Cascadia Mono,Consolas,monospace"), FontSize = 13 } });
            size = new(Math.Min(820, MostWide), Math.Min(620, MostTall));
        }
        else if (kind == PreviewKind.Pages) (shown, size) = await PagesAsync(path, reading);
        else if (kind == PreviewKind.Document && await Task.Run(() => OfficePreview.Document(path)) is { } blocks)
            (shown, size) = (Paper(OfficeView.Document(blocks)), new(Math.Min(760, MostWide), MostTall));
        else if (kind == PreviewKind.Sheet && await Task.Run(() => OfficePreview.Sheet(path)) is { } sheet)
        {
            var whole = OfficeView.SizeOf(sheet);
            (shown, size) = (Paper(OfficeView.Sheet(sheet)), new(Math.Clamp(whole.Width, 460, Math.Min(1080, MostWide)), Math.Clamp(whole.Height, 200, Math.Min(660, MostTall))));
        }
        else if ((kind == PreviewKind.Slides ? await Task.Run(() => OfficePreview.Slide(path) is { } slide ? DecodeBytes(slide) : null) ?? await PictureAsync(path, side) : kind == PreviewKind.Picture ? await PictureAsync(path, side) : null) is { } picture)
        {
            var scale = Math.Min(1, Math.Min(MostWide * _screen.Scale / picture.PixelSize.Width, MostTall * _screen.Scale / picture.PixelSize.Height)) / _screen.Scale;
            size = new(Math.Max(380, picture.PixelSize.Width * scale), Math.Max(120, picture.PixelSize.Height * scale));
            shown = new Image { Source = picture, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        }
        if (reading.IsCancellationRequested || _isLeaving) return;
        shown ??= await PlainAsync(path);
        if (reading.IsCancellationRequested || _isLeaving) return;
        (_name.Text, _detail.Text) = (System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? Folders.NameOf(name) : path, detail);
        var old = _place.Child;
        _place.Child = shown;
        Free(old);
        Fit(size);
    }

    private async Task<(Control?, Size)> PagesAsync(string path, CancellationTokenSource reading)
    {
        var wide = Math.Min(860, MostWide);
        var pages = new StackPanel { Spacing = 10 };
        var first = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // La primera se enseña en cuanto está; las demás van llegando.
        _ = Task.Run(() =>
        {
            var count = FilePreview.Pages(path, (int)(wide * _screen.Scale), MostPages, png =>
            {
                var bitmap = new Bitmap(new MemoryStream(png));
                Dispatcher.UIThread.Post(() =>
                {
                    if (reading.IsCancellationRequested) { bitmap.Dispose(); return; }
                    pages.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
                    first.TrySetResult(true);
                });
            }, reading.Token, step => Services.Log.Write($"Un PDF no se ha podido enseñar: {step}"));
            Dispatcher.UIThread.Post(() =>
            {
                first.TrySetResult(false);
                if (count > MostPages) pages.Children.Add(new TextBlock { Text = $"Son {count} páginas. Ábrelo para ver el resto.", Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 6, 0, 16) });
            });
        });
        return await first.Task && !reading.IsCancellationRequested ? (Paper(new ScrollViewer { Content = pages }), new(wide, MostTall)) : (null, new(440, 150));
    }

    private static async Task<Bitmap?> PictureAsync(string path, int side)
    {
        // Estas se leen tal cual, con sus píxeles justos. Las enormes y las demás, con la miniatura de Windows, que endereza las fotos y no gasta tanta memoria.
        const long light = 8 << 20;
        var isExact = System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".webp" or ".bmp" or ".gif";
        if (isExact && await Task.Run(() => new FileInfo(path).Length < light ? Decode(path) : null) is { } exact) return exact;
        var made = await Peek.OnShellThread(() => FilePreview.Thumbnail(path, side));
        if (made is { } thumb)
        {
            var bitmap = new WriteableBitmap(new(thumb.Width, thumb.Height), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using var frame = bitmap.Lock();
            for (var y = 0; y < thumb.Height; y++) System.Runtime.InteropServices.Marshal.Copy(thumb.Pixels, y * thumb.Width * 4, frame.Address + y * frame.RowBytes, thumb.Width * 4);
            return bitmap;
        }
        return isExact || System.IO.Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" ? await Task.Run(() => Decode(path)) : null;
    }

    private static Bitmap? Decode(string path)
    {
        try { return new Bitmap(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
    }

    private static Border Paper(Control inside)
    {
        var paper = new Border { Child = inside };
        paper.Bind(BackgroundProperty, paper.GetResourceObservable("Card"));
        return paper;
    }

    // Sin nada que enseñar, el icono que tiene en el Explorador.
    private static async Task<Control> PlainAsync(string path)
    {
        // El del Explorador y, si no contesta, el que da por su nombre.
        var icon = await Peek.OnShellThread(() => IconReader.ForShellItem(path, 256) ?? IconReader.LargeForPath(path));
        var isDrawn = icon is not null && Enumerable.Range(0, icon.Pixels.Length / 4).Any(i => icon.Pixels[i * 4 + 3] != 0);
        Control shown = isDrawn ? new Image { Source = LazyIcon.Convert(icon), Width = 112, Height = 112 } : Sheet(System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant());
        (shown.HorizontalAlignment, shown.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        AutomationProperties.SetName(shown, isDrawn ? "Icono del archivo" : "Hoja del archivo");
        return shown;
    }

    // Windows no tiene icono para ese tipo: una hoja con su nombre.
    private static Border Sheet(string kind)
    {
        const int most = 6;
        return new()
        {
            Width = 78, Height = 100, CornerRadius = new(10), Background = Brushes.White, BoxShadow = BoxShadows.Parse("0 2 8 0 #33000000"),
            Child = new TextBlock { Text = kind.Length is > 0 and <= most ? kind : "•••", Foreground = new SolidColorBrush(Color.Parse("#2B7F6B")), FontWeight = FontWeight.Bold, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }

    private static Bitmap? DecodeBytes(byte[] bytes)
    {
        try { return new Bitmap(new MemoryStream(bytes)); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    private static void Free(Control? old)
    {
        switch (old)
        {
            case Image { Source: Bitmap picture } image: image.Source = null; picture.Dispose(); break;
            case Border { Child: ScrollViewer { Content: StackPanel pages } }:
                foreach (var page in pages.Children.OfType<Image>()) { var bitmap = page.Source as Bitmap; page.Source = null; bitmap?.Dispose(); }
                break;
        }
    }

    private void Fit(Size inside)
    {
        (Width, Height) = (inside.Width + 2 * (Edge + Shadow), inside.Height + HeadHeight + Edge + 2 * Shadow);
        var area = _screen.Area;
        Position = new(area.Left + (int)(area.Width - Width * _screen.Scale) / 2, area.Top + (int)(area.Height - Height * _screen.Scale) / 2);
        _glass.InvalidateVisual();
        if (IsVisible) return;
        Show();
        OpenWindows.MakePanel(TryGetPlatformHandle()!.Handle);
        CrispText.SetScale(_card, _screen.Scale);
        if (!Motion.IsEnabled) return;
        _card.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(130) }];
        Dispatcher.UIThread.Post(() => _card.Opacity = 1, DispatcherPriority.Background);
    }

    public async void Leave()
    {
        if (_isLeaving) return;
        _isLeaving = true;
        _reading.Cancel();
        if (Motion.IsEnabled && IsVisible)
        {
            _card.Opacity = 0;
            await Task.Delay(130);
        }
        Free(_place.Child);
        Close();
    }
}
