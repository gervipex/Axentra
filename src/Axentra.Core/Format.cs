namespace Axentra.Core;

public static class Format
{
    /// <summary>Hace cuánto: «ahora», «hace 5 min», «ayer» o la fecha.</summary>
    public static string Ago(DateTime then, DateTime now)
    {
        var passed = now - then;
        if (passed.TotalMinutes < 1) return "ahora";
        if (passed.TotalHours < 1) return $"hace {(int)passed.TotalMinutes} min";
        if (passed.TotalHours < 12 || then.Date == now.Date) return $"hace {(int)passed.TotalHours} h";
        return then.Date == now.Date.AddDays(-1) ? "ayer" : then.ToString("d MMM", System.Globalization.CultureInfo.GetCultureInfo("es"));
    }

    /// <summary>Cuánto ha durado algo, redondeado.</summary>
    public static string Lasting(int seconds) => seconds switch
    {
        < 50 => $"{Math.Max(1, seconds)} segundos",
        < 90 => "1 minuto",
        < 3600 => $"{Math.Round(seconds / 60.0):0} minutos",
        < 5400 => "1 hora",
        _ => $"{Math.Round(seconds / 3600.0):0} horas",
    };

    /// <summary>La hora como se escribe en español: 1:05 p. m. o 13:05. Los espacios no se parten al final de la línea.</summary>
    public static string Time(DateTime time, bool hours24) => hours24
        ? $"{time.Hour:00}:{time.Minute:00}"
        : $"{(time.Hour + 11) % 12 + 1}:{time.Minute:00}\u00a0{(time.Hour < 12 ? "a" : "p")}.\u00a0m.";

    /// <summary>La fecha y la hora de la barra, con el idioma y el orden de Windows.</summary>
    public static string BarTime(DateTime now, string style, bool hours24)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var date = style switch
        {
            DockSettings.NoDate => "",
            DockSettings.NumberDate => now.ToString("d", culture),
            DockSettings.LongDate => now.ToString("dddd", culture) is var day ? $"{char.ToUpper(day[0], culture)}{day[1..]}, {now.ToString("M", culture)}" : "",
            _ => culture.TextInfo.ToTitleCase(now.ToString("ddd d MMM", culture)),
        };
        return date.Length == 0 ? Time(now, hours24) : $"{date}   {Time(now, hours24)}";
    }

    public static string Count(int n, string singular, string plural) => $"{n} {(n == 1 ? singular : plural)}";

    public static string Bytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? $"{value:0} B" : value >= 100 ? $"{value:0} {units[unit]}" : $"{value:0.0} {units[unit]}";
    }

    public static string ByteRate(double? bytesPerSecond) => bytesPerSecond is >= 1 ? $"{Bytes((long)bytesPerSecond)}/s" : "—";

    /// <summary>Velocidad de red en bits, como la anuncian los proveedores.</summary>
    public static string BitRate(double bytesPerSecond)
    {
        var bits = Math.Max(0, bytesPerSecond) * 8;
        return bits >= 1e9 ? $"{bits / 1e9:0.0} Gbps" : bits >= 1e6 ? $"{bits / 1e6:0.0} Mbps" : $"{bits / 1e3:0} Kbps";
    }

    public static string Uptime()
    {
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        return up.TotalDays >= 1 ? $"{(int)up.TotalDays} d {up.Hours} h" : $"{up.Hours} h {up.Minutes} min";
    }
}
