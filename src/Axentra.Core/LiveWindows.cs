using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Una ventana transparente que enseña otras en vivo, donde y al tamaño que se le diga. Las pinta Windows: no gasta memoria ni procesador. El ratón la atraviesa.</summary>
public sealed class LiveWindows : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct Look { public uint What; public ScreenRect To, From; public byte Opacity; public int IsVisible, OnlyInside; }
    [StructLayout(LayoutKind.Sequential)] private struct Extent { public int Width, Height; }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint to, nint from, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out Extent size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, in Look look);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint how);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);

    /// <summary>Una de las que enseña.</summary>
    public sealed class View
    {
        internal nint Thumb { get; init; }
        internal int Width { get; init; }
        internal int Height { get; init; }
        /// <summary>Dónde está la de verdad, sin su borde invisible.</summary>
        public ScreenRect Area { get; init; }
    }

    private readonly ScreenRect _all;
    private readonly nint _handle;
    private readonly List<nint> _thumbs = [];

    public LiveWindows(ScreenRect all) => (_all, _handle) = (all, Genie.BlankSheet(all));

    /// <summary>Las últimas que se añaden salen por delante.</summary>
    /// <returns>null si Windows no presta la imagen de esa ventana.</returns>
    public View? Add(nint window, ScreenRect area)
    {
        if (_handle == 0 || DwmRegisterThumbnail(_handle, window, out var thumb) != 0) return null;
        if (DwmQueryThumbnailSourceSize(thumb, out var size) != 0 || size is not { Width: > 1, Height: > 1 })
        {
            DwmUnregisterThumbnail(thumb);
            return null;
        }
        _thumbs.Add(thumb);
        return new() { Thumb = thumb, Width = size.Width, Height = size.Height, Area = Genie.WithoutBorder(area, size.Width, size.Height) };
    }

    /// <param name="to">En píxeles de la pantalla.</param>
    public void Place(View view, ScreenRect to, byte opacity = 255)
    {
        const uint all = 1 | 2 | 4 | 8 | 16;
        DwmUpdateThumbnailProperties(view.Thumb, new Look
        {
            What = all, Opacity = opacity, IsVisible = opacity > 0 && to is { Width: > 0, Height: > 0 } ? 1 : 0, From = new() { Right = view.Width, Bottom = view.Height },
            To = new() { Left = to.Left - _all.Left, Top = to.Top - _all.Top, Right = to.Right - _all.Left, Bottom = to.Bottom - _all.Top },
        });
    }

    public void Remove(View view) { if (_thumbs.Remove(view.Thumb)) DwmUnregisterThumbnail(view.Thumb); }

    private const uint OnlyOrder = 0x1 | 0x2 | 0x10 | 0x40; // ni sitio, ni tamaño, ni foco; y a la vista

    /// <summary>Por encima de todo.</summary>
    public void PutAbove() => _ = _thumbs.Count > 0 && SetWindowPos(_handle, -1, 0, 0, 0, 0, OnlyOrder);

    /// <summary>Justo debajo de esa ventana.</summary>
    public void PutBelow(nint window) => _ = _thumbs.Count > 0 && SetWindowPos(_handle, window, 0, 0, 0, 0, OnlyOrder);

    public void Dispose()
    {
        foreach (var thumb in _thumbs) DwmUnregisterThumbnail(thumb);
        _thumbs.Clear();
        if (_handle != 0) DestroyWindow(_handle);
    }
}
