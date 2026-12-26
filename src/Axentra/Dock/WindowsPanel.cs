using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Las ventanas abiertas de un programa, con una foto de cada una, para elegir cuál se pone delante.</summary>
public sealed class WindowsPanel : BarPanel
{
    private const double TileWidth = 176, PictureHeight = 104, Gap = 8;
    private const int MostColumns = 4, MostPictures = 12;
    private readonly DockIcon _icon;
    private readonly double _scale;
    private readonly UniformGrid _grid;
    private readonly Dictionary<nint, Bitmap?> _pictures = [];
    private IReadOnlyList<(nint, string)> _shown = [];

    public WindowsPanel(DockIcon icon, double scale) : base($"Ventanas de {icon.Title}", WidthFor(icon.Windows.Count), TimeSpan.FromSeconds(1))
    {
        (_icon, _scale) = (icon, scale);
        _grid = new() { Columns = Math.Min(icon.Windows.Count, MostColumns), ColumnSpacing = Gap, RowSpacing = Gap };
        Body.Children.Add(new ScrollViewer { MaxHeight = 460, Content = _grid });
    }

    private static double WidthFor(int count) => Math.Min(count, MostColumns) is var columns ? 36 + columns * TileWidth + (columns - 1) * Gap : 0;

    // Una que se cierra o cambia de nombre se nota al momento.
    protected override void Refresh()
    {
        var windows = _icon.Windows;
        if (windows.Count == 0) { Close(); return; }
        if (_shown.SequenceEqual(windows.Select(w => (w.Handle, w.Title)))) return;
        _shown = windows.Select(w => (w.Handle, w.Title)).ToList();
        _grid.Columns = Math.Min(windows.Count, MostColumns);
        _grid.Children.Clear();
        foreach (var window in windows) _grid.Children.Add(Tile(window, windows.Count <= MostPictures));
    }

    private Control Tile(OpenWindow window, bool hasPicture)
    {
        var name = Text(window.Title);
        (name.TextWrapping, name.TextTrimming, name.FontSize) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 12);
        var content = new StackPanel { Spacing = 6, Children = { name } };
        if (hasPicture)
        {
            var photo = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(photo, BitmapInterpolationMode.HighQuality);
            // Las minimizadas no se dejan fotografiar: sale el icono.
            var icon = new Image { Source = _icon.Image, Width = 40, Height = 40 };
            content.Children.Add(new Border { Height = PictureHeight, CornerRadius = new(8), ClipToBounds = true, Background = new SolidColorBrush(Colors.Gray, 0.18), Child = new Panel { Children = { icon, photo } } });
            _ = ShowAsync(window.Handle, photo, icon);
        }
        var open = new Button { Content = content, Classes = { "flat" }, Padding = new(8), CornerRadius = new(12), Height = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        name.Margin = new(2, 0, 26, 0);
        Avalonia.Automation.AutomationProperties.SetName(open, window.Title);
        ToolTip.SetTip(open, window.Title);
        open.Click += (_, _) => { OpenWindows.Activate(window.Handle); Close(); };
        var cross = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L8,8 M8,0 L0,8"), StrokeThickness = 1.4 };
        cross.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, cross.GetResourceObservable("Ink"));
        var close = new Button
        {
            Content = cross, Classes = { "flat" }, Width = 24, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(8), Margin = new(0, 4, 6, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        Avalonia.Automation.AutomationProperties.SetName(close, $"Cerrar {window.Title}");
        ToolTip.SetTip(close, "Cerrar esta ventana");
        close.Click += (_, _) => OpenWindows.Close(window.Handle);
        return new Panel { Children = { open, close } };
    }

    private async Task ShowAsync(nint window, Image photo, Image icon)
    {
        if (!_pictures.TryGetValue(window, out var picture))
        {
            var taken = await Task.Run(() => WindowPicture.Take(window, (int)(TileWidth * _scale), (int)(PictureHeight * _scale)));
            if (taken is not null)
            {
                var bitmap = new WriteableBitmap(new PixelSize(taken.Width, taken.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                using (var frame = bitmap.Lock())
                    for (var y = 0; y < taken.Height; y++) System.Runtime.InteropServices.Marshal.Copy(taken.Pixels, y * taken.Width * 4, frame.Address + y * frame.RowBytes, taken.Width * 4);
                picture = bitmap;
            }
            _pictures[window] = picture;
        }
        photo.Source = picture;
        icon.IsVisible = picture is null;
    }
}
