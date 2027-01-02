using System.ComponentModel;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Axentra.Core;

/// <summary>Una ventana entera, a su tamaño. Los colores van en orden azul, verde, rojo y nada. Solo vive en la memoria.</summary>
public sealed class FullPicture(int width, int height, byte[] pixels)
{
    [StructLayout(LayoutKind.Sequential)] private struct Header { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important; }
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint window, out uint how);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in Header header, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);

    public int Width => width;
    public int Height => height;
    public byte[] Pixels => pixels;

    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out ScreenRect area);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint dc, uint how);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);

    /// <summary>Lo que se ve ahora en ese trozo de la pantalla. null si la ventana no se deja copiar.</summary>
    public static FullPicture? Take(nint window, ScreenRect area) => Draw(window, area, (memory, screen) => BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, 0xCC0020));

    /// <summary>Lo mismo, pero se le pide a la ventana: sale ella aunque tenga algo delante. null si no se deja, o si la da en negro.</summary>
    public static FullPicture? Ask(nint window, ScreenRect area)
    {
        const uint everything = 2;
        if (IsHungAppWindow(window) || !GetWindowRect(window, out var whole)) return null;
        // La da siempre desde su esquina, con el borde invisible en negro, aunque se le diga otro sitio: se recorta después.
        var picture = Draw(window, whole, (memory, _) => PrintWindow(window, memory, everything));
        return picture is null || picture.IsBlack() ? null : picture.Cut(area.Left - whole.Left, area.Top - whole.Top, area.Width, area.Height);
    }

    /// <summary>Un trozo. null si no cabe en ella.</summary>
    public FullPicture? Cut(int left, int top, int wide, int tall)
    {
        if (left < 0 || top < 0 || wide < 1 || tall < 1 || left + wide > Width || top + tall > Height) return null;
        if (wide == Width && tall == Height) return this;
        var made = GC.AllocateUninitializedArray<byte>(wide * tall * 4);
        for (var y = 0; y < tall; y++) pixels.AsSpan(((top + y) * Width + left) * 4, wide * 4).CopyTo(made.AsSpan(y * wide * 4));
        return new(wide, tall, made);
    }

    private bool IsBlack()
    {
        foreach (var color in MemoryMarshal.Cast<byte, int>(pixels)) if ((color & 0xFFFFFF) != 0) return false;
        return true;
    }

    private static FullPicture? Draw(nint window, ScreenRect area, Func<nint, nint, bool> draw)
    {
        if (area is not { Width: > 1, Height: > 1 } || GetWindowDisplayAffinity(window, out var hidden) && hidden != 0) return null;
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var sheet = CreateDIBSection(memory, new Header { Size = 40, Width = area.Width, Height = -area.Height, Planes = 1, Bits = 32 }, 0, out var bits, 0, 0);
        try
        {
            if (sheet == 0) return null;
            var old = SelectObject(memory, sheet);
            var isDone = draw(memory, screen);
            SelectObject(memory, old);
            if (!isDone) return null;
            var pixels = GC.AllocateUninitializedArray<byte>(area.Width * area.Height * 4);
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return new(area.Width, area.Height, pixels);
        }
        finally
        {
            DeleteDC(memory);
            DeleteObject(sheet);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>
    /// El borde de una ventana es medio transparente: en la imagen lleva un hilo de lo que tenía detrás, y al doblarse se vería. Se cambia por lo que hay justo dentro.
    /// </summary>
    public FullPicture Trim(int border)
    {
        if (border < 1 || Width <= border * 4 || Height <= border * 4) return this;
        var row = Width * 4;
        var colors = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(pixels.AsSpan(0, row * Height));
        for (var y = 0; y < Height; y++)
        {
            var line = colors.Slice(y * Width, Width);
            line[..border].Fill(line[border]);
            line[^border..].Fill(line[^(border + 1)]);
        }
        for (var i = 0; i < border; i++)
        {
            colors.Slice(border * Width, Width).CopyTo(colors[(i * Width)..]);
            colors.Slice((Height - 1 - border) * Width, Width).CopyTo(colors[((Height - 1 - i) * Width)..]);
        }
        return this;
    }

    /// <summary>La misma en pequeño, para su icono.</summary>
    public WindowPicture Small(int most)
    {
        var step = Math.Max(1, Math.Max(Width, Height) / (double)most);
        var (width, height) = (Math.Max(1, (int)(Width / step)), Math.Max(1, (int)(Height / step)));
        var made = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var (top, bottom) = ((int)(y * step), Math.Min(Height, Math.Max((int)(y * step) + 1, (int)((y + 1) * step))));
            for (var x = 0; x < width; x++)
            {
                var (left, right) = ((int)(x * step), Math.Min(Width, Math.Max((int)(x * step) + 1, (int)((x + 1) * step))));
                int blue = 0, green = 0, red = 0, count = (right - left) * (bottom - top);
                for (var row = top; row < bottom; row++)
                    for (var at = (row * Width + left) * 4; at < (row * Width + right) * 4; at += 4) { blue += pixels[at]; green += pixels[at + 1]; red += pixels[at + 2]; }
                var to = (y * width + x) * 4;
                (made[to], made[to + 1], made[to + 2], made[to + 3]) = ((byte)(blue / count), (byte)(green / count), (byte)(red / count), 255);
            }
        }
        return new(width, height, made);
    }

    /// <summary>Encogida para guardarla mientras la ventana está en el dock.</summary>
    public byte[] Pack()
    {
        using var packed = new MemoryStream();
        using (var press = new ZLibStream(packed, CompressionLevel.Fastest, true)) press.Write(pixels);
        return packed.ToArray();
    }

    public static FullPicture Unpack(int width, int height, byte[] packed)
    {
        var pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
        using var opened = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress);
        opened.ReadExactly(pixels);
        return new(width, height, pixels);
    }
}

/// <summary>Las imágenes de las ventanas que están en el dock, para cuando vuelvan. Pocas, encogidas y solo en la memoria.</summary>
public sealed class KeptPictures(int most = 12, int mostBytes = 48 << 20)
{
    private readonly List<(nint Window, int Width, int Height, byte[] Packed)> _kept = [];

    public int Count { get { lock (_kept) return _kept.Count; } }

    public void Keep(nint window, FullPicture picture)
    {
        var packed = picture.Pack();
        lock (_kept)
        {
            _kept.RemoveAll(k => k.Window == window);
            _kept.Add((window, picture.Width, picture.Height, packed));
            // Se van las más antiguas.
            while (_kept.Count > most || _kept.Sum(k => (long)k.Packed.Length) > mostBytes) _kept.RemoveAt(0);
        }
    }

    /// <summary>La saca: al volver, la ventana ya se enseña ella.</summary>
    public FullPicture? Take(nint window)
    {
        (nint, int Width, int Height, byte[] Packed) found;
        lock (_kept)
        {
            var at = _kept.FindIndex(k => k.Window == window);
            if (at < 0) return null;
            found = _kept[at];
            _kept.RemoveAt(at);
        }
        return FullPicture.Unpack(found.Width, found.Height, found.Packed);
    }

    public void Forget(Func<nint, bool> isGone) { lock (_kept) _kept.RemoveAll(k => isGone(k.Window)); }
}

/// <summary>
/// Dibuja la ventana doblada con la tarjeta gráfica, de una vez en cada fotograma: los lados salen lisos y nunca se ve a medias.
/// Con tiras de Windows no se podía: pocas dejan escalones, y muchas llegan a la pantalla en fotogramas distintos.
/// </summary>
public sealed unsafe class GenieCanvas : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct SwapChain { public int Width, Height, Format, Stereo, Samples, Quality, Usage, Buffers, Scaling, Effect, Alpha, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Texture { public int Width, Height, Mips, Array, Format, Samples, Quality, Usage, Bind, Access, Misc; }
    [StructLayout(LayoutKind.Sequential)] private struct Buffer { public int Size, Usage, Bind, Access, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)] private struct Sampler { public int Filter, U, V, W; public float Bias; public int Anisotropy, Compare; public float R, G, B, A, Least, Most; }
    [StructLayout(LayoutKind.Sequential)] private struct View { public float X, Y, Width, Height, Near, Far; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Numbers
    {
        public float First, Length, From, To, NarrowFrom, NarrowTo, Start, End, Slide, Bend, Opacity, Upright, Corner, Width, Height, Rest;
        public float X, Y, Z, W;
    }

    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int kind, nint software, uint flags, nint levels, int count, uint version, out nint device, out int level, out nint context);
    [DllImport("dcomp.dll")] private static extern int DCompositionCreateDevice(nint device, in Guid id, out nint made);
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)] private static extern int D3DCompile(byte* code, nint size, string? name, nint defines, nint include, string entry, string target, uint flags, uint effects, out nint made, out nint errors);

    private const string Code = """
        cbuffer Numbers : register(b0) {
            float first, length_, from, to, narrowFrom, narrowTo, start, end;
            float slide, bend, opacity, upright, corner, width, height, rest;
            float2 origin, none;
        };
        Texture2D picture : register(t0);
        SamplerState smooth_ : register(s0);

        float4 Corners(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }

        float4 Paint(float4 at : SV_Position) : SV_Target {
            float2 p = at.xy + origin;
            float along = upright > 0.5 ? p.x : p.y, across = upright > 0.5 ? p.y : p.x;
            float forward = end > start ? 1 : -1;
            float part = (along - first - slide) / length_;
            float near = saturate(abs(along - start) / max(1, abs(end - start)));
            float narrow = (0.5 - 0.5 * cos(3.14159265 * near)) * bend;
            float a = lerp(from, narrowFrom, narrow), b = lerp(to, narrowTo, narrow);
            float2 uv = float2((across - a) / max(1, b - a), part);
            if (upright > 0.5) uv = uv.yx;
            float4 color = picture.Sample(smooth_, uv);
            float cover = saturate(across - a + 0.5) * saturate(b - across + 0.5) * saturate(part * length_ + 0.5) * saturate((1 - part) * length_ + 0.5) * saturate((end - along) * forward + 0.5);
            // Las esquinas redondeadas de la ventana: en la imagen, por fuera de ellas se ve lo de detrás.
            float2 size = float2(width, height);
            float2 q = abs((uv - 0.5) * size) - size * 0.5 + corner;
            cover *= corner > 0 ? saturate(0.5 - (length(max(q, 0)) - corner)) : 1;
            return float4(color.rgb, 1) * cover * opacity;
        }
        """;

    private static nint Slot(nint on, int place) => (*(nint**)on)[place];
    private static void Free(ref nint on) { if (on != 0) Marshal.Release(on); on = 0; }
    private static void Check(int result, string what) { if (result < 0) throw new Win32Exception(result, $"{what}: 0x{result:X8}"); }

    private static readonly Guid DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), DxgiFactory = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0"), Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), Composition = new("c37ea93a-e7aa-450d-b16f-9746cb0407f3");

    /// <summary>La tarjeta gráfica, ya preparada. Se comparte entre una ventana y la siguiente, y se suelta al rato de no usarla.</summary>
    private sealed class Press : IDisposable
    {
        public nint Device, Context, Dxgi, Factory, Screen, Corners, Paint, Numbers, Sampler;

        public Press()
        {
            const int hardware = 1, warp = 5;
            const uint colors = 0x20;
            try
            {
                if (D3D11CreateDevice(0, hardware, 0, colors, 0, 0, 7, out Device, out _, out Context) < 0) Check(D3D11CreateDevice(0, warp, 0, colors, 0, 0, 7, out Device, out _, out Context), "Tarjeta gráfica");
                Check(Marshal.QueryInterface(Device, DxgiDevice, out Dxgi), "DXGI");
                // Sin pedir preferencia en la tarjeta gráfica: la comparte con Windows, los vídeos y el fondo animado, y ninguno tiene que esperar por esto.
                nint adapter, factory;
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(Dxgi, 7))(Dxgi, &adapter), "Adaptador");
                var wanted = DxgiFactory;
                var result = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(adapter, 6))(adapter, &wanted, &factory);
                Marshal.Release(adapter);
                Check(result, "Fábrica");
                Factory = factory;
                Check(DCompositionCreateDevice(Dxgi, Composition, out Screen), "Composición");
                Corners = Shader("Corners", "vs_4_0", 12);
                Paint = Shader("Paint", "ps_4_0", 15);
                nint made;
                var numbers = new Buffer { Size = sizeof(Numbers), Bind = 4 };
                Check(((delegate* unmanaged[Stdcall]<nint, Buffer*, nint, nint*, int>)Slot(Device, 3))(Device, &numbers, 0, &made), "Números");
                Numbers = made;
                // Al estrecharse, muchos puntos de la ventana caen en uno: sin esto brillaría.
                var sampler = new Sampler { Filter = 0x55, U = 3, V = 3, W = 3, Anisotropy = 8, Compare = 1, Most = float.MaxValue };
                Check(((delegate* unmanaged[Stdcall]<nint, Sampler*, nint*, int>)Slot(Device, 23))(Device, &sampler, &made), "Muestreo");
                Sampler = made;
            }
            catch { Dispose(); throw; }
        }

        private nint Shader(string entry, string target, int slot)
        {
            var code = Encoding.ASCII.GetBytes(Code);
            nint blob, errors;
            fixed (byte* at = code)
            {
                var result = D3DCompile(at, code.Length, null, 0, 0, entry, target, 0, 0, out blob, out errors);
                if (result < 0)
                {
                    var why = errors == 0 ? "" : Marshal.PtrToStringAnsi(((delegate* unmanaged[Stdcall]<nint, nint>)Slot(errors, 3))(errors));
                    Free(ref errors);
                    throw new Win32Exception(result, $"{entry}: {why}");
                }
            }
            Free(ref errors);
            nint made;
            var done = ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, nint*, int>)Slot(Device, slot))(Device, ((delegate* unmanaged[Stdcall]<nint, nint>)Slot(blob, 3))(blob), ((delegate* unmanaged[Stdcall]<nint, nint>)Slot(blob, 4))(blob), 0, &made);
            Free(ref blob);
            Check(done, entry);
            return made;
        }

        public void Dispose()
        {
            foreach (var each in new[] { Sampler, Numbers, Paint, Corners, Screen, Factory, Dxgi, Context, Device }) if (each != 0) Marshal.Release(each);
            (Sampler, Numbers, Paint, Corners, Screen, Factory, Dxgi, Context, Device) = (0, 0, 0, 0, 0, 0, 0, 0, 0);
        }
    }

    private static readonly Lock Turn = new();
    private static Press? _press;
    private static int _users;
    private static Timer? _rest;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(45);

    private static int _fails;
    /// <summary>Por qué ha fallado la última vez, si ha fallado.</summary>
    public static string? Trouble { get; private set; }

    // La tarjeta gráfica puede haberse reiniciado: se vuelve a probar de cero, pero no para siempre.
    private static void Fail(string why)
    {
        (_fails, Trouble) = (_fails + 1, why);
        lock (Turn) _isBroken = true;
    }

    private static bool _isBroken;

    private static Press Hold()
    {
        lock (Turn)
        {
            if (_isBroken && _users == 0) { _press?.Dispose(); (_press, _isBroken) = (null, false); }
            _press ??= new();
            _users++;
            return _press;
        }
    }

    private const int Few = 64;

    /// <summary>La primera vez cuesta un momento: así ya está hecho cuando se minimiza algo.</summary>
    public static void Warm()
    {
        try
        {
            using var canvas = new GenieCanvas(new(Few, Few, new byte[Few * Few * 4]));
            canvas.Rehearse();
        }
        catch (Exception e) when (e is Win32Exception or DllNotFoundException or EntryPointNotFoundException) { Fail(e.Message); }
    }

    private static void Leave()
    {
        lock (Turn)
        {
            _users--;
            if (_isBroken && _users == 0) { _press?.Dispose(); (_press, _isBroken) = (null, false); return; }
            _rest ??= new(_ => { lock (Turn) if (_users == 0) { _press?.Dispose(); _press = null; } });
            _rest.Change(Patience, Timeout.InfiniteTimeSpan);
        }
    }

    private readonly Press _own;
    private nint _picture, _seen, _chain, _target, _place, _visual;
    private readonly int _width, _height;
    private ScreenRect _all;
    private bool _isGone, _isLost;

    private GenieCanvas(FullPicture picture)
    {
        (_width, _height) = (picture.Width, picture.Height);
        _own = Hold();
        try
        {
            const int bgra = 87, shows = 8, paints = 0x20, makesMips = 1;
            var texture = new Texture { Width = _width, Height = _height, Array = 1, Format = bgra, Samples = 1, Bind = shows | paints, Misc = makesMips };
            nint made;
            Check(((delegate* unmanaged[Stdcall]<nint, Texture*, nint, nint*, int>)Slot(_own.Device, 5))(_own.Device, &texture, 0, &made), "Imagen");
            _picture = made;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(_own.Device, 7))(_own.Device, _picture, 0, &made), "Vista");
            _seen = made;
            lock (_own)
            {
                fixed (byte* pixels = picture.Pixels) ((delegate* unmanaged[Stdcall]<nint, nint, int, nint, byte*, int, int, void>)Slot(_own.Context, 48))(_own.Context, _picture, 0, 0, pixels, _width * 4, 0);
                ((delegate* unmanaged[Stdcall]<nint, nint, void>)Slot(_own.Context, 54))(_own.Context, _seen);
            }
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Lleva la imagen a la tarjeta gráfica. null si este equipo no puede; entonces se dice por qué en <see cref="Trouble"/>.</summary>
    public static GenieCanvas? Of(FullPicture picture)
    {
        const int most = 3;
        if (_fails >= most) return null;
        try { return new(picture); }
        catch (Exception e) when (e is Win32Exception or DllNotFoundException or EntryPointNotFoundException) { Fail(e.Message); return null; }
    }

    /// <summary>La pone en una ventana transparente que ocupa ese sitio.</summary>
    public bool Attach(nint window, ScreenRect all)
    {
        const int bgra = 87, target = 0x20, inTurn = 3, premultiplied = 1;
        _all = all;
        try
        {
            var chain = new SwapChain { Width = all.Width, Height = all.Height, Format = bgra, Samples = 1, Usage = target, Buffers = 3, Effect = inTurn, Alpha = premultiplied };
            nint made;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, SwapChain*, nint, nint*, int>)Slot(_own.Factory, 24))(_own.Factory, _own.Device, &chain, 0, &made), "Lienzo");
            _chain = made;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)Slot(_own.Screen, 6))(_own.Screen, window, 1, &made), "Sitio");
            _place = made;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_own.Screen, 7))(_own.Screen, &made), "Capa");
            _visual = made;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_visual, 15))(_visual, _chain), "Contenido");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_place, 3))(_place, _visual), "Raíz");
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(_own.Screen, 3))(_own.Screen), "Puesta");
            return true;
        }
        catch (Win32Exception e) { Fail(e.Message); return false; }
    }

    /// <summary>Un fotograma entero. Si la tarjeta gráfica se ha reiniciado a mitad ya no se insiste: la siguiente ventana empieza con ella de cero.</summary>
    public bool Draw(GenieCurve curve, double corner)
    {
        if (_isLost) return false;
        if (Present(curve, corner)) return true;
        _isLost = true;
        Fail("la tarjeta gráfica ha dejado de responder");
        return false;
    }

    private bool Present(GenieCurve curve, double corner)
    {
        var numbers = new Numbers
        {
            First = (float)curve.First, Length = (float)curve.Length, From = curve.From, To = curve.To, NarrowFrom = curve.NarrowFrom, NarrowTo = curve.NarrowTo, Start = (float)curve.Start, End = (float)curve.End,
            Slide = (float)curve.Slide, Bend = (float)curve.Bend, Opacity = 1, Upright = curve.IsUpright ? 1 : 0, Corner = (float)corner, Width = _width, Height = _height, X = _all.Left, Y = _all.Top,
        };
        lock (_own)
        {
            nint sheet;
            var kind = Texture2D;
            // Con este modo de presentar, el que toca es siempre el primero.
            if (((delegate* unmanaged[Stdcall]<nint, int, Guid*, nint*, int>)Slot(_chain, 9))(_chain, 0, &kind, &sheet) < 0) return false;
            if (!Paint(sheet, numbers)) return false;
            return ((delegate* unmanaged[Stdcall]<nint, int, int, int>)Slot(_chain, 8))(_chain, 0, 0) >= 0;
        }
    }

    // La tarjeta gráfica termina de preparar el dibujo la primera vez que lo hace: que sea en una imagen que no se ve.
    private void Rehearse()
    {
        const int bgra = 87, paints = 0x20;
        _all = new() { Right = Few, Bottom = Few };
        var texture = new Texture { Width = Few, Height = Few, Mips = 1, Array = 1, Format = bgra, Samples = 1, Bind = paints };
        lock (_own)
        {
            nint made;
            Check(((delegate* unmanaged[Stdcall]<nint, Texture*, nint, nint*, int>)Slot(_own.Device, 5))(_own.Device, &texture, 0, &made), "Ensayo");
            Paint(made, new() { Length = Few, To = Few, NarrowTo = Few, End = Few, Opacity = 1, Corner = 8, Width = Few, Height = Few });
        }
    }

    // Suelta la hoja al terminar.
    private bool Paint(nint sheet, Numbers numbers)
    {
        var context = _own.Context;
        nint made;
        var result = ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(_own.Device, 9))(_own.Device, sheet, 0, &made);
        Marshal.Release(sheet);
        if (result < 0) return false;
        _target = made;
        ((delegate* unmanaged[Stdcall]<nint, nint, int, nint, void*, int, int, void>)Slot(context, 48))(context, _own.Numbers, 0, 0, &numbers, 0, 0);
        var nothing = stackalloc float[4];
        ((delegate* unmanaged[Stdcall]<nint, nint, float*, void>)Slot(context, 50))(context, _target, nothing);
        var view = new View { Width = _all.Width, Height = _all.Height, Far = 1 };
        var (target, own, seen, sampler) = (_target, _own.Numbers, _seen, _own.Sampler);
        ((delegate* unmanaged[Stdcall]<nint, int, nint*, nint, void>)Slot(context, 33))(context, 1, &target, 0);
        ((delegate* unmanaged[Stdcall]<nint, int, View*, void>)Slot(context, 44))(context, 1, &view);
        ((delegate* unmanaged[Stdcall]<nint, int, void>)Slot(context, 24))(context, 4);
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, int, void>)Slot(context, 11))(context, _own.Corners, 0, 0);
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, int, void>)Slot(context, 9))(context, _own.Paint, 0, 0);
        ((delegate* unmanaged[Stdcall]<nint, int, int, nint*, void>)Slot(context, 16))(context, 0, 1, &own);
        ((delegate* unmanaged[Stdcall]<nint, int, int, nint*, void>)Slot(context, 8))(context, 0, 1, &seen);
        ((delegate* unmanaged[Stdcall]<nint, int, int, nint*, void>)Slot(context, 10))(context, 0, 1, &sampler);
        ((delegate* unmanaged[Stdcall]<nint, int, int, void>)Slot(context, 13))(context, 3, 0);
        Free(ref _target);
        return true;
    }

    public void Dispose()
    {
        if (_isGone) return;
        _isGone = true;
        lock (_own)
        {
            Free(ref _visual);
            Free(ref _place);
            Free(ref _chain);
            Free(ref _seen);
            Free(ref _picture);
            // Hasta que no se vacía, la tarjeta gráfica se queda con la memoria.
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_own.Context, 110))(_own.Context);
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_own.Context, 111))(_own.Context);
        }
        Leave();
    }
}
