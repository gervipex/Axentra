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
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetFrame(nint window, int attribute, out ScreenRect value, int size);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);

    /// <summary>Una de las que enseña.</summary>
    public sealed class View
    {
        internal nint Thumb { get; init; }
        internal int Width { get; init; }
        internal int Height { get; init; }
        internal int Skip { get; init; }
        /// <summary>Lo que ha dicho Windows, para el registro.</summary>
        public string Note { get; init; } = "";
        /// <summary>Dónde está la de verdad, sin su borde invisible.</summary>
        public ScreenRect Area { get; init; }
    }

    private readonly ScreenRect _all;
    private readonly nint _handle;
    private readonly List<nint> _thumbs = [];

    public LiveWindows(ScreenRect all) => (_all, _handle) = (all, Registered.Value ? Blank(all) : 0);

    private delegate nint Procedure(nint window, uint message, nint w, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Kind { public int Size; public uint Style; public nint Procedure; public int ClassExtra, WindowExtra; public nint Module, Icon, Cursor, Background; public string? Menu; public string Name; public nint SmallIcon; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(in Kind kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint extended, string kind, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint param);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint color, byte alpha, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);

    private const string Name = "Axentra.Ventanas";
    private static readonly Procedure Answer = (window, message, w, l) => message switch
    {
        0x14 => 1, // el fondo se queda sin pintar: transparente
        0x84 => -1, // el ratón pasa de largo
        _ => DefWindowProcW(window, message, w, l),
    };
    private static readonly Lazy<bool> Registered = new(() => RegisterClassExW(new Kind { Size = Marshal.SizeOf<Kind>(), Procedure = Marshal.GetFunctionPointerForDelegate(Answer), Module = GetModuleHandleW(null), Name = Name }) != 0);

    private static nint Blank(ScreenRect all)
    {
        const uint noRedirection = 0x200000, layered = 0x80000, noActivate = 0x8000000, tool = 0x80, top = 8, through = 0x20, popup = 0x80000000;
        var handle = CreateWindowExW(noRedirection | layered | noActivate | tool | through | top, Name, "Ventanas de Axentra", popup, all.Left, all.Top, all.Width, all.Height, 0, 0, GetModuleHandleW(null), 0);
        if (handle != 0) SetLayeredWindowAttributes(handle, 0, 255, 2);
        return handle;
    }

    /// <summary>La imagen puede venir sin el borde invisible que Windows deja alrededor de la ventana.</summary>
    public static ScreenRect WithoutBorder(ScreenRect area, int width, int height)
    {
        const int thickest = 60;
        var (x, y) = (area.Width - width, area.Height - height);
        return x is > 0 and < thickest && y is >= 0 and < thickest ? new() { Left = area.Left + x / 2, Right = area.Right - (x - x / 2), Top = area.Top, Bottom = area.Bottom - y } : area;
    }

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
        // Windows cuenta el tamaño sin el borde invisible que deja alrededor, pero la imagen empieza en él: sin saltárselo quedaría una raya vacía a la izquierda.
        const int visibleFrame = 9;
        var seen = DwmGetFrame(window, visibleFrame, out var frame, Marshal.SizeOf<ScreenRect>()) == 0 && frame.Width > 0 ? frame : area;
        var skip = size.Width < area.Width ? Math.Max(0, seen.Left - area.Left) : 0;
        return new() { Thumb = thumb, Width = size.Width, Height = size.Height, Skip = skip, Area = WithoutBorder(area, size.Width, size.Height), Note = $"ventana {area.Width}x{area.Height}, a la vista {seen.Width}x{seen.Height}, imagen {size.Width}x{size.Height}, borde {seen.Left - area.Left}" };
    }

    /// <param name="to">En píxeles de la pantalla.</param>
    public void Place(View view, ScreenRect to, byte opacity = 255)
    {
        const uint all = 1 | 2 | 4 | 8 | 16;
        DwmUpdateThumbnailProperties(view.Thumb, new Look
        {
            What = all, Opacity = opacity, IsVisible = opacity > 0 && to is { Width: > 0, Height: > 0 } ? 1 : 0, From = new() { Left = view.Skip, Right = view.Width, Bottom = view.Height },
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
