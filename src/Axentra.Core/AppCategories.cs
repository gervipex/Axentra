using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Axentra.Core;

/// <summary>De qué va cada app, por su nombre y por la carpeta en la que está. Lo que no se reconoce no lleva categoría, y la persona puede ponérsela.</summary>
public static partial class AppCategories
{
    public const string System = "Sistema", Internet = "Internet", Leisure = "Ocio", Office = "Oficina", Games = "Juegos";
    /// <summary>En el orden en el que salen.</summary>
    public static readonly IReadOnlyList<string> All = [System, Internet, Leisure, Office, Games];

    [GeneratedRegex(@"\\(steamapps|epic games|ea games|ea sports|origin games|ubisoft game launcher\\games|riot games|gog galaxy\\games|gog games|rockstar games|xboxgames|battle\.net\\games|juegos)\\", RegexOptions.IgnoreCase)]
    private static partial Regex GameFolders();

    [GeneratedRegex(@"\b(steam|epic games|ea app|ea|origin|ubisoft connect|uplay|riot client|valorant|league of legends|battle\.net|gog galaxy|rockstar|xbox|roblox|minecraft|solitaire|solitario|fortnite|geforce now|playnite|juegos?|games?)\b|\bea sports\b", RegexOptions.IgnoreCase)]
    private static partial Regex GameNames();

    [GeneratedRegex(@"\b(chrome|chromium|edge|firefox|opera|brave|vivaldi|tor browser|navegador|browser|outlook|thunderbird|mail|correo|gmail|whatsapp|telegram|discord|slack|teams|zoom|skype|messenger|signal|meet|webex|facebook|instagram|twitter|linkedin|tiktok|reddit|pinterest|claude|chatgpt|copilot|gemini|perplexity|anydesk|teamviewer|filezilla|qbittorrent|utorrent|onedrive|google drive|dropbox|icloud|mega|vpn|phone link|enlace m[oó]vil)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InternetNames();

    [GeneratedRegex(@"\b(spotify|music|m[uú]sica|deezer|tidal|vlc|media player|reproductor|netflix|prime video|disney|hbo|max|crunchyroll|plex|kodi|youtube|twitch|photos|fotos|pel[ií]culas|movies|obs|streamlabs|audacity|itunes|apple tv|wallpaper engine|lively|wave link|voicemod|capcut|clipchamp|davinci|premiere|after effects|photoshop|lightroom|illustrator|gimp|krita|inkscape|blender|canva|figma|camera|c[aá]mara|stream deck|kindle|podcasts?|fl studio|ableton|reaper)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LeisureNames();

    [GeneratedRegex(@"\b(word|excel|powerpoint|onenote|access|publisher|project|visio|office|microsoft 365|libreoffice|openoffice|writer|calc|impress|acrobat|adobe reader|foxit|pdf|sumatra|notion|obsidian|evernote|trello|asana|todo|to do|sticky notes|notas|notepad\+\+|calendar|calendario|visual studio|code|rider|intellij|pycharm|android studio|eclipse|git|github|docker|postman|autocad|solidworks|sketchup|revit|matlab|power bi|sap|tableau|dbeaver|putty|winrar|7-zip|winzip)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OfficeNames();

    /// <summary>Vacío si no se sabe. Tarda: puede leer el acceso directo.</summary>
    public static string Of(LaunchItem item)
    {
        if (Apps.IsGame(item) || GameFolders().IsMatch(Apps.TargetOf(item.Path))) return Games;
        // Lo de Windows es del sistema, aunque se llame como otra cosa. Las que se usan para ver u oír, no.
        if (Apps.IsSystem(item)) return LeisureNames().IsMatch(item.Name) ? Leisure : InternetNames().IsMatch(item.Name) ? Internet : System;
        if (GameNames().IsMatch(item.Name)) return Games;
        if (InternetNames().IsMatch(item.Name)) return Internet;
        if (LeisureNames().IsMatch(item.Name)) return Leisure;
        return OfficeNames().IsMatch(item.Name) ? Office : "";
    }
}

/// <summary>Busca apps por su nombre, por parte de él, por sus iniciales, por el nombre de su programa o por su categoría.</summary>
public static class AppSearch
{
    /// <summary>Sin acentos ni mayúsculas.</summary>
    public static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var letter in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(letter));
        return plain.ToString();
    }

    private static readonly char[] Gaps = [' ', '-', '_', '.', '+', '(', ')', '/', '&', ':'];

    /// <summary>Cuánto se parece, de 1 a 100; 0 si no tiene que ver.</summary>
    /// <param name="search">Ya pasada por <see cref="Plain"/>.</param>
    /// <param name="file">Nombre del programa que abre, como «winword».</param>
    public static int Score(LaunchItem item, string search, string file = "", string kind = "")
    {
        if (search.Length == 0) return 1;
        var name = Plain(item.Name);
        if (name == search) return 100;
        if (name.StartsWith(search, StringComparison.Ordinal)) return 90;
        var words = name.Split(Gaps, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(search, StringComparison.Ordinal))) return 80;
        if (search.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(search, StringComparison.Ordinal)) return 70;
        if (name.Contains(search, StringComparison.Ordinal)) return 60;
        var asked = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (asked.Length > 1 && asked.All(a => name.Contains(a, StringComparison.Ordinal))) return 55;
        if (WindowsNames.Matches(item, search)) return 50;
        if (search.Length > 2 && Plain(file).Contains(search, StringComparison.Ordinal)) return 40;
        return search.Length > 2 && Plain(kind).StartsWith(search, StringComparison.Ordinal) ? 20 : 0;
    }
}
