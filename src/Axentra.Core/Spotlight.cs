using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Axentra.Core;

/// <summary>Algo que se abrió desde Spotlight.</summary>
public sealed record SpotlightPast(string Name, string Path);

public sealed class SpotlightSettings
{
    public const int Most = 12;
    public const string Google = "google", Bing = "bing", Duck = "duckduckgo";
    public bool KeepsHistory { get; set; } = true;
    public List<SpotlightPast> History { get; set; } = [];
    public bool FindsFiles { get; set; } = true;
    public bool FindsWindows { get; set; } = true;
    public bool FindsPages { get; set; } = true;
    public bool FindsWeb { get; set; } = true;
    public string Engine { get; set; } = Google;
    /// <summary>Carpetas en las que busca; null, las personales.</summary>
    public List<string>? Places { get; set; }

    public void Note(string name, string path)
    {
        if (!KeepsHistory) return;
        History.RemoveAll(h => h.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        History.Insert(0, new(name, path));
        if (History.Count > Most) History.RemoveRange(Most, History.Count - Most);
    }

    /// <summary>La dirección que abre el navegador de la persona.</summary>
    public string WebFor(string search) => (Engine switch { Bing => "https://www.bing.com/search?q=", Duck => "https://duckduckgo.com/?q=", _ => "https://www.google.com/search?q=" }) + Uri.EscapeDataString(search);
}

/// <summary>Preguntas sobre el día y la hora: hoy, mañana, qué hora es, en 10 días, hace 2 semanas.</summary>
public static partial class DateAnswers
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    [GeneratedRegex(@"^(en|dentro de|hace) (\d{1,4}) (dia|semana|mes|ano)(es|s)?$")]
    private static partial Regex Distance();

    /// <summary>Null si no pregunta por eso.</summary>
    public static string? Solve(string text, DateTime now)
    {
        var asked = AppSearch.Plain(text.Trim().Trim('¿', '?'));
        string Day(DateTime day) => day.ToString("dddd d 'de' MMMM 'de' yyyy", Spanish) is var said ? char.ToUpper(said[0], Spanish) + said[1..] : "";
        if (asked is "hora" or "la hora" or "que hora es") return Hour(now);
        if (asked is "hoy" or "fecha" or "que dia es" or "que dia es hoy" or "fecha de hoy") return $"{Day(now)}, {Hour(now)}";
        if (asked is "manana" or "que dia es manana") return Day(now.AddDays(1));
        if (asked is "ayer") return Day(now.AddDays(-1));
        if (asked is "pasado manana") return Day(now.AddDays(2));
        if (Distance().Match(asked) is not { Success: true } match) return null;
        var count = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * (match.Groups[1].Value == "hace" ? -1 : 1);
        return Day(match.Groups[3].Value switch { "dia" => now.AddDays(count), "semana" => now.AddDays(7 * count), "mes" => now.AddMonths(count), _ => now.AddYears(count) });
    }

    private static string Hour(DateTime now) => $"{(now.Hour + 11) % 12 + 1}:{now.Minute:00} {(now.Hour < 12 ? "a. m." : "p. m.")}";
}

/// <summary>Cómo se llama un tipo de archivo y qué programa lo abre.</summary>
public static class FileKinds
{
    private static readonly Dictionary<string, string> Names = new[]
    {
        ("PDF", ".pdf"), ("Hoja de cálculo", ".xlsx .xls .xlsm .csv .ods"), ("Documento", ".docx .doc .odt .rtf"), ("Texto", ".txt .md .log"), ("Presentación", ".pptx .ppt .odp"),
        ("Imagen", ".jpg .jpeg .png .gif .webp .bmp .heic .svg .tif .tiff .ico"), ("Video", ".mp4 .mkv .avi .mov .wmv .webm"), ("Audio", ".mp3 .wav .flac .m4a .ogg .wma"),
        ("Comprimido", ".zip .rar .7z .gz .tar"), ("Programa", ".exe .msi .bat .cmd"), ("Acceso directo", ".lnk .url"), ("Página web", ".html .htm"), ("Código", ".cs .js .ts .py .java .cpp .c .h .css .json .xml .sql"),
    }.SelectMany(k => k.Item2.Split(' ').Select(e => (End: e, Name: k.Item1))).ToDictionary(p => p.End, p => p.Name, StringComparer.OrdinalIgnoreCase);

    public static string NameOf(string path) => Path.GetExtension(path) is { Length: > 1 } end ? Names.GetValueOrDefault(end) ?? $"Archivo {end[1..].ToUpperInvariant()}" : "Archivo";

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryStringW(uint flags, uint kind, string extension, string? verb, [Out] char[] text, ref uint length);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Openers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>El nombre del programa que lo abre; vacío si no se sabe.</summary>
    public static string OpenerOf(string path) => Path.GetExtension(path) is { Length: > 1 } end ? Openers.GetOrAdd(end, e =>
    {
        const uint friendlyName = 4;
        var text = new char[512];
        var length = (uint)text.Length;
        try { return AssocQueryStringW(0, friendlyName, e, null, text, ref length) == 0 && length > 1 ? new string(text, 0, (int)length - 1) : ""; }
        catch (Exception x) when (x is DllNotFoundException or EntryPointNotFoundException) { return ""; }
    }) : "";

    /// <summary>Hace cuánto cambió, corto: hoy, ayer, 12 dic, 3 mar 2024.</summary>
    public static string When(DateTime changed, DateTime now)
    {
        var spanish = CultureInfo.GetCultureInfo("es-CO");
        var days = (now.Date - changed.Date).Days;
        return days == 0 ? "hoy" : days == 1 ? "ayer" : changed.ToString(changed.Year == now.Year || days is > 0 and < 60 ? "d MMM" : "d MMM yyyy", spanish).Replace(".", "");
    }
}
