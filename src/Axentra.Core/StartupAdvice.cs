using System.Text.RegularExpressions;

namespace Axentra.Core;

public enum StartupNeed
{
    /// <summary>No se conoce: Axentra no lo toca.</summary>
    Unknown,
    /// <summary>Protege el PC o hace funcionar una pieza: tiene que estar encendido.</summary>
    Essential,
    /// <summary>Solo sirve si está abierto siempre. Lo decide cada uno.</summary>
    Keep,
    /// <summary>Se puede abrir cuando haga falta.</summary>
    Optional,
}

/// <summary>Qué programas de inicio hacen falta y cuáles solo alargan el encendido.</summary>
public static partial class StartupAdvice
{
    // Se mira en este orden: lo importante gana a lo demás. Los nombres se buscan como palabras enteras.
    private static readonly (StartupNeed Need, string Reason, Regex Names)[] Rules =
    [
        Rule(StartupNeed.Essential, "protege el PC", "securityhealth", "securityhealthsystray", "windows defender", "msascuil", "avast", "avastui", "avgui", "avira", "bitdefender", "bdagent", "kaspersky", "avp", "eset", "egui", "ecmds",
            "norton", "mcafee", "mcuicnt", "malwarebytes", "mbamtray", "sophos", "panda", "psuamain", "trend micro", "f-secure", "vgtray", "riot vanguard"),
        Rule(StartupNeed.Essential, "hace funcionar el sonido", "rtkauduservice", "rtkauduservice64", "rthdvcpl", "rthdvbg", "ravcpl64", "ravbg64", "realtek", "waves", "wavessvc", "wavessvc64", "nahimic", "dolby", "sonic studio"),
        Rule(StartupNeed.Essential, "hace funcionar el panel táctil o el lápiz", "synaptics", "syntpenh", "etdctrl", "elan", "alps", "apoint", "wacom"),
        Rule(StartupNeed.Keep, "es parte de Axentra", "axentra"),
        Rule(StartupNeed.Keep, "cambia el aspecto del escritorio", "wallpaper engine", "wallpaper32", "wallpaper64", "wallpaperengine", "lively", "livelywpf", "rainmeter", "translucenttb", "startallback", "deskscapes"),
        Rule(StartupNeed.Keep, "controla el ratón, el teclado, las luces o los ventiladores", "lghub", "logi", "logioptions", "logioptionsplus", "logitech", "razer", "synapse", "steelseries", "corsair", "icue", "hyperx", "armoury", "armourycrate", "aura",
            "openrgb", "signalrgb", "fancontrol", "msi center", "msiafterburner", "afterburner", "rivatuner", "rtss", "nzxt", "glorious", "wooting", "autohotkey", "powertoys"),
        Rule(StartupNeed.Keep, "guarda copias de tus archivos", "onedrive", "onedrivesetup", "googledrivefs", "googledrivesync", "google drive", "dropbox", "icloud", "iclouddrive", "icloudservices", "megasync", "nextcloud", "synology", "backblaze", "bzbui", "acronis"),
        Rule(StartupNeed.Keep, "guarda contraseñas o protege la conexión", "1password", "bitwarden", "keepass", "keepassxc", "nordvpn", "protonvpn", "expressvpn", "surfshark", "openvpn", "openvpn-gui", "wireguard", "tailscale", "tailscale-ipn"),
        Rule(StartupNeed.Optional, "es un actualizador", "jusched", "sunjavaupdatesched", "googleupdate", "googleupdater", "adobeaamupdater", "adobeaamupdater-1", "adobe arm", "adobearm", "apple push", "applepush", "ituneshelper"),
        Rule(StartupNeed.Optional, "es una tienda de juegos", "steam", "epicgameslauncher", "eadm", "eadesktop", "ealauncher", "origin", "goggalaxy", "gog galaxy", "ubisoft", "upc", "ubisoftconnect", "battle.net", "riotclient", "riotclientservices", "overwolf", "medal", "playnite", "xbox"),
        Rule(StartupNeed.Optional, "es un chat, y sin él abierto no avisa", "discord", "discordptb", "discordcanary", "slack", "teams", "msteams", "ms-teams", "teamsmachineinstaller", "skype", "zoom", "whatsapp", "telegram", "viber", "signal", "messenger", "webex", "ciscocollabhost"),
        Rule(StartupNeed.Optional, "es un navegador", "microsoftedgeautolaunch", "googlechromeautolaunch", "msedge", "chrome", "brave", "opera", "opera gx", "vivaldi", "firefox", "yandex"),
        Rule(StartupNeed.Optional, "se abre cuando lo uses", "spotify", "spotifywebhelper", "deezer", "tidal", "ccxprocess", "adobegcinvoker", "adobegcinvoker-1.0", "adobe creative cloud", "creative cloud", "acrotray", "acrobat assistant 8.0", "utorrent", "bittorrent",
            "qbittorrent", "ccleaner", "cortana", "copilot", "notion", "figma agent", "figma_agent", "canva", "evernote", "docker desktop", "phoneexperiencehost", "grammarly", "chatgpt", "claude", "obs64", "loom", "curseforge"),
    ];

    private static (StartupNeed, string, Regex) Rule(StartupNeed need, string reason, params string[] names) =>
        (need, reason, new($@"(?<![a-z0-9])(?:{string.Join('|', names.Select(Regex.Escape))})(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

    // Algunos se abren con un programa común que recibe el nombre del de verdad.
    [GeneratedRegex(@"--processStart(?:AndWait)?\s+""?([^""\s]+)", RegexOptions.IgnoreCase)] private static partial Regex Started();

    /// <param name="name">Nombre de la entrada.</param>
    /// <param name="file">Programa que abre, si se sabe.</param>
    /// <param name="description">Cómo se llama el programa a sí mismo.</param>
    public static (StartupNeed Need, string Reason) For(string name, string command, string file = "", string description = "")
    {
        static string Bare(string path) => Regex.Replace(path[(path.LastIndexOfAny(['\\', '/']) + 1)..], @"\.(exe|lnk|url|bat|cmd)$", "", RegexOptions.IgnoreCase);
        // La carpeta no cuenta: muchos juegos y programas viven dentro de la de Steam.
        string[] texts = [Bare(name), Bare(file), description, Bare(Started().Match(command).Groups[1].Value)];
        foreach (var (need, reason, names) in Rules)
            if (texts.Any(t => names.IsMatch(t.Replace('_', ' ')) || names.IsMatch(t))) return (need, reason);
        return (StartupNeed.Unknown, "");
    }
}
