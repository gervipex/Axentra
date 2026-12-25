using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Threading;
using System.Collections.Concurrent;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Axentra;

/// <summary>Icono que se carga después de pintar la fila, para que las listas largas aparezcan enseguida.</summary>
public partial class LazyIcon : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMissing))] public partial Bitmap? Image { get; set; }
    public bool IsMissing => Image is null;

    private static readonly BlockingCollection<Action> Pending = StartReader();

    /// <summary>Pedir iconos a Windows es lento: se hace en un hilo aparte para no frenar los clics.</summary>
    public LazyIcon(Func<IconImage?> read) => Pending.Add(() =>
    {
        if (Read(() => Convert(read())) is { } image) Dispatcher.UIThread.Post(() => Image = image, DispatcherPriority.Background);
    });

    private static BlockingCollection<Action> StartReader()
    {
        var pending = new BlockingCollection<Action>();
        var thread = new Thread(() => { foreach (var read in pending.GetConsumingEnumerable()) read(); }) { IsBackground = true, Name = "Iconos" };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA); // lo exige el explorador de Windows
        thread.Start();
        return pending;
    }

    /// <summary>Icono grande reducido a 96 píxeles, para que una pantalla llena de ellos no ocupe mucha memoria.</summary>
    public static LazyIcon ForLauncher(string path, bool likeMac) => new(() =>
    {
        const int size = 96;
        // Windows mete los iconos pequeños en un marco al pedirlos como imagen; solo hace falta para las apps de la tienda.
        var icon = path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal) ? null : IconReader.LargeForPath(path);
        icon ??= IconReader.ForShellItem(path, size);
        if (likeMac && MacTile(icon, size) is { } tile) return tile;
        var bitmap = Convert(icon);
        if (bitmap is null || bitmap.PixelSize.Width <= size) return bitmap;
        var small = new RenderTargetBitmap(new PixelSize(size, size));
        using (bitmap)
        using (var canvas = small.CreateDrawingContext())
        using (canvas.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            canvas.DrawImage(bitmap, new Rect(0, 0, size, size));
        return small;
    });

    /// <summary>El icono con la forma de los del Mac: los cuadrados se redondean y las figuras sueltas van sobre una base clara.</summary>
    public static Bitmap? MacTile(IconImage? icon, int size)
    {
        if (icon is null || IconShape.Of(icon) is not { } shape) return null;
        using var bitmap = Convert(icon)!;
        var tile = new RenderTargetBitmap(new PixelSize(size, size));
        using var canvas = tile.CreateDrawingContext();
        // Al reducir mucho, el método fino se salta píxeles y los bordes salen a dientes: el medio los promedia.
        var isMuchSmaller = Math.Max(shape.Width, shape.Height) > size * 1.5;
        using var options = canvas.PushRenderOptions(new() { BitmapInterpolationMode = isMuchSmaller ? BitmapInterpolationMode.MediumQuality : BitmapInterpolationMode.HighQuality });
        var box = new Rect(0, 0, size, size).Deflate(size * 0.045);
        var corner = box.Width * 0.225;
        var drawn = new Rect(shape.Left, shape.Top, shape.Width, shape.Height);
        using (canvas.PushClip(new RoundedRect(box, corner)))
        {
            if (shape.Fill == IconFill.Square)
                canvas.DrawImage(bitmap, drawn.Deflate(shape.Width * 0.01), box);
            else
            {
                var (top, bottom) = shape.IsPale ? ("#5B6675", "#343C48") : ("#FFFFFF", "#E3E7ED");
                canvas.DrawRectangle(new ImmutableLinearGradientBrush([new ImmutableGradientStop(0, Color.Parse(top)), new ImmutableGradientStop(1, Color.Parse(bottom))],
                    startPoint: new RelativePoint(0, 0, RelativeUnit.Relative), endPoint: new RelativePoint(0, 1, RelativeUnit.Relative)), null, box);
                var scale = box.Width * 0.72 / Math.Max(shape.Width, shape.Height);
                canvas.DrawImage(bitmap, drawn, box.CenterRect(new Rect(0, 0, shape.Width * scale, shape.Height * scale)));
            }
        }
        canvas.DrawRectangle(null, new ImmutablePen(0x14000000u, Math.Max(1, size / 128.0)), box, corner, corner);
        return tile;
    }

    /// <summary>Icono de un programa en segundo plano: el mejor que traiga, y si no trae, la copia pequeña que guarda Windows.</summary>
    public static LazyIcon ForTray(TrayApp app, int size)
    {
        if (Tray.TryGetValue((app.Path, size), out var known)) return known;
        var lazy = new LazyIcon();
        Pending.Add(() =>
        {
            IconImage? icon = null;
            try
            {
                icon = PackageFamily.Of(app.Path) is { } family && Dock.DockWindow.StoreNames.Keys.FirstOrDefault(p => PackageFamily.Of(p) == family) is { } store ? IconReader.ForShellItem(store, 256)
                    : IconReader.HasOwn(app.Path) ? IconReader.LargeForPath(app.Path) : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Dispatcher.UIThread.Post(() => lazy.Image = Read(() => MacTile(icon, size) ?? MacTile(FromPng(app.Icon), size)) ?? Dock.Artwork.Letter(app.Name));
        });
        return Tray[(app.Path, size)] = lazy;
    }

    private static readonly Dictionary<(string Path, int Size), LazyIcon> Tray = [];
    private LazyIcon() { }

    private static IconImage? FromPng(byte[]? png)
    {
        if (png is not { Length: > 0 }) return null;
        using var picture = WriteableBitmap.Decode(new MemoryStream(png));
        var side = Math.Min(picture.PixelSize.Width, picture.PixelSize.Height);
        using var copy = new WriteableBitmap(new PixelSize(side, side), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var frame = copy.Lock();
        picture.CopyPixels(frame);
        var pixels = new byte[side * side * 4];
        for (var y = 0; y < side; y++) System.Runtime.InteropServices.Marshal.Copy(frame.Address + y * frame.RowBytes, pixels, y * side * 4, side * 4);
        return new(side, pixels);
    }

    public static LazyIcon FromImageFile(string? file) => new(() =>
    {
        if (file is null) return (Bitmap?)null;
        using var stream = File.OpenRead(file);
        return Bitmap.DecodeToWidth(stream, 96);
    });

    private LazyIcon(Func<Bitmap?> read) => Dispatcher.UIThread.Post(() => Image = Read(read), DispatcherPriority.Background);

    private static Bitmap? Read(Func<Bitmap?> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException) { return null; } // se queda la inicial
    }

    public static Bitmap? Convert(IconImage? icon)
    {
        if (icon is null) return null;
        var bitmap = new WriteableBitmap(new PixelSize(icon.Size, icon.Size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var frame = bitmap.Lock();
        for (var y = 0; y < icon.Size; y++)
            System.Runtime.InteropServices.Marshal.Copy(icon.Pixels, y * icon.Size * 4, frame.Address + y * frame.RowBytes, icon.Size * 4);
        return bitmap;
    }
}
