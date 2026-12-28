using System.Globalization;
using System.Text;

namespace Axentra.Core;

/// <summary>Algo que va sobre el fondo de pantalla: si está puesto, dónde, y si se puede arrastrar.</summary>
public interface IDeskPlace
{
    bool Enabled { get; set; }
    /// <summary>No se puede arrastrar, y los clics pasan a lo que haya debajo.</summary>
    bool Locked { get; set; }
    /// <summary>Centro del borde de arriba, en píxeles del escritorio. Null hasta que se arrastra.</summary>
    int? X { get; set; }
    int? Y { get; set; }
}

public static class DeskPlace
{
    /// <summary>Donde se dejó, o en <paramref name="first"/> si no se ha movido o esa pantalla ya no está.</summary>
    public static (int X, int Y) Place(this IDeskPlace place, IReadOnlyList<ScreenRect> screens, (int X, int Y) first) =>
        place.X is { } x && place.Y is { } y && screens.Any(s => x >= s.Left && x < s.Right && y >= s.Top - 20 && y < s.Bottom - 20) ? (x, y) : first;
}

/// <summary>Una tarjeta de cristal del escritorio.</summary>
public sealed class DeskCard : IDeskPlace
{
    public bool Enabled { get; set; }
    public bool Locked { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
}

/// <summary>Lo que hay sobre el fondo de pantalla: la fecha y la hora, y las tarjetas.</summary>
public sealed class WidgetSettings : IDeskPlace
{
    public const string Cut = "cortada", Round = "redonda", Mac = "mac", DefaultColor = "#A73458";
    public const int Smallest = 40, Biggest = 260;

    public bool Enabled { get; set; }
    public bool Day { get; set; } = true;
    public bool Date { get; set; } = true;
    public bool Time { get; set; } = true;
    public bool Sky { get; set; }
    public bool Processor { get; set; }
    /// <summary>Una de las tres de arriba.</summary>
    public string Letters { get; set; } = Cut;
    public string Color { get; set; } = DefaultColor;
    /// <summary>Tamaño en tanto por ciento.</summary>
    public int Size { get; set; } = 100;
    /// <summary>De 0, del todo visible, a 90.</summary>
    public int Clear { get; set; }
    public bool Hours24 { get; set; }
    public bool Locked { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }

    /// <summary>El procesador, la memoria y el disco.</summary>
    public DeskCard Pc { get; set; } = new();
    public DeskCard Weather { get; set; } = new();
    /// <summary>Hay algo puesto en el escritorio.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsAny => Enabled || Pc.Enabled || Weather.Enabled;

    public static WidgetSettings Load(string file) => SharedFile.Load<WidgetSettings>(file);

    /// <summary>Dónde va: donde se dejó, o arriba en el centro de la principal si no se ha movido o esa pantalla ya no está.</summary>
    public (int X, int Y) Place(IReadOnlyList<ScreenRect> screens, ScreenRect primary) =>
        this.Place(screens, (primary.Left + (primary.Right - primary.Left) / 2, primary.Top + (primary.Bottom - primary.Top) / 6));

    /// <summary>SÁBADO; sin tilde con la letra cortada, que no las tiene.</summary>
    public string DayText(DateTime now)
    {
        var day = now.ToString("dddd", Spanish).ToUpper(Spanish);
        return Letters != Cut ? day : new string([.. day.Normalize(NormalizationForm.FormD).Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)]);
    }

    public static string DateText(DateTime now) => $"{now.Day}  {now.ToString("MMMM", Spanish).ToUpper(Spanish)},  {now.Year}.";
    public string TimeText(DateTime now) => Hours24 ? now.ToString("H:mm", Spanish) : now.ToString("h:mm tt", CultureInfo.InvariantCulture);

    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");
}

/// <summary>
/// La letra Anurati de este PC, por ejemplo la que trae un adorno de Rainmeter. Su autor solo la deja para uso personal y Axentra no la reparte:
/// se queda con una copia para sí, y así sigue aunque se quite Rainmeter.
/// </summary>
public static class CutLetters
{
    /// <summary>Copia la que encuentre. Devuelve si ya la tiene.</summary>
    public static bool Find(string own)
    {
        if (File.Exists(own)) return true;
        if (Places().SelectMany(Files).FirstOrDefault() is not { } found) return false;
        Keep(found, own);
        return true;
    }

    public static void Keep(string font, string own)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        File.Copy(font, own, overwrite: true);
    }

    private static IEnumerable<string> Places()
    {
        static string In(Environment.SpecialFolder folder, string path) => Path.Combine(Environment.GetFolderPath(folder), path);
        yield return In(Environment.SpecialFolder.MyDocuments, @"Rainmeter\Skins");
        yield return In(Environment.SpecialFolder.LocalApplicationData, @"Microsoft\Windows\Fonts");
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        yield return In(Environment.SpecialFolder.UserProfile, "Downloads");
    }

    public static IEnumerable<string> Files(string folder) => !Directory.Exists(folder) ? [] :
        Directory.EnumerateFiles(folder, "*anurati*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive, MaxRecursionDepth = 8 })
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".otf" or ".ttf");
}
