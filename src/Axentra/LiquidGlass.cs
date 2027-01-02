using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using Avalonia.Threading;
using Axentra.Core;
using SkiaSharp;

namespace Axentra;

/// <summary>Lo que se ve a través del cristal: una imagen reducida y la zona de la pantalla que ocupa.</summary>
public sealed record Backdrop(SKImage Image, PixelRect Area)
{
    private static (string Path, DateTime Written, string Style, PixelRect Screen, nint Live)? _read;
    // Pantallas donde pinta el fondo otro programa, con la claridad de arriba y de abajo.
    private static Dictionary<PixelRect, (double? Top, double? Bottom)> _live = [];

    /// <summary>El fondo de esa pantalla lo pinta otro programa, casi siempre animado: solo sirve dejar que se vea.</summary>
    public static bool IsLiveOn(PixelRect screen) => _live.ContainsKey(screen);

    // Una foto desenfocada del fondo animado de cada pantalla, para la barra: es el cristal esmerilado de siempre, sin seguir lo que se mueve.
    // Dejar ver el de verdad no sirve ahí: con una ventana maximizada Windows no repinta esa franja entera, y quedaba media barra con el fondo de antes.
    private static Dictionary<PixelRect, (Backdrop? Photo, nint Window, DateTime Taken)> _frosts = [];
    /// <summary>La foto de esa pantalla, si su fondo animado se deja leer.</summary>
    public static Backdrop? FrostOn(PixelRect screen) => _frosts.GetValueOrDefault(screen).Photo;

    private static bool _checking;

    private static GlassKind _kind = GlassKind.Frosted;
    /// <summary>El cristal de la barra: cada uno desenfoca a su manera, así que al cambiarlo se vuelve a leer el fondo.</summary>
    public static GlassKind Kind
    {
        get => _kind;
        set
        {
            if (value == _kind) return;
            // Las fotos de antes siguen a la vista hasta que estén las nuevas.
            (_kind, _read, _frosts) = (value, null, _frosts.ToDictionary(f => f.Key, f => (f.Value.Photo, (nint)0, default(DateTime))));
        }
    }

    /// <summary>El fondo con el desenfoque de la barra, si no es el de todos los cristales.</summary>
    public static Backdrop? Fine { get; private set; }

    private static async Task CheckLiveAsync()
    {
        if (_checking) return;
        _checking = true;
        var isOld = false;
        try
        {
            var (before, frosts, kind) = (_live, _frosts, Kind);
            var (now, photos) = await Task.Run(() => ReadLive(before, frosts));
            isOld = kind != Kind; // se ha cambiado de cristal mientras tanto: esas fotos son del de antes
            if (isOld) (photos, frosts) = (null, _frosts);
            if (now is null && photos is null) return;
            (_live, _frosts) = (now ?? before, photos ?? frosts);
            Changed?.Invoke();
        }
        finally { _checking = false; }
        if (isOld) await CheckLiveAsync();
    }

    // Null en lo que no ha cambiado.
    private static (Dictionary<PixelRect, (double? Top, double? Bottom)>?, Dictionary<PixelRect, (Backdrop?, nint, DateTime)>?) ReadLive(Dictionary<PixelRect, (double? Top, double? Bottom)> before, Dictionary<PixelRect, (Backdrop? Photo, nint Window, DateTime Taken)> frosts)
    {
        const int top = 60, tall = 24; // debajo de la barra, y a los lados del dock
        var windows = Core.Monitor.All().Select(m => m.Area).Select(a => (Area: a, Window: LiveWallpaper.On(a))).Where(s => s.Window != 0).ToDictionary(s => new PixelRect(s.Area.Left, s.Area.Top, s.Area.Width, s.Area.Height));
        var now = windows.ToDictionary(s => s.Key, s =>
        {
            var (a, old) = (s.Value.Area, before.GetValueOrDefault(s.Key));
            return (LiveWallpaper.Light(a with { Top = a.Top + top, Bottom = a.Top + top + tall }) ?? old.Top, LiveWallpaper.Light(a with { Top = a.Bottom - 2 * tall, Bottom = a.Bottom - tall }) ?? old.Bottom);
        });
        // Un fondo animado cambia siempre un poco: solo se repinta si cambia de verdad.
        static bool Differs(double? a, double? b) => a is null != b is null || Math.Abs((a ?? 0) - (b ?? 0)) > 0.12;
        bool HasChanged(PixelRect screen) => !before.TryGetValue(screen, out var old) || Differs(old.Top, now[screen].Item1) || Differs(old.Bottom, now[screen].Item2);
        var time = DateTime.UtcNow;
        // Fotografiar una pantalla entera cuesta: al cambiar de programa, y si no muy de vez en cuando.
        var old = windows.Keys.Where(s => !frosts.TryGetValue(s, out var last) || last.Window != windows[s].Window || time - last.Taken > (last.Photo is null || HasChanged(s) ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(10))).ToList();
        var isSame = now.Count == before.Count && !now.Keys.Any(HasChanged);
        if (old.Count == 0 && frosts.Count == windows.Count) return (isSame ? null : now, null);
        return (now, windows.ToDictionary(s => s.Key, s => old.Contains(s.Key) ? (Photo(s.Value.Window, s.Key) ?? frosts.GetValueOrDefault(s.Key).Photo, s.Value.Window, time) : frosts[s.Key]));
    }

    private static Backdrop? Photo(nint window, PixelRect screen)
    {
        var photo = Take(window, screen, out var how);
        // Una línea por programa y pantalla, no una por foto.
        if (_told.Add($"{window} {screen} {how}")) Services.Log.Write($"Fondo animado en {screen.Width}x{screen.Height}: {how}");
        return photo;
    }

    private static readonly HashSet<string> _told = [];

    private static Backdrop? Take(nint window, PixelRect screen, out string how)
    {
        const int bar = 64, strip = 60;
        var (smaller, blur) = (Kind.Smaller, Kind.Blur);
        using var shot = HasDetail(Shot(window, screen));
        how = "la barra usa su foto";
        if (shot is not null) return Place(shot, "2", screen, smaller, blur);
        how = "no se deja leer; la barra lo enseña sin desenfocar";
        // Muchos entregan su foto en negro: sirve la franja que se ve justo encima de la barra, si no la tapa nada.
        var above = new PixelRect(screen.X, screen.Bottom - bar - strip, screen.Width, strip);
        if (!LiveWallpaper.IsInSight(new() { Left = above.X, Top = above.Y, Right = above.Right, Bottom = above.Bottom }) || Capture(above, smaller, blur) is not { } seen) return null;
        how = "no se deja leer; la barra usa la franja de encima";
        return seen with { Area = new(screen.X, screen.Bottom - bar, screen.Width, bar) };
    }

    /// <summary>El fondo de escritorio tal como lo coloca Windows. Null hasta que se lee por primera vez.</summary>
    public static Backdrop? Wallpaper { get; private set; }
    /// <summary>El mismo fondo muy desenfocado, para ocupar la pantalla entera.</summary>
    public static Backdrop? Mist { get; private set; }
    public static event Action? Changed;

    /// <summary>Repinta los cristales, por ejemplo al encender o apagar el estilo.</summary>
    public static void Repaint() => Changed?.Invoke();

    /// <summary>Vuelve a leer el fondo solo si ha cambiado.</summary>
    public static async Task CheckAsync(PixelRect screen, bool seesThrough = false)
    {
        if (!Glass.IsLiquid) return;
        if (seesThrough) await CheckLiveAsync();
        var live = await Task.Run(() => LiveWallpaper.On(new() { Left = screen.X, Top = screen.Y, Right = screen.Right, Bottom = screen.Bottom }));
        var path = Desktop.Wallpaper;
        var style = $"{Services.Registry.Get(Hive.User, @"Control Panel\Desktop", "WallpaperStyle")}/{ScreenPicture.DesktopColor:X}";
        var now = (path, File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default, style, screen, live);
        if (now == _read) return;
        _read = now;
        var (empty, kind) = (false, Kind);
        try
        {
            var read = await Task.Run(() =>
            {
                // Muchos fondos animados entregan su foto en negro: entonces sirve lo que se ve en la pantalla, y si no, la imagen de Windows.
                var shot = live == 0 ? null : HasDetail(Shot(live, screen)) ?? HasDetail(Seen(screen));
                empty = live != 0 && shot is null;
                using var picture = shot ?? (File.Exists(path) ? SKImage.FromEncodedData(path) : null);
                var fit = shot is not null ? "2" : style; // la foto ya viene colocada
                return (Place(picture, fit, screen, 3, 3f), Place(picture, fit, screen, 8, 9f), (kind.Smaller, kind.Blur) == (GlassKind.Frosted.Smaller, GlassKind.Frosted.Blur) ? null : Place(picture, fit, screen, kind.Smaller, kind.Blur));
            });
            if (kind != Kind) { _read = null; return; } // se ha cambiado de cristal mientras tanto
            (Wallpaper, Mist, Fine) = read;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Services.Log.Write($"Error al leer el fondo de escritorio: {e.Message}"); return; }
        // Al encender el PC el fondo animado puede no haber pintado nada todavía: se vuelve a mirar unas veces.
        _tries = empty ? _tries + 1 : 0;
        if (empty && _tries < 10) _read = default;
        Changed?.Invoke();
    }

    private static int _tries;
    private static ((string, DateTime, nint) Of, Bitmap Picture)? _preview;

    /// <summary>El fondo de escritorio en pequeño y sin desenfocar, para los dibujos de muestra. Si no se puede leer, uno de los de Axentra.</summary>
    public static async Task<Bitmap> PreviewAsync()
    {
        const int width = 960, height = 540;
        var (wide, tall) = Desktop.ScreenSize;
        var path = Desktop.Wallpaper;
        var (live, written) = await Task.Run(() => (LiveWallpaper.On(new() { Left = 0, Top = 0, Right = wide, Bottom = tall }), File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default));
        if (_preview is { } last && last.Of == (path, written, live)) return last.Picture;
        Bitmap? picture = null;
        try
        {
            picture = await Task.Run(() =>
            {
                using var full = (live == 0 ? null : HasDetail(Shot(live, new(0, 0, wide, tall)))) ?? (File.Exists(path) ? SKImage.FromEncodedData(path) : null);
                if (full is null) return null;
                var scale = Math.Max((float)width / full.Width, (float)height / full.Height);
                using var small = SKSurface.Create(new SKImageInfo(width, height));
                small.Canvas.DrawImage(full, SKRect.Create((width - full.Width * scale) / 2, (height - full.Height * scale) / 2, full.Width * scale, full.Height * scale), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                using var drawn = small.Snapshot();
                using var data = drawn.Encode(SKEncodedImageFormat.Jpeg, 92);
                return new Bitmap(data.AsStream());
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Services.Log.Write($"Error al leer el fondo para la muestra: {e.Message}"); }
        picture ??= Dock.Artwork.Wallpaper(Dock.Artwork.Scenes[0], width, height);
        _preview = ((path, written, live), picture);
        return picture;
    }

    /// <summary>Ventana que no debe salir en la foto de la pantalla, porque es la que lleva el cristal.</summary>
    public static nint Own { get; set; }

    private static SKImage? Seen(PixelRect screen)
    {
        const int part = 4, frame = 60;
        if (Own != 0 && OpenWindows.HideFromCapture(Own, true)) Thread.Sleep(frame); // Windows lo aplica al dibujar otra vez
        try
        {
            var info = new SKImageInfo(Math.Max(1, screen.Width / part), Math.Max(1, screen.Height / part), SKColorType.Bgra8888, SKAlphaType.Opaque);
            return ScreenPicture.Read(new() { Left = screen.X, Top = screen.Y, Right = screen.Right, Bottom = screen.Bottom }, info.Width, info.Height) is { } pixels ? SKImage.FromPixelCopy(info, pixels) : null;
        }
        finally { if (Own != 0) OpenWindows.HideFromCapture(Own, false); }
    }

    /// <summary>La misma imagen, o null si es toda de un color.</summary>
    public static SKImage? HasDetail(SKImage? image)
    {
        if (image is null) return null;
        const int side = 24;
        using var small = SKSurface.Create(new SKImageInfo(side, side, SKColorType.Bgra8888, SKAlphaType.Opaque));
        small.Canvas.DrawImage(image, SKRect.Create(side, side), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var pixels = SKBitmap.FromImage(small.Snapshot());
        var lights = Enumerable.Range(0, side * side).Select(i => pixels.GetPixel(i % side, i / side)).Select(c => 0.3 * c.Red + 0.59 * c.Green + 0.11 * c.Blue).ToList();
        if (lights.Max() - lights.Min() > 12) return image;
        image.Dispose();
        return null;
    }

    /// <summary>Una foto del fondo animado, o null si el programa la entrega en negro.</summary>
    public static SKImage? Photograph(nint window, PixelRect screen) => HasDetail(Shot(window, screen));

    // Una foto del fondo animado, para lo que va muy desenfocado. Una sola ventana puede llenar varias pantallas.
    private static SKImage? Shot(nint window, PixelRect screen)
    {
        // Todo lo que se hace con ella va más pequeño: a la mitad ocupa la cuarta parte.
        const int smaller = 2;
        return ScreenPicture.ReadWindow(window, new() { Left = screen.X, Top = screen.Y, Right = screen.Right, Bottom = screen.Bottom }, smaller) is { } shot
            ? SKImage.FromPixelCopy(new SKImageInfo(shot.Width, shot.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), shot.Pixels) : null;
    }

    private static Backdrop Place(SKImage? picture, string style, PixelRect screen, int smaller, float blur)
    {
        var (width, height) = (Math.Max(1, screen.Width / smaller), Math.Max(1, screen.Height / smaller));
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(new SKColor(0xFF000000 | ScreenPicture.DesktopColor));
        if (picture is not null)
        {
            var (x, y) = ((float)width / picture.Width, (float)height / picture.Height);
            (x, y) = style.Split('/')[0] switch
            {
                "2" => (x, y),
                "6" => (Math.Min(x, y), Math.Min(x, y)),
                "0" => (1f / smaller, 1f / smaller),
                _ => (Math.Max(x, y), Math.Max(x, y)),
            };
            var (w, h) = (picture.Width * x, picture.Height * y);
            surface.Canvas.DrawImage(picture, SKRect.Create((width - w) / 2, (height - h) / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        using var sharp = surface.Snapshot();
        return new(Soften(sharp, blur), screen);
    }

    /// <summary>Lo mismo, más desenfocado.</summary>
    public Backdrop Softer(int smaller, float blur) => Place(Image, "2", Area, smaller, blur);

    /// <summary>El fondo colocado en otra pantalla. Va tan desenfocado que no se nota si tiene otras proporciones.</summary>
    public Backdrop On(PixelRect screen) => screen == Area ? this : this with { Area = screen };

    /// <summary>Claridad media de toda la imagen, de 0 a 1.</summary>
    public double Light { get; } = LightOf(Image, new(0, 0, Image.Width, Image.Height));

    /// <summary>Claridad media de una zona de la pantalla, de 0 a 1.</summary>
    public double LightAt(PixelRect zone)
    {
        int Clamp(double value, int most) => Math.Clamp((int)value, 0, most);
        var (x, y) = ((double)Image.Width / Area.Width, (double)Image.Height / Area.Height);
        var (left, right) = (Clamp((zone.X - Area.X) * x, Image.Width - 1), Clamp((zone.Right - Area.X) * x, Image.Width));
        var (top, bottom) = (Clamp((zone.Y - Area.Y) * y, Image.Height - 1), Clamp((zone.Bottom - Area.Y) * y, Image.Height));
        return LightOf(Image, new(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top)));
    }

    private static double LightOf(SKImage image, PixelRect zone)
    {
        using var pixels = SKBitmap.FromImage(image);
        double sum = 0;
        var count = 0;
        for (var row = zone.Y; row < zone.Bottom; row += 2)
            for (var column = zone.X; column < zone.Right; column += 2, count++)
            {
                var color = pixels.GetPixel(column, row);
                sum += (0.3 * color.Red + 0.59 * color.Green + 0.11 * color.Blue) / 255;
            }
        return sum / count;
    }

    /// <summary>Letras claras u oscuras según el fondo que quede detrás, como en el Mac. Sin cristal, las del tema.</summary>
    public static ThemeVariant VariantFor(PixelRect zone, PixelRect screen)
    {
        if (!Glass.IsLiquid || Mist is null) return ThemeVariant.Default;
        if (GlassReflection.IsDarkOn(screen, zone.Y < screen.Center.Y) is { } isDark) return isDark ? ThemeVariant.Dark : ThemeVariant.Light;
        if (zone.Y > screen.Center.Y && FrostOn(screen) is { } photo) return photo.LightAt(zone) < 0.55 ? ThemeVariant.Dark : ThemeVariant.Light;
        var seen = _live.TryGetValue(screen, out var light) ? zone.Y < screen.Center.Y ? light.Top : light.Bottom : null;
        return (seen ?? Mist.On(screen).LightAt(zone)) < 0.55 ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    /// <summary>Lo que hay ahora mismo en un trozo de la pantalla.</summary>
    public static Backdrop? Capture(PixelRect area, int smaller = 3, float blur = 4f)
    {
        if (!Glass.IsLiquid) return null;
        var info = new SKImageInfo(Math.Max(1, area.Width / smaller), Math.Max(1, area.Height / smaller), SKColorType.Bgra8888, SKAlphaType.Opaque);
        if (ScreenPicture.Read(new() { Left = area.X, Top = area.Y, Right = area.Right, Bottom = area.Bottom }, info.Width, info.Height) is not { } pixels) return null;
        using var sharp = SKImage.FromPixelCopy(info, pixels);
        return new(Soften(sharp, blur), area);
    }

    internal static SKImage Soften(SKImage sharp, float blur)
    {
        using var surface = SKSurface.Create(new SKImageInfo(sharp.Width, sharp.Height));
        using var filter = SKImageFilter.CreateBlur(blur, blur, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { ImageFilter = filter };
        surface.Canvas.DrawImage(sharp, 0, 0, paint);
        return surface.Snapshot();
    }
}

/// <summary>
/// Cristal líquido: dobla la imagen de detrás junto a los bordes, como una lente, y le pone un brillo que sigue la forma.
/// Sin imagen, o con el estilo cristal apagado, pinta un color liso.
/// </summary>
public sealed class LiquidGlass : Control
{
    public static readonly StyledProperty<double> RadiusProperty = AvaloniaProperty.Register<LiquidGlass, double>(nameof(Radius), 20);
    public static readonly StyledProperty<double> RimProperty = AvaloniaProperty.Register<LiquidGlass, double>(nameof(Rim), 1);
    public static readonly StyledProperty<double> StrengthProperty = AvaloniaProperty.Register<LiquidGlass, double>(nameof(Strength), 0.3);
    public static readonly StyledProperty<Color> TintProperty = AvaloniaProperty.Register<LiquidGlass, Color>(nameof(Tint));
    public static readonly StyledProperty<IBrush?> PlainProperty = AvaloniaProperty.Register<LiquidGlass, IBrush?>(nameof(Plain));
    public static readonly StyledProperty<Backdrop?> BehindProperty = AvaloniaProperty.Register<LiquidGlass, Backdrop?>(nameof(Behind));

    public static readonly StyledProperty<GlassLook> LookProperty = AvaloniaProperty.Register<LiquidGlass, GlassLook>(nameof(Look));
    public static readonly StyledProperty<SKImage?> SampleProperty = AvaloniaProperty.Register<LiquidGlass, SKImage?>(nameof(Sample));

    static LiquidGlass() => AffectsRender<LiquidGlass>(RadiusProperty, RimProperty, StrengthProperty, TintProperty, PlainProperty, BehindProperty, LookProperty, SampleProperty);

    public double Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    /// <summary>Brillo y curva del borde; 0 para superficies que llegan al filo de la pantalla.</summary>
    public double Rim { get => GetValue(RimProperty); set => SetValue(RimProperty, value); }
    /// <summary>Cuánto tapa el tinte lo de detrás, de 0 a 1.</summary>
    public double Strength { get => GetValue(StrengthProperty); set => SetValue(StrengthProperty, value); }
    public Color Tint { get => GetValue(TintProperty); set => SetValue(TintProperty, value); }
    public IBrush? Plain { get => GetValue(PlainProperty); set => SetValue(PlainProperty, value); }
    public Backdrop? Behind { get => GetValue(BehindProperty); set => SetValue(BehindProperty, value); }

    /// <summary>Sigue al fondo de escritorio aunque cambie.</summary>
    public bool FollowsWallpaper { get; set; }
    /// <summary>Con un fondo animado no lo copia: deja ver el de verdad, sin gastar nada en seguirlo.</summary>
    public bool SeesThrough { get; set; }
    /// <summary>Tinte cuando detrás está el desenfoque de Windows, que enseña lo que hay de verdad.</summary>
    public double RealStrength { get; set; }
    // Un fondo claro detrás del tema oscuro molesta más que al revés.
    private double RealTinted => RealStrength + (Tint.R < 128 ? 0.1 : 0);
    // Con una ventana blanca detrás, un tinte casi blanco borraría las tarjetas.
    private Color RealBase => Tint.R < 128 ? Tint : Color.FromRgb((byte)(Tint.R * 0.92), (byte)(Tint.G * 0.93), (byte)(Tint.B * 0.95));
    /// <summary>Lo que se vería con todo negro detrás.</summary>
    public Color RealTint { get { byte On(byte c) => (byte)Math.Round(c * (RealTinted + Lens.Veil)); return Color.FromRgb(On(RealBase.R), On(RealBase.G), On(RealBase.B)); } }
    /// <summary>Una franja de lado a lado: el borde de cristal es solo el de arriba, y la luz le cae de arriba abajo.</summary>
    public bool IsStrip { get; set; }
    /// <summary>Lleva el desenfoque elegido para el dock, en vez del de todos los cristales.</summary>
    public bool HasOwnBlur { get; set; }
    /// <summary>Con un fondo animado enseña su foto desenfocada, en vez de dejarlo ver.</summary>
    public bool Frosts { get; set; }
    /// <summary>Con una ventana que llega hasta él toma sus colores, en vez de los del escritorio.</summary>
    public bool Reflects { get; set; }
    /// <summary>El cristal de una franja.</summary>
    public GlassLook Look { get => GetValue(LookProperty); set => SetValue(LookProperty, value); }
    /// <summary>Para las muestras: lo que hay detrás, del tamaño de este cristal, esté donde esté en la pantalla.</summary>
    public SKImage? Sample { get => GetValue(SampleProperty); set => SetValue(SampleProperty, value); }
    /// <summary>Qué es, para llevar el material elegido.</summary>
    public Surface Surface { get; set; }
    /// <summary>Usa la versión muy desenfocada del fondo.</summary>
    public bool IsMisty { get; set; }
    /// <summary>Acerca lo de detrás al color del tema, para que siempre se lea.</summary>
    public bool Adapts { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!FollowsWallpaper) return;
        Backdrop.Changed += Follow;
        if (Reflects) GlassReflection.Changed += InvalidateVisual;
        Follow();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Backdrop.Changed -= Follow;
        GlassReflection.Changed -= InvalidateVisual;
        base.OnDetachedFromVisualTree(e);
    }

    private void Follow() => Dispatcher.UIThread.Post(() =>
    {
        Behind = IsMisty ? Backdrop.Mist : Backdrop.Wallpaper;
        InvalidateVisual();
    });

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        if (area.Width < 1 || area.Height < 1) return;
        var top = TopLevel.GetTopLevel(this);
        if (Sample is { } sample)
        {
            if (top is null || Lens.Effect is null) return;
            var at = this.PointToScreen(default);
            var there = new Backdrop(sample, new(at, PixelSize.FromSize(area.Size, top.RenderScaling)));
            context.Custom(new Lens(area, at, top.RenderScaling, there, (float)Radius, (float)Rim, (float)Strength, Tint, false, MostFor(false), IsStrip, Look));
            return;
        }
        var material = Materials.For(Surface);
        var isReal = SeesThrough && IsReal(top);
        if (material is { IsSolid: true } || Surface == Surface.Window && Materials.Panels is { IsSolid: true } || (isReal ? Lens.Empty : Behind) is not { } behind || !Glass.IsLiquid || top is null || Lens.Effect is null)
        {
            var radius = Math.Min(Radius, Math.Min(area.Width, area.Height) / 2);
            if (material is null) context.DrawRectangle(Plain, null, area, radius, radius);
            else DrawSolid(context, material, area, radius);
            return;
        }
        var origin = this.PointToScreen(default);
        var isReflected = false;
        var (isOpen, strength) = (isReal, isReal ? RealTinted : Strength);
        if (!isReal && FollowsWallpaper && (top as WindowBase)?.Screens.ScreenFromWindow((WindowBase)top) is { } screen)
        {
            behind = ((IsStrip || HasOwnBlur || material is not null && Materials.Bars is not null) && Backdrop.Fine is { } fine ? fine : behind).On(screen.Bounds);
            isOpen = SeesThrough && Backdrop.IsLiveOn(screen.Bounds);
            if (Reflects && GlassReflection.On(screen.Bounds, origin.Y < screen.Bounds.Center.Y) is { } beside) (behind, isOpen, isReflected) = (beside, false, true);
            else if (isOpen && Backdrop.FrostOn(screen.Bounds) is { } photo && (IsStrip || Frosts || material is not null && photo.Area.Contains(origin))) (behind, isOpen) = (photo, false);
        }
        // Nada de lo de detrás llega a acercarse al color de las letras, aunque sea mitad claro y mitad oscuro.
        // La barra puede tener media ventana blanca y medio fondo oscuro, y las letras son de un solo color.
        var most = isReflected ? MostFor(isReflected) : !Adapts ? 0 : Tint.R < 128 ? 0.30f : 0.22f;
        context.Custom(new Lens(area, origin, top.RenderScaling, behind, (float)Radius, (float)Rim, (float)strength, isReal ? RealBase : Tint, isOpen, most, IsStrip, Look) { Made = material, IsTop = Surface == Surface.Bar && Radius == 0 && !IsStrip });
    }

    /// <summary>Lo de detrás lo enseña Windows de verdad, no una copia.</summary>
    public static bool IsReal(TopLevel? window) => window?.ActualTransparencyLevel is { } now && (now == WindowTransparencyLevel.AcrylicBlur || now == WindowTransparencyLevel.Mica);

    // Sin transparencia: el color del material y su filo. También cuando el equipo no puede con el cristal.
    private void DrawSolid(DrawingContext context, Material material, Rect area, double radius)
    {
        context.DrawRectangle(new Avalonia.Media.Immutable.ImmutableSolidColorBrush(material.Tint), null, area, radius, radius);
        var edge = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Colors.White, material.Edge / 100.0);
        if (radius > 0) context.DrawRectangle(null, new Avalonia.Media.Immutable.ImmutablePen(edge, 1), area.Deflate(0.5), radius - 0.5, radius - 0.5);
        else context.FillRectangle(edge, IsStrip ? area.WithHeight(1) : new Rect(0, area.Height - 1, area.Width, 1));
    }

    // Cuánto se puede alejar lo de detrás del color del tema: con poco desenfoque hay que atarlo más, o las letras se pierden.
    private float MostFor(bool isReflected) => isReflected ? Tint.R < 128 ? 0.45f : 0.35f : 0;

    private sealed record Lens(Rect Bounds, PixelPoint Origin, double Scale, Backdrop Behind, float Radius, float Rim, float Strength, Color Tint, bool IsOpen, float Most, bool IsStrip, GlassLook Look) : ICustomDrawOperation
    {
        /// <summary>El material elegido, en vez del cristal propio de esta superficie.</summary>
        public Material? Made { get; init; }
        /// <summary>La barra de arriba: su filo es el de abajo.</summary>
        public bool IsTop { get; init; }

        // d es la distancia al borde (negativa dentro) y n la dirección hacia fuera.
        private const string Code = """
            uniform shader behind;
            uniform float2 size;
            uniform float radius, rim, strength, pixel, dark, open, most, strip, look, made, line, vivid, contrast;
            uniform float3 tint;

            float edge(float2 p) {
                float2 q = abs(p) - size * 0.5 + radius;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
            }

            half4 main(float2 p) {
                float2 c = p - size * 0.5;
                float d = strip > 0.5 ? -p.y : edge(c);
                float alpha = strip > 0.5 ? 1.0 : clamp(0.5 - d * pixel, 0.0, 1.0);
                if (alpha <= 0.0) return half4(0.0);
                if (made > 0.5) {
                    // El material elegido: lo de detrás, con su viveza y su contraste, el color encima y un filo blanco.
                    float far = made > 1.5 ? p.y - size.y : d;
                    float thin = line * clamp((far + 1.0) * pixel + 0.5, 0.0, 1.0);
                    if (open > 0.5) return half4(half3(mix(tint * strength, float3(1.0), thin)) * alpha, mix(strength, 1.0, thin) * alpha);
                    float3 seen = behind.eval(p).rgb;
                    seen = clamp(mix(float3(dot(seen, float3(0.213, 0.715, 0.072))), seen, vivid), 0.0, 1.0);
                    seen = mix(clamp((seen - 0.5) * contrast + 0.5, 0.0, 1.0), tint, strength);
                    // Sus letras son siempre del mismo color: lo que se le acerca demasiado se aparta lo justo para leerlas.
                    float3 away = dark > 0.5 ? seen : 1.0 - seen;
                    float lit = dot(away, float3(0.3, 0.59, 0.11));
                    if (lit > 0.38) away *= (0.38 + 0.06 * (1.0 - exp((0.38 - lit) / 0.06))) / lit;
                    seen = dark > 0.5 ? away : 1.0 - away;
                    return half4(half3(mix(seen, float3(1.0), thin)) * alpha, alpha);
                }
                if (strip > 0.5 && look > 0.5) {
                    // Los colores del fondo, vivos, bajo un azul que se cierra hacia abajo y un filo fino. Sin velo blanco, que los apagaba.
                    float cover = min(1.0, strength + 0.14 * p.y / size.y);
                    float thin = 0.40 * clamp(1.0 - p.y * pixel + 0.5, 0.0, 1.0);
                    if (open > 0.5) return half4(half3(mix(tint * cover, float3(1.0), thin)), mix(cover, 1.0, thin));
                    float3 deep = behind.eval(p).rgb;
                    deep = clamp(mix(float3(dot(deep, float3(0.213, 0.715, 0.072))), deep, 1.5), 0.0, 1.0);
                    deep = mix(deep, tint, cover);
                    // Las letras son blancas: sobre un fondo muy claro se oscurece lo justo para leerlas.
                    float lit = dot(deep, float3(0.3, 0.59, 0.11));
                    if (lit > 0.38) deep *= (0.38 + 0.12 * (1.0 - exp((0.38 - lit) / 0.12))) / lit;
                    return half4(half3(mix(deep, float3(1.0), thin)), 1.0);
                }
                float2 n = float2(edge(c + float2(0.5, 0.0)) - edge(c - float2(0.5, 0.0)), edge(c + float2(0.0, 0.5)) - edge(c - float2(0.0, 0.5)));
                n = strip > 0.5 ? float2(0.0, -1.0) : n / max(length(n), 0.001);
                float band = min(22.0, min(size.x, size.y) * 0.45);
                float t = clamp(1.0 + d / band, 0.0, 1.0) * step(0.001, rim);
                float3 color = behind.eval(p).rgb;
                if (t > 0.0) {
                    float2 bend = -n * (1.0 - sqrt(1.0 - t * t * 0.98)) * band * 1.7;
                    color = float3(behind.eval(p + bend * 1.12).r, behind.eval(p + bend).g, behind.eval(p + bend * 0.88).b);
                }
                float grey = dot(color, float3(0.3, 0.59, 0.11));
                color = clamp(mix(float3(grey), color, 1.3), 0.0, 1.0);
                color = mix(color, tint, strength);
                if (most > 0.0) {
                    float3 far = dark > 0.5 ? color : 1.0 - color;
                    float much = max(dot(far, float3(0.3, 0.59, 0.11)), 0.001);
                    far *= most * (1.0 - exp(-much / most)) / much;
                    color = dark > 0.5 ? far : 1.0 - far;
                }
                float light = dot(n, float2(-0.5, -0.866));
                float line = smoothstep(-1.7, -0.6, d);
                float shine = line * (0.22 + 0.78 * pow(abs(light), 1.6)) * mix(0.95, 0.6, dark);
                float glow = pow(t, 3.0) * (0.10 + 0.16 * max(light, 0.0)) * mix(1.0, 0.55, dark);
                if (strip > 0.5) {
                    // El filo de luz, y un velo blanco que se va perdiendo hacia abajo.
                    shine = line * mix(0.75, 0.58, dark);
                    float veil = mix(mix(0.30, 0.17, dark), mix(0.10, 0.05, dark), smoothstep(0.0, 1.0, p.y / size.y));
                    glow += veil;
                }
                float shade = pow(t, 4.0) * 0.10 * max(-light, 0.0);
                if (open > 0.5) {
                    // Sin imagen que doblar: el tinte y los brillos, y lo demás se ve a través.
                    float white = clamp((shine + glow) * rim, 0.0, 1.0);
                    float veil = clamp(strength + 0.10 + pow(t, 3.0) * 0.12, 0.0, 1.0);
                    return half4(half3(tint * veil * (1.0 - white) + white) * alpha, (1.0 - (1.0 - veil) * (1.0 - white)) * alpha);
                }
                color = color * (1.0 - shade * rim) + (1.0 - color) * clamp((shine + glow) * rim, 0.0, 1.0);
                color += (1.0 - p.y / size.y) * 0.05 * rim;
                return half4(half3(clamp(color, 0.0, 1.0)) * alpha, alpha);
            }
            """;

        /// <summary>Tinte de más cuando se ve a través: el 0.10 de arriba.</summary>
        public const double Veil = 0.10;

        /// <summary>Para cuando no hay imagen que doblar.</summary>
        public static Backdrop Empty { get; } = MakeEmpty();

        private static Backdrop MakeEmpty()
        {
            using var dot = SKSurface.Create(new SKImageInfo(1, 1));
            return new(dot.Snapshot(), new(0, 0, 1, 1));
        }

        public static SKRuntimeEffect? Effect { get; } = Create();

        private static SKRuntimeEffect? Create()
        {
            var effect = SKRuntimeEffect.CreateShader(Code, out var errors);
            if (effect is null) Services.Log.Write($"Error en el cristal líquido: {errors}");
            return effect;
        }

        public bool HitTest(Point p) => Bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => other is Lens lens && Equals(lens);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var (width, height) = ((float)Bounds.Width, (float)Bounds.Height);
            var place = SKMatrix.CreateScaleTranslation(
                (float)(Behind.Area.Width / (double)Behind.Image.Width / Scale), (float)(Behind.Area.Height / (double)Behind.Image.Height / Scale),
                (float)((Behind.Area.X - Origin.X) / Scale), (float)((Behind.Area.Y - Origin.Y) / Scale));
            using var behind = Behind.Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear), place);
            var paint = Made is { } material ? Color.FromUInt32(material.Tint) : Tint;
            using var uniforms = new SKRuntimeEffectUniforms(Effect!)
            {
                ["size"] = new[] { width, height }, ["radius"] = Math.Min(Radius, Math.Min(width, height) / 2), ["rim"] = Rim, ["strength"] = Made is { } chosen ? (float)chosen.Cover : Strength,
                ["pixel"] = (float)Scale, ["dark"] = (Made?.IsDark ?? Tint.R < 128) ? 1f : 0f, ["open"] = IsOpen ? 1f : 0f, ["most"] = Most, ["strip"] = IsStrip ? 1f : 0f, ["look"] = (float)Look, ["tint"] = new[] { paint.R / 255f, paint.G / 255f, paint.B / 255f },
                ["made"] = Made is null ? 0f : IsTop ? 2f : 1f, ["line"] = (Made?.Edge ?? 0) / 100f, ["vivid"] = (Made?.Color ?? 100) / 100f, ["contrast"] = (Made?.Contrast ?? 100) / 100f,
            };
            using var children = new SKRuntimeEffectChildren(Effect!) { ["behind"] = behind };
            using var shader = Effect!.ToShader(uniforms, children);
            using var brush = new SKPaint { Shader = shader };
            // La opacidad de los controles de encima no llega sola a un dibujo propio.
            brush.Color = SKColors.White.WithAlpha((byte)Math.Round(255 * lease.CurrentOpacity));
            lease.SkCanvas.DrawRect(0, 0, width, height, brush);
        }
    }
}
