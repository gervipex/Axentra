using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Axentra;

/// <summary>Icono que se carga después de pintar la fila, para que las listas largas aparezcan enseguida.</summary>
public partial class LazyIcon : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMissing))] public partial Bitmap? Image { get; set; }
    public bool IsMissing => Image is null;

    public LazyIcon(Func<IconImage?> read) => Dispatcher.UIThread.Post(() =>
    {
        try { Image = Convert(read()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { } // se queda la inicial
    }, DispatcherPriority.Background);

    private static Bitmap? Convert(IconImage? icon)
    {
        if (icon is null) return null;
        var bitmap = new WriteableBitmap(new PixelSize(icon.Size, icon.Size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var frame = bitmap.Lock();
        for (var y = 0; y < icon.Size; y++)
            System.Runtime.InteropServices.Marshal.Copy(icon.Pixels, y * icon.Size * 4, frame.Address + y * frame.RowBytes, icon.Size * 4);
        return bitmap;
    }
}
