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
        var thread = new Thread(() => { foreach (var read in pending.GetConsumingEnumerable()) Try(read); }) { IsBackground = true, Name = "Iconos" };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA); // lo exige el explorador de Windows
        thread.Start();
        return pending;
    }

    // Un icono estropeado no puede cerrar el programa.
    private static void Try(Action read)
    {
        try { read(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Services.Log.Write($"Error al leer un icono: {e.Message}"); }
    }

    /// <summary>Icono grande reducido, para que una pantalla llena de ellos no ocupe mucha memoria.</summary>
    public static LazyIcon ForLauncher(string path, bool likeMac, int size = 96) => new(() =>
    {
        // Windows mete los iconos pequeños en un marco al pedirlos como imagen; solo hace falta para las apps de la tienda.
        var icon = path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal) ? null : IconReader.LargeForPath(path);
        icon ??= IconReader.ForShellItem(path, size);
        if (likeMac && (WindowsArt.For(path, size) ?? MacTile(icon, size)) is { } tile) return tile;
        var bitmap = Convert(icon);
        if (bitmap is null || bitmap.PixelSize.Width <= size) return bitmap;
        var small = new RenderTargetBitmap(new PixelSize(size, size));
        using (bitmap)
        using (var canvas = small.CreateDrawingContext())
        using (canvas.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            canvas.DrawImage(bitmap, new Rect(0, 0, size, size));
        return small;
    });

    /// <summary>El del programa que manda una notificación.</summary>
    public static LazyIcon ForNotice(string app, int size)
    {
        var lazy = new LazyIcon();
        Pending.Add(() =>
        {
            if ((Read(() => Notices.PictureOf(app) is { } file ? new Bitmap(file) : null) ?? Read(() => Convert(IconReader.ForShellItem(StoreApps.Prefix + app, size)))) is { } image)
                Dispatcher.UIThread.Post(() => lazy.Image = image, DispatcherPriority.Background);
        });
        return lazy;
    }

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
        var box = TileBox(size);
        var outline = Shadow(canvas, box);
        var drawn = new Rect(shape.Left, shape.Top, shape.Width, shape.Height);
        using (canvas.PushGeometryClip(outline))
        {
            if (shape.Fill == IconFill.Square)
                canvas.DrawImage(bitmap, drawn.Deflate(shape.Width * 0.025), box);
            else
            {
                // Un círculo de color, como el de WhatsApp o Spotify, sigue hasta los bordes; lo demás va sobre blanco, o sobre oscuro si es blanco.
                var (top, bottom) = shape.Rim is { } rim ? (Color.FromUInt32(rim), Color.FromUInt32(rim))
                    : shape.IsPale ? (Color.Parse("#5B6675"), Color.Parse("#2E3540")) : (Colors.White, Color.Parse("#E9ECF1"));
                canvas.DrawRectangle(Down(top, bottom), null, box);
                var scale = box.Width * (shape.Rim is null ? 0.7 : 0.88) / Math.Max(shape.Width, shape.Height);
                canvas.DrawImage(bitmap, drawn, box.CenterRect(new Rect(0, 0, shape.Width * scale, shape.Height * scale)));
            }
        }
        Finish(canvas, outline, size);
        return tile;
    }

    /// <summary>Lo que ocupa la base: alrededor queda sitio para la sombra.</summary>
    public static Rect TileBox(double size) => new(size * 0.06, size * 0.045, size * 0.88, size * 0.88);

    public static IImmutableBrush Down(Color top, Color bottom) => new ImmutableLinearGradientBrush([new ImmutableGradientStop(0, top), new ImmutableGradientStop(1, bottom)],
        startPoint: new RelativePoint(0, 0, RelativeUnit.Relative), endPoint: new RelativePoint(0, 1, RelativeUnit.Relative));

    /// <summary>Pinta la sombra y devuelve el contorno: un cuadrado cuyos lados se curvan poco a poco hacia las esquinas.</summary>
    public static Geometry Shadow(DrawingContext canvas, Rect box)
    {
        var outline = new StreamGeometry();
        using (var draw = outline.Open())
        {
            // La curva empieza antes que en una esquina redonda corriente y se cierra más: el lado y la esquina se funden.
            var (reach, pull) = (box.Width * 0.3, box.Width * 0.085);
            draw.BeginFigure(box.TopLeft + new Point(reach, 0), true);
            draw.LineTo(box.TopRight + new Point(-reach, 0));
            draw.CubicBezierTo(box.TopRight + new Point(-pull, 0), box.TopRight + new Point(0, pull), box.TopRight + new Point(0, reach));
            draw.LineTo(box.BottomRight + new Point(0, -reach));
            draw.CubicBezierTo(box.BottomRight + new Point(0, -pull), box.BottomRight + new Point(-pull, 0), box.BottomRight + new Point(-reach, 0));
            draw.LineTo(box.BottomLeft + new Point(reach, 0));
            draw.CubicBezierTo(box.BottomLeft + new Point(pull, 0), box.BottomLeft + new Point(0, -pull), box.BottomLeft + new Point(0, -reach));
            draw.LineTo(box.TopLeft + new Point(0, reach));
            draw.CubicBezierTo(box.TopLeft + new Point(0, pull), box.TopLeft + new Point(pull, 0), box.TopLeft + new Point(reach, 0));
            draw.EndFigure(true);
        }
        var corner = box.Width * 0.24;
        canvas.DrawRectangle(Brushes.Transparent, null, new RoundedRect(box.Deflate(box.Width * 0.02), corner), new BoxShadows(new BoxShadow { OffsetY = box.Width * 0.022, Blur = box.Width * 0.055, Color = Color.FromUInt32(0x59000000) }));
        return outline;
    }

    /// <summary>Un brillo muy fino arriba y el borde.</summary>
    public static void Finish(DrawingContext canvas, Geometry outline, double size)
    {
        canvas.DrawGeometry(null, new ImmutablePen(0x12000000u, Math.Max(1, size / 128)), outline);
        using (canvas.PushGeometryClip(outline))
            canvas.DrawGeometry(null, new ImmutablePen(Down(Color.FromUInt32(0x66FFFFFF), Color.FromUInt32(0x00FFFFFF)), Math.Max(1.5, size / 64)), outline);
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
                icon = PackageFamily.Of(app.Path) is { } family && Dock.DockWindow.StoreNames.Keys.FirstOrDefault(p => PackageFamily.Of(p) == family) is { } store ? IconReader.ForShellItem(store, 4 * size)
                    : !app.Path.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase) && IconReader.HasOwn(app.Path) ? IconReader.LargeForPath(app.Path) : null;
                // Los dibujos pequeños que traen muchos programas tienen los bordes a dientes: se parte del grande.
                icon = icon?.Shrink(size);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Dispatcher.UIThread.Post(() => lazy.Image = Read(() => Convert(icon) ?? (app.Icon is { Length: > 0 } png ? new Bitmap(new MemoryStream(png)) : null)) ?? Dock.Artwork.Letter(app.Name));
        });
        return Tray[(app.Path, size)] = lazy;
    }

    private static readonly Dictionary<(string Path, int Size), LazyIcon> Tray = [];
    private LazyIcon() { }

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
