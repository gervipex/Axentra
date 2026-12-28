using System.Diagnostics;
using System.Globalization;
using System.IO.Enumeration;

namespace Axentra.Core;

/// <summary>Las cuentas que se escriben en el buscador: 12*3, (5+2)/4 o 18 % de 240000.</summary>
public static class Calculator
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>El resultado como se lee, 43.200, y como se pega en otro programa, 43200. Null si no es una cuenta.</summary>
    public static (string Shown, string Plain)? Solve(string text)
    {
        const int longest = 120;
        text = text.Trim().TrimEnd('=').TrimEnd();
        if (text.Length is 0 or > longest) return null;
        try
        {
            var reader = new Reader(text);
            var value = reader.Sum();
            if (!reader.IsDone || !reader.HasSign) return null;
            value = Math.Round(value, Math.Abs(value) >= 1 ? 6 : 12);
            var plain = value.ToString("0.############", CultureInfo.InvariantCulture).Replace('.', ',');
            return (value.ToString("#,0.############", Spanish), plain);
        }
        catch (Exception e) when (e is FormatException or OverflowException or DivideByZeroException) { return null; }
    }

    private sealed class Reader(string text)
    {
        private int _at;
        /// <summary>Hay algo que calcular: un número suelto no es una cuenta.</summary>
        public bool HasSign { get; private set; }
        public bool IsDone { get { Skip(); return _at == text.Length; } }

        private void Skip() { while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++; }

        private bool Take(string signs)
        {
            Skip();
            if (_at == text.Length || !signs.Contains(text[_at])) return false;
            _at++;
            return true;
        }

        private char Sign(string signs) => Take(signs) ? text[_at - 1] : '\0';

        public decimal Sum()
        {
            var value = Product(out _);
            while (Sign("+-−") is not '\0' and var sign)
            {
                HasSign = true;
                var other = Product(out var isPercent);
                if (isPercent) other *= value; // 200 + 10 % son 220
                value = sign == '+' ? value + other : value - other;
            }
            return value;
        }

        private decimal Product(out bool isPercent)
        {
            var value = Power(out isPercent);
            while (true)
            {
                if (isPercent && Word("de")) { }
                else if (Sign("*x×·/÷:") is not '\0' and var sign)
                {
                    HasSign = true;
                    var by = Power(out _);
                    value = sign is '/' or '÷' or ':' ? value / by : value * by;
                    isPercent = false;
                    continue;
                }
                else return value;
                value *= Power(out _);
                isPercent = false;
            }
        }

        private bool Word(string word)
        {
            Skip();
            if (string.Compare(text, _at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;
            _at += word.Length;
            return true;
        }

        private decimal Power(out bool isPercent)
        {
            if (Take("-−")) return -Power(out isPercent);
            var value = One();
            isPercent = false;
            if (Take("^"))
            {
                HasSign = true;
                value = (decimal)Math.Pow((double)value, (double)Power(out _));
            }
            if (!Take("%")) return value;
            HasSign = isPercent = true;
            return value / 100;
        }

        private decimal One()
        {
            if (Take("("))
            {
                var inside = Sum();
                return Take(")") ? inside : throw new FormatException();
            }
            Skip();
            var from = _at;
            while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] is '.' or ',')) _at++;
            return Number(text[from.._at]);
        }
    }

    /// <summary>1.500 son mil quinientos y 1.5 es uno y medio: el punto separa los miles solo si lleva tres cifras detrás.</summary>
    private static decimal Number(string text)
    {
        if (!text.Any(char.IsAsciiDigit)) throw new FormatException();
        var (dot, comma) = (text.LastIndexOf('.'), text.LastIndexOf(','));
        char? point = (dot, comma) switch
        {
            (-1, -1) => null,
            ( >= 0, >= 0) => dot > comma ? '.' : ',',
            (-1, _) => text.IndexOf(',') == comma ? ',' : null,
            _ => text.IndexOf('.') == dot && !(text.Length - dot == 4 && dot is > 0 and < 4 && text[0] != '0') ? '.' : null,
        };
        var plain = new string([.. text.Where(c => char.IsAsciiDigit(c) || c == point).Select(c => c == point ? '.' : c)]);
        return decimal.Parse(plain, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }
}

/// <param name="Page">Dirección de la página en Configuración.</param>
/// <param name="Words">Otras formas de pedirla.</param>
public sealed record WindowsPage(string Name, string Page, string Words = "");

/// <summary>Las páginas de Configuración de Windows que más se buscan.</summary>
public static class WindowsPages
{
    public static IReadOnlyList<WindowsPage> All { get; } =
    [
        new("Pantalla", "display", "resolucion escala monitor brillo tamaño"), new("Pantalla avanzada", "display-advanced", "hercios hz frecuencia monitor"), new("Luz nocturna", "nightlight", "azul vista"),
        new("Gráficos", "display-advancedgraphics", "tarjeta grafica gpu juegos"), new("Sonido", "sound", "volumen audio altavoces parlantes audifonos microfono"), new("Volumen de cada programa", "apps-volume", "mezclador audio sonido"),
        new("Notificaciones", "notifications", "avisos no molestar"), new("Energía y suspensión", "powersleep", "apagar pantalla dormir suspender"), new("Batería", "batterysaver", "ahorro"),
        new("Almacenamiento", "storagesense", "disco espacio lleno"), new("Discos y volúmenes", "disksandvolumes", "particiones salud ssd"), new("Varias ventanas", "multitasking", "acoplar escritorios alt tab"), new("Portapapeles", "clipboard", "copiar pegar historial"),
        new("Acerca del PC", "about", "nombre especificaciones version windows procesador memoria ram"), new("Escritorio remoto", "remotedesktop", ""), new("Recuperación", "recovery", "restablecer formatear reinstalar"), new("Activación", "activation", "licencia clave producto"),
        new("Bluetooth", "bluetooth", "emparejar conectar audifonos control"), new("Impresoras y escáneres", "printers", "imprimir"), new("Ratón", "mousetouchpad", "mouse puntero velocidad"), new("Panel táctil", "devices-touchpad", "touchpad gestos"), new("Escritura", "typing", "teclado corrector"),
        new("Cámaras", "camera", "webcam"), new("USB", "usb", ""), new("Reproducción automática", "autoplay", ""), new("Teléfono", "mobile-devices", "celular movil enlace"),
        new("Red e Internet", "network-status", "conexion"), new("Wifi", "network-wifi", "wi-fi red internet inalambrica"), new("Ethernet", "network-ethernet", "cable red"), new("VPN", "network-vpn", "red"), new("Zona con cobertura inalámbrica", "network-mobilehotspot", "compartir internet hotspot"),
        new("Modo avión", "network-airplanemode", ""), new("Proxy", "network-proxy", "red"), new("Uso de datos", "datausage", "internet consumo"),
        new("Fondo de pantalla", "personalization-background", "wallpaper imagen escritorio personalizar"), new("Colores", "colors", "tema claro oscuro acento transparencia"), new("Temas", "themes", "iconos escritorio personalizar"), new("Pantalla de bloqueo", "lockscreen", ""),
        new("Menú Inicio", "personalization-start", ""), new("Barra de tareas", "taskbar", ""), new("Fuentes", "fonts", "letras tipografia"),
        new("Aplicaciones instaladas", "appsfeatures", "programas desinstalar quitar"), new("Aplicaciones predeterminadas", "defaultapps", "navegador abrir con"), new("Aplicaciones de inicio", "startupapps", "arranque encender"), new("Características opcionales", "optionalfeatures", ""),
        new("Tu cuenta", "yourinfo", "usuario foto perfil"), new("Correo y cuentas", "emailandaccounts", ""), new("Inicio de sesión", "signinoptions", "contraseña clave pin huella rostro hello"), new("Otros usuarios", "otherusers", "familia cuenta"), new("Copia de seguridad", "backup", "respaldo onedrive"),
        new("Fecha y hora", "dateandtime", "reloj zona horaria"), new("Idioma y región", "regionlanguage", "español teclado pais"), new("Voz", "speech", "microfono"),
        new("Modo de juego", "gaming-gamemode", ""), new("Barra de juegos", "gaming-gamebar", "xbox"), new("Capturas de juegos", "gaming-gamedvr", "grabar video"),
        new("Accesibilidad", "easeofaccess", ""), new("Tamaño del texto", "easeofaccess-display", "letra grande accesibilidad"), new("Puntero del ratón", "easeofaccess-mousepointer", "mouse cursor tamaño color"), new("Efectos visuales", "easeofaccess-visualeffects", "animaciones transparencia"),
        new("Lupa", "easeofaccess-magnifier", "aumentar"), new("Filtros de color", "easeofaccess-colorfilter", "gris"), new("Teclado en pantalla y teclas", "easeofaccess-keyboard", "especiales accesibilidad"),
        new("Privacidad y seguridad", "privacy", "permisos"), new("Permiso de la cámara", "privacy-webcam", "privacidad"), new("Permiso del micrófono", "privacy-microphone", "privacidad"), new("Permiso de ubicación", "privacy-location", "privacidad gps"), new("Seguridad de Windows", "windowsdefender", "antivirus defender virus firewall"),
        new("Windows Update", "windowsupdate", "actualizar actualizaciones"), new("Historial de actualizaciones", "windowsupdate-history", "windows update desinstalar"), new("Solucionar problemas", "troubleshoot", "arreglar error"),
    ];

    /// <summary>Todas las palabras tienen que ser el principio de alguna suya. Delante, las que coinciden por el nombre.</summary>
    public static IReadOnlyList<WindowsPage> Find(string search, int most)
    {
        var wanted = Split(search);
        if (search.Trim().Length < 3 || wanted.Length == 0) return [];
        bool Has(string text) => Split(text) is var words && wanted.All(w => words.Any(o => CultureInfo.InvariantCulture.CompareInfo.IsPrefix(o, w, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)));
        return All.Where(p => Has($"{p.Name} {p.Words}")).OrderBy(p => Has(p.Name) ? 0 : 1).Take(most).ToList();
    }

    private static string[] Split(string text) => text.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
}

public sealed record FoundFile(string Path, bool IsFolder, DateTime Changed)
{
    public string Name => System.IO.Path.GetFileName(Path);
    /// <summary>La carpeta donde está.</summary>
    public string Place => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) is { Length: > 0 } name ? Folders.NameOf(name) : System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <summary>Las carpetas de la persona se llaman en inglés por dentro, aunque el Explorador las enseñe en español.</summary>
public static class Folders
{
    private static readonly Dictionary<string, string> Spanish = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Desktop"] = "Escritorio", ["Documents"] = "Documentos", ["Downloads"] = "Descargas", ["Pictures"] = "Imágenes", ["Music"] = "Música", ["Videos"] = "Videos", ["Screenshots"] = "Capturas de pantalla",
    };

    public static string NameOf(string name) => Spanish.GetValueOrDefault(name, name);
}

/// <summary>Busca por el nombre en las carpetas de la persona. No deja nada guardado ni trabajando: recorre las carpetas cuando se le pide.</summary>
public static class FileFinder
{
    /// <summary>Está en OneDrive o parecido y no en este PC: leerlo lo bajaría.</summary>
    public static bool IsInCloud(string path)
    {
        const FileAttributes away = FileAttributes.Offline | (FileAttributes)0x400000 | (FileAttributes)0x40000;
        try { return (File.GetAttributes(path) & away) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(4);

    /// <summary>Escritorio, Documentos, Descargas, Imágenes, Música y Videos, sin repetir las que están dentro de otras.</summary>
    public static IReadOnlyList<string> Folders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string?[] all = [Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), home.Length > 0 ? Path.Combine(home, "Downloads") : null,
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), Environment.GetEnvironmentVariable("OneDrive")];
        return Outermost(all.OfType<string>().Where(f => f.Length > 0 && !f.StartsWith(@"\\", StringComparison.Ordinal)));
    }

    public static IReadOnlyList<string> Outermost(IEnumerable<string> folders)
    {
        var all = folders.Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return all.Where(f => !all.Any(o => o.Length < f.Length && f.StartsWith(o + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>Primero los que empiezan por lo escrito, después los que lo llevan dentro; entre iguales, lo más reciente.</summary>
    public static IReadOnlyList<FoundFile> Find(string search, IReadOnlyList<string> folders, int most, CancellationToken stop)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (search.Trim().Length < 3) return [];
        var (started, compare, best) = (Stopwatch.GetTimestamp(), CultureInfo.InvariantCulture.CompareInfo, new List<(int Rank, FoundFile File)>());
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        bool IsOver() => stop.IsCancellationRequested || Stopwatch.GetElapsedTime(started) > Longest;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        foreach (var folder in folders.Where(Directory.Exists))
        {
            var found = new FileSystemEnumerable<FoundFile>(folder, (ref FileSystemEntry e) => new(e.ToFullPath(), e.IsDirectory, e.LastWriteTimeUtc.UtcDateTime), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) =>
                {
                    foreach (var word in words) if (compare.IndexOf(e.FileName, word, loose) < 0) return false;
                    return true;
                },
                // Las carpetas de programación tienen miles de archivos que nadie busca por su nombre.
                ShouldRecursePredicate = (ref FileSystemEntry e) => !IsOver() && e.FileName is not ("node_modules" or "bin" or "obj") && !e.FileName.StartsWith("."),
            };
            try
            {
                foreach (var file in found)
                {
                    if (IsOver()) break;
                    best.Add((compare.IsPrefix(file.Name, words[0], loose) ? 0 : 1, file));
                    if (best.Count > 400) best = Best();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return stop.IsCancellationRequested ? [] : Best().Select(b => b.File).ToList();

        List<(int Rank, FoundFile File)> Best() => best.OrderBy(b => b.Rank).ThenByDescending(b => b.File.Changed).Take(most).ToList();
    }
}
