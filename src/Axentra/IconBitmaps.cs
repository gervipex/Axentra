using Avalonia;
using Avalonia.Media.Imaging;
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
    public static LazyIcon ForLauncher(string path) => new(() =>
    {
        const int size = 96;
        // Windows mete los iconos pequeños en un marco al pedirlos como imagen; solo hace falta para las apps de la tienda.
        var icon = path.StartsWith(StoreApps.Prefix, StringComparison.Ordinal) ? null : IconReader.LargeForPath(path);
        var bitmap = Convert(icon ?? IconReader.ForShellItem(path, size));
        if (bitmap is null || bitmap.PixelSize.Width <= size) return bitmap;
        var small = new RenderTargetBitmap(new PixelSize(size, size));
        using (bitmap)
        using (var canvas = small.CreateDrawingContext())
        using (canvas.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            canvas.DrawImage(bitmap, new Rect(0, 0, size, size));
        return small;
    });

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
