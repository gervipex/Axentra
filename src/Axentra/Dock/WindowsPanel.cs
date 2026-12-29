using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Las ventanas abiertas de un programa, para elegir cuál se pone delante: con una foto de cada una en la barra, y solo sus nombres en el dock.</summary>
public sealed class WindowsPanel : BarPanel
{
    private const double TileWidth = 150, PictureHeight = 79, Gap = 2, Side = 7;
    private const double ListWidth = 300, RowHeight = 34, ShortRow = 28;
    private const int MostColumns = 4, MostPictures = 12;
    private readonly bool _isList;
    private readonly nint _front = OpenWindows.Foreground;
    private readonly DockIcon _icon;
    private readonly Action<nint> _bring;
    private readonly double _scale;
    private readonly UniformGrid _grid;
    private readonly Dictionary<nint, Bitmap?> _pictures = [];
    private IReadOnlyList<(nint, string)> _shown = [];

    /// <param name="openAnother">Abre otra ventana del mismo programa.</param>
    /// <param name="bring">Pone delante la elegida.</param>
    public WindowsPanel(DockIcon icon, double scale, bool isList, Action openAnother, Action<nint> bring) : base(TitleFor(icon), isList ? ListWidth : WidthFor(icon.Windows.Count), TimeSpan.FromSeconds(1))
    {
        (_icon, _scale, _isList, _bring) = (icon, scale, isList, bring);
        _grid = new() { ColumnSpacing = Gap, RowSpacing = isList ? 2 : Gap };
        (Body.Margin, Body.Spacing) = (new(isList ? 10 : Side), isList ? 10 : 2);
        Body.Children.Add(new ScrollViewer { MaxHeight = 460, Content = _grid });
        var text = Text("Abrir otra ventana");
        (text.FontSize, text.VerticalAlignment) = (isList ? 13 : 12, VerticalAlignment.Center);
        var plus = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M5,0 V10 M0,5 H10"), StrokeThickness = 1.6, VerticalAlignment = VerticalAlignment.Center };
        plus.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, plus.GetResourceObservable("Ink"));
        var another = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { plus, text } }, Padding = new(10, 0), CornerRadius = new(ItemCorner), Height = isList ? RowHeight : ShortRow, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
        another.Classes.Add("flat");
        Avalonia.Automation.AutomationProperties.SetName(another, "Abrir otra ventana");
        another.Click += (_, _) => { openAnother(); Close(); };
        Body.Children.Add(another);
    }

    public static string TitleFor(DockIcon icon) => $"Ventanas de {icon.Title}";

    private static double WidthFor(int count) => Math.Min(count, MostColumns) is var columns ? 2 * Side + columns * TileWidth + (columns - 1) * Gap : 0;

    // Una que se cierra o cambia de nombre se nota al momento.
    protected override void Refresh()
    {
        var windows = _icon.Windows;
        if (windows.Count == 0) { Close(); return; }
        if (_shown.SequenceEqual(windows.Select(w => (w.Handle, w.Title)))) return;
        _shown = windows.Select(w => (w.Handle, w.Title)).ToList();
        _grid.Columns = _isList ? 1 : Math.Min(windows.Count, MostColumns);
        _grid.Children.Clear();
        foreach (var window in windows) _grid.Children.Add(_isList ? Row(window) : Tile(window, windows.Count <= MostPictures));
    }

    private Control Tile(OpenWindow window, bool hasPicture)
    {
        var name = Text(window.Title);
        (name.TextWrapping, name.TextTrimming, name.FontSize) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 12);
        var content = new StackPanel { Spacing = 5, Children = { name } };
        if (hasPicture)
        {
            var photo = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(photo, BitmapInterpolationMode.HighQuality);
            // Las minimizadas no se dejan fotografiar: sale el icono.
            var icon = new Image { Source = _icon.Image, Width = 32, Height = 32 };
            content.Children.Add(new Border { Height = PictureHeight, CornerRadius = new(6), ClipToBounds = true, Background = new SolidColorBrush(Colors.Gray, 0.18), Child = new Panel { Children = { icon, photo } } });
            _ = ShowAsync(window.Handle, photo, icon);
        }
        name.Margin = new(2, 0, 26, 0);
        var open = new Button { Content = content, Padding = new(5, 6, 5, 5), CornerRadius = new(ItemCorner), Height = double.NaN, MinHeight = 0 };
        return WithClose(window, open, new() { Margin = new(0, 2, 3, 0), VerticalAlignment = VerticalAlignment.Top });
    }

    // Como el menú del dock de un Mac: una línea por ventana, y la marca en la que está delante.
    private Control Row(OpenWindow window)
    {
        var name = Text(window.Title);
        (name.TextWrapping, name.TextTrimming, name.FontSize, name.VerticalAlignment, name.Margin) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 13, VerticalAlignment.Center, new(24, 0, 28, 0));
        var mark = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,4 L3.5,7.5 L10,0"), StrokeThickness = 1.6, IsVisible = window.Handle == _front, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new(4, 0, 0, 0) };
        mark.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, mark.GetResourceObservable("Ink"));
        var open = new Button { Content = new Panel { Children = { mark, name } }, Padding = new(6, 0), CornerRadius = new(ItemCorner), Height = RowHeight, MinHeight = 0, VerticalContentAlignment = VerticalAlignment.Stretch };
        return WithClose(window, open, new() { Margin = new(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
    }

    private Control WithClose(OpenWindow window, Button open, Button close)
    {
        open.Classes.Add("flat");
        (open.HorizontalAlignment, open.HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch);
        Avalonia.Automation.AutomationProperties.SetName(open, window.Title);
        // Solo si alguien se queda parado: al pasar de largo taparía la de al lado.
        ToolTip.SetTip(open, window.Title);
        ToolTip.SetShowDelay(open, 1200);
        open.Click += (_, _) => { _bring(window.Handle); Close(); };
        MakeCross(close, $"Cerrar {window.Title}", "Cerrar esta ventana");
        close.Click += (_, _) => OpenWindows.Close(window.Handle);
        return new Panel { Children = { open, close } };
    }

    internal static WriteableBitmap Draw(WindowPicture taken)
    {
        var bitmap = new WriteableBitmap(new PixelSize(taken.Width, taken.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var frame = bitmap.Lock();
        for (var y = 0; y < taken.Height; y++) System.Runtime.InteropServices.Marshal.Copy(taken.Pixels, y * taken.Width * 4, frame.Address + y * frame.RowBytes, taken.Width * 4);
        return bitmap;
    }

    private async Task ShowAsync(nint window, Image photo, Image icon)
    {
        if (!_pictures.TryGetValue(window, out var picture))
        {
            var taken = await Task.Run(() => WindowPicture.Take(window, (int)(TileWidth * _scale), (int)(PictureHeight * _scale)));
            _pictures[window] = picture = taken is null ? null : Draw(taken);
        }
        photo.Source = picture;
        icon.IsVisible = picture is null;
    }
}
