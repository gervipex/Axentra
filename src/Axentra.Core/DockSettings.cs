namespace Axentra.Core;

/// <summary>Estilo Mac. Lo comparten la ventana de Axentra y el dock, que es otro proceso.</summary>
public sealed class DockSettings
{
    public bool Enabled { get; set; }
    public const string Mac = "mac", GlassBar = "barra";
    /// <summary>Qué se pone: dock y barra arriba, o una barra baja de lado a lado como la de Windows.</summary>
    public string Style { get; set; } = Mac;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsBar => Style == GlassBar;
    public bool TopBar { get; set; } = true;
    /// <summary>En cada pantalla, no solo en la principal.</summary>
    public bool AllScreens { get; set; } = true;
    public const string InFullScreen = "completa", WhenMaximized = "maximizada", Always = "siempre", Never = "nunca";
    /// <summary>Cuándo se esconde sola la barra de arriba. Como en el Mac, solo en pantalla completa.</summary>
    public string BarHides { get; set; } = InFullScreen;
    public const int SmallestTop = 24, NormalTop = 30, LargestTop = 44;
    /// <summary>Alto de la barra de arriba.</summary>
    public int TopSize { get; set; } = NormalTop;
    [System.Text.Json.Serialization.JsonIgnore] public int TopTall => Math.Clamp(TopSize, SmallestTop, LargestTop);
    /// <summary>De 0, opaca, a 100, sin nada de color.</summary>
    public int TopClear { get; set; } = 78;
    public const string FromWallpaper = "fondo", Light = "claro", Dark = "oscuro", Accent = "acento";
    /// <summary>Color de la barra de arriba.</summary>
    public string TopColor { get; set; } = FromWallpaper;
    public const string Tight = "junto", Normal = "normal", Wide = "amplio";
    /// <summary>Aire entre lo que hay en la barra de arriba.</summary>
    public string TopSpace { get; set; } = Normal;
    /// <summary>Indicadores que se pueden quitar de la barra.</summary>
    public static readonly string[] Indicators = ["El tiempo", "Micrófono y cámara", "Programas activos", "Copiado", "Buscar", "Idioma del teclado", "Bluetooth", "Red", "Volumen", "Brillo", "Batería", "Centro de control", "Fecha y hora", "Notificaciones"];
    /// <summary>En qué orden van, de izquierda a derecha; los que falten van en su sitio de siempre.</summary>
    public List<string>? IndicatorOrder { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<string> OrderedIndicators => Ordered(IndicatorOrder);

    /// <summary>Uno nuevo entra detrás del que lo lleva delante en el orden de siempre.</summary>
    public static IReadOnlyList<string> Ordered(IReadOnlyList<string>? chosen)
    {
        List<string> all = [.. (chosen ?? []).Where(Indicators.Contains).Distinct()];
        for (var i = 0; i < Indicators.Length; i++) if (!all.Contains(Indicators[i])) all.Insert(i == 0 ? 0 : all.IndexOf(Indicators[i - 1]) + 1, Indicators[i]);
        return all;
    }

    public const int SmallestSign = 80, LargestSign = 140;
    /// <summary>Tamaño de los iconos de la barra, en tanto por ciento.</summary>
    public int SignSize { get; set; } = 100;
    [System.Text.Json.Serialization.JsonIgnore] public double SignScale => Math.Clamp(SignSize, SmallestSign, LargestSign) / 100.0;
    public const string ShortDate = "corta", LongDate = "larga", NumberDate = "numeros", NoDate = "sin";
    /// <summary>Cómo sale la fecha junto a la hora.</summary>
    public string DateStyle { get; set; } = ShortDate;
    /// <summary>Con un panel abierto, basta con pasar el ratón por otro icono para ver el suyo.</summary>
    public bool PanelsFollow { get; set; }
    /// <summary>Los que se han quitado.</summary>
    public List<string> HiddenIndicators { get; set; } = [];
    /// <summary>Cuándo se eligió la imagen propia del botón principal; null si no hay ninguna.</summary>
    public long? LogoStamp { get; set; }
    public const string AppLogo = "programa", OwnLogo = "axentra", PictureLogo = "imagen";
    /// <summary>Qué enseña el botón principal de la barra de arriba; hasta la 0.8.17 no se guardaba.</summary>
    public string? Logo { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string ShownLogo => Logo is AppLogo or OwnLogo || Logo == PictureLogo && LogoStamp is not null ? Logo : LogoStamp is null ? AppLogo : PictureLogo;
    /// <summary>Lo que se guardaba hasta la 0.8.16; solo se lee si aún no se ha elegido con <see cref="DockHides"/>.</summary>
    public bool HidesForWindows { get; set; } = true;
    /// <summary>Cuándo se aparta el dock: con una ventana maximizada, siempre hasta que llega el ratón a su borde, o nunca.</summary>
    public string? DockHides { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string DockHiding => DockHides is Never or WhenMaximized or Always ? DockHides : HidesForWindows ? WhenMaximized : Never;
    /// <summary>De 0, opaco, a 100, sin nada de color.</summary>
    public int DockClear { get; set; } = 80;
    /// <summary>Color del dock, con los mismos nombres que el de la barra de arriba.</summary>
    public string DockColor { get; set; } = FromWallpaper;
    /// <summary>Hueco entre iconos, en tanto por ciento del de siempre.</summary>
    public int DockSpace { get; set; } = 100;
    [System.Text.Json.Serialization.JsonIgnore] public double SpaceScale => Math.Clamp(DockSpace, 40, 260) / 100.0;
    /// <summary>Aire de más encima y debajo de los iconos.</summary>
    public int DockAir { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int ShownAir => Math.Clamp(DockAir, 0, MostAir);
    public const int MostAir = 16;
    /// <summary>De 0, en ángulo recto, a 100, en media circunferencia.</summary>
    public int DockRound { get; set; } = 76;
    [System.Text.Json.Serialization.JsonIgnore] public double RoundScale => Math.Clamp(DockRound, 0, 100) / 200.0;
    /// <summary>Distancia al borde de la pantalla.</summary>
    public int DockEdge { get; set; } = 6;
    [System.Text.Json.Serialization.JsonIgnore] public int ShownEdge => Math.Clamp(DockEdge, 0, MostEdge);
    public const int MostEdge = 30;
    public const string NoShadow = "ninguna", SoftShadow = "suave", StrongShadow = "marcada";
    public string DockShadow { get; set; } = SoftShadow;
    public const int LeastZoom = 110, NormalZoom = 165, MostZoom = 200;
    /// <summary>Tamaño del icono que tiene el ratón encima, en tanto por ciento.</summary>
    public int ZoomSize { get; set; } = NormalZoom;
    [System.Text.Json.Serialization.JsonIgnore] public double ZoomScale => Math.Clamp(ZoomSize, LeastZoom, MostZoom) / 100.0;
    public const string AtBottom = "abajo", AtLeft = "izquierda", AtRight = "derecha";
    /// <summary>En qué borde de la pantalla está el dock.</summary>
    public string DockPlace { get; set; } = AtBottom;
    [System.Text.Json.Serialization.JsonIgnore] public DockSide Side => IsBar ? DockSide.Bottom : DockPlace switch { AtLeft => DockSide.Left, AtRight => DockSide.Right, _ => DockSide.Bottom };
    /// <summary>La pantalla elegida cuando no sale en todas; null, la principal.</summary>
    public string? DockScreen { get; set; }
    public const int NormalBlur = 30;
    /// <summary>Cuánto se desenfoca lo de detrás del dock, de 0 a 100.</summary>
    public int DockBlur { get; set; } = NormalBlur;
    /// <summary>El cristal del dock; con el desenfoque de siempre, el de siempre.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public GlassKind DockKind => DockBlur == NormalBlur ? GlassKind.Frosted : GlassKind.Frosted with { Smaller = 3, Blur = 0.3f + Math.Clamp(DockBlur, 0, 100) * 0.09f };
    public const int SlowestDock = 50, FastestDock = 200;
    /// <summary>Velocidad de lo que se mueve en el dock, en tanto por ciento.</summary>
    public int DockSpeed { get; set; } = 100;
    [System.Text.Json.Serialization.JsonIgnore] public double SpeedScale => Math.Clamp(DockSpeed, SlowestDock, FastestDock) / 100.0;
    /// <summary>Un punto bajo cada programa abierto.</summary>
    public bool ShowsDots { get; set; } = true;
    /// <summary>Los últimos programas usados que no están fijados.</summary>
    public bool ShowsRecent { get; set; } = true;
    /// <summary>Las ventanas minimizadas, junto a la papelera.</summary>
    public bool ShowsMinimized { get; set; } = true;
    /// <summary>Al minimizar, la ventana se encoge hasta su sitio en el dock.</summary>
    public bool Genie { get; set; } = true;
    /// <summary>Lo mismo en la barra de cristal, por separado. null: aún no se ha elegido, y va como el dock.</summary>
    public bool? BarGenie { get; set; }
    /// <summary>La del estilo que se usa.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool StyleGenie { get => IsBar ? BarGenie ?? Genie : Genie; set { if (IsBar) BarGenie = value; else { BarGenie ??= Genie; Genie = value; } } }
    /// <summary>La barra de cristal no los lleva.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool HasDots => !IsBar && ShowsDots;
    /// <summary>La barra las guarda en el icono de su programa; el dock, junto a la papelera si se quiere.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool KeepsMinimized => !IsBar && ShowsMinimized;
    [System.Text.Json.Serialization.JsonIgnore] public bool HasGenie => Enabled && StyleGenie;
    /// <summary>Carpetas propias, junto a Descargas y Documentos.</summary>
    public List<string> Folders { get; set; } = [];
    public bool ShowsDownloads { get; set; } = true;
    public bool ShowsDocuments { get; set; } = true;
    public bool ShowsTrash { get; set; } = true;
    /// <summary>Los botones de Spotlight y Mission Control, junto al del lanzador, en el dock y en la barra.</summary>
    public bool ShowsFinder { get; set; } = true;
    public bool ShowsMission { get; set; } = true;
    /// <summary>Ciudad del tiempo de la barra; null si no se ha elegido.</summary>
    public City? City { get; set; }
    public bool HideTaskbar { get; set; } = true;
    /// <summary>No molestar, para los avisos de Axentra: ni punto en la campana, ni números en los iconos, ni saltos en el dock.</summary>
    public bool Silent { get; set; }
    /// <summary>Los widgets del centro de notificaciones, en su orden; null, todos.</summary>
    public List<string>? CenterWidgets { get; set; }
    /// <summary>Las zonas del reloj mundial; null, las de siempre.</summary>
    public List<string>? ClockCities { get; set; }
    /// <summary>Con cuánta batería se encendía solo el ahorro de energía, mientras lo tiene encendido Axentra.</summary>
    public int? SaverStart { get; set; }
    /// <summary>Lo que apagó el modo avión, para volver a encenderlo.</summary>
    public List<string> PlaneTurnedOff { get; set; } = [];
    public bool Zoom { get; set; } = true;
    /// <summary>Todos los iconos del dock, de la barra y del lanzador con la misma forma redondeada.</summary>
    public bool MacIcons { get; set; }
    /// <summary>Los iconos ya han pasado una vez a verse como los trae cada programa; si luego se cambia, así se queda.</summary>
    public bool HasSeenPlain { get; set; }
    public void TakePlain() => (MacIcons, HasSeenPlain) = (false, true);
    /// <summary>De qué son la barra, el dock y los paneles.</summary>
    public MaterialChoice Material { get; set => field = value ?? new(); } = new();
    /// <summary>Los que no salen en el panel «Programas activos», por la ruta de su programa.</summary>
    public List<string> HiddenTray { get; set => field = value ?? []; } = [];
    public bool ShowsInTray(string path) => !HiddenTray.Contains(path, StringComparer.OrdinalIgnoreCase);

    public void ShowInTray(string path, bool isShown)
    {
        HiddenTray.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (!isShown) HiddenTray.Add(path);
    }
    /// <summary>Con el estilo Mac, la tecla Windows abre el lanzador en vez del menú Inicio.</summary>
    public bool WindowsKey { get; set; } = true;
    public const int SmallestIcon = 20, LargestIcon = 96;
    public int IconSize { get; set; } = 48;
    /// <summary>Lados que pueden tener los iconos de Programas activos.</summary>
    public const int SmallestTray = 20, LargestTray = 48;
    public int TrayIcon { get; set; } = 24;
    [System.Text.Json.Serialization.JsonIgnore] public int TraySide => Math.Clamp(TrayIcon, SmallestTray, LargestTray);
    public const int SmallestBar = 28, NormalBar = 36, LargestBar = 56;
    /// <summary>Alto de la barra de cristal.</summary>
    public int BarSize { get; set; } = NormalBar;
    [System.Text.Json.Serialization.JsonIgnore] public int BarTall => Math.Clamp(BarSize, SmallestBar, LargestBar);
    /// <summary>De 0, opaca, a 100, sin nada de color.</summary>
    public int BarClear { get; set; } = NormalClear;
    /// <summary>La barra ya ha pasado una vez al aspecto de la muestra elegida.</summary>
    public bool HasSeenVivid { get; set; }
    /// <summary>La animación nueva de las ventanas se ha encendido ya una vez; si luego se apaga, apagada se queda.</summary>
    public bool HasSeenGenie { get; set; }
    public void TakeGenie() => (Genie, BarGenie, HasSeenGenie) = (true, null, true);
    /// <summary>La muestra elegida: su alto, su transparencia y su movimiento.</summary>
    public void TakeVivid() => (BarClear, BarSize, Zoom, ZoomSize, DockSpeed, HasSeenVivid) = (NormalClear, Math.Max(BarSize, VividBar), true, NormalZoom, 100, true);
    private const int VividBar = 40, NormalClear = 78;
    [System.Text.Json.Serialization.JsonIgnore] public double BarStrength => GlassKind.Bar.Strength(1 - Math.Clamp(BarClear, 0, 100) / 100.0);
    /// <summary>Las apps a la izquierda, en vez de en el centro.</summary>
    public bool BarAtLeft { get; set; }
    /// <summary>Lo que suena, junto al tiempo.</summary>
    public bool BarMusic { get; set; } = true;
    /// <summary>Cuántas notificaciones sin ver tiene cada programa, sobre su icono.</summary>
    public bool BarCounts { get; set; } = true;
    /// <summary>La rueda del ratón sobre la barra cambia el volumen.</summary>
    public bool BarWheel { get; set; } = true;
    /// <summary>Un clic en la punta derecha enseña el escritorio.</summary>
    public bool BarCorner { get; set; } = true;
    /// <summary>Con una ventana maximizada la barra se esconde, y vuelve al llevar el ratón al borde.</summary>
    public bool BarStepsAside { get; set; }
    /// <summary>Las notificaciones salen un momento en pantalla al llegar.</summary>
    public bool ShowsNotices { get; set; } = true;
    /// <summary>La hora de 0 a 23, en vez de a. m. y p. m.</summary>
    public bool Hours24 { get; set; }
    /// <summary>El tamaño que toca; el del dock no se pierde al usar la barra.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int ShownIcon => IsBar ? (int)Math.Round(BarTall * (MacIcons ? TilePart : 0.56)) : IconSize;
    // La forma redondeada deja sitio alrededor para su sombra: un poco mayor, se ve del mismo tamaño que un icono suelto.
    private const double TilePart = 0.66;
    /// <summary>La barra de cristal se queda a la vista, salvo que se elija otra cosa.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool StepsAside => IsBar ? BarStepsAside : DockHiding != Never;
    /// <summary>null hasta que se abre por primera vez y se elige qué poner.</summary>
    public List<string>? Pinned { get; set; }
    /// <summary>Ya se han copiado las apps ancladas en la barra de Windows. Se vuelven a copiar cada vez que se activa.</summary>
    public bool HasTaskbarPins { get; set; }
    /// <summary>Lo que había anclado en la barra de Windows la última vez que se miró; null si se copió antes de la 0.8.10.</summary>
    public List<string>? SeenPins { get; set; }
    /// <summary>Ya se han recuperado las páginas instaladas como app que antes no entraban.</summary>
    public bool HasWebApps { get; set; }
    /// <summary>Cómo estaba la barra de Windows antes; null si Axentra no la ha tocado.</summary>
    public bool? TaskbarWasHidden { get; set; }
    /// <summary>Fondo anterior; null si Axentra no lo ha cambiado.</summary>
    public string? OriginalWallpaper { get; set; }

    /// <summary>Aparece al entrar en Windows, si está activado.</summary>
    public bool AtLogin { get; set; } = true;

    public static DockSettings Load(string file) => SharedFile.Load<DockSettings>(file);
    public static DockSettings Change(string file, Action<DockSettings> change) => SharedFile.Change(file, change);
}

/// <summary>Orden de lo fijado en el dock.</summary>
public static class DockOrder
{
    /// <summary>Pone los que se ven en su orden nuevo. Los que no se ven, como los de un disco desconectado, conservan su sitio.</summary>
    public static List<string> Apply(IReadOnlyList<string> pinned, IReadOnlyList<string> shown)
    {
        var next = new Queue<string>(shown.Where(s => pinned.Contains(s, StringComparer.OrdinalIgnoreCase)));
        return [.. pinned.Select(p => shown.Contains(p, StringComparer.OrdinalIgnoreCase) ? next.Dequeue() : p)];
    }
}

/// <summary>Tamaño y sitio de los iconos del dock, sin dibujar nada.</summary>
public static class DockLayout
{
    /// <param name="pointer">Posición del ratón medida desde el centro del dock.</param>
    /// <param name="amount">0 en reposo y 1 con el aumento completo.</param>
    /// <param name="reach">Hasta dónde llega el aumento a cada lado del ratón.</param>
    /// <returns>Centro, desde el centro del dock, y tamaño de cada icono.</returns>
    public static (double Center, double Size)[] Place(IReadOnlyList<double> widths, double gap, double zoom, double pointer, double amount, double reach = 90)
    {
        var rest = widths.Sum() + gap * Math.Max(0, widths.Count - 1);
        var sizes = new double[widths.Count];
        for (var i = 0; i < widths.Count; i++)
        {
            var center = -rest / 2 + widths.Take(i).Sum() + gap * i + widths[i] / 2;
            var near = Math.Exp(-Math.Pow((pointer - center) / reach, 2));
            sizes[i] = widths[i] * (1 + (zoom - 1) * near * amount);
        }
        var x = -(sizes.Sum() + gap * Math.Max(0, sizes.Length - 1)) / 2;
        var placed = new (double, double)[sizes.Length];
        for (var i = 0; i < sizes.Length; i++)
        {
            placed[i] = (x + sizes[i] / 2, sizes[i]);
            x += sizes[i] + gap;
        }
        return placed;
    }
}
