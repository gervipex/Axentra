using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Axentra.Core;

public sealed record City(string Name, string Country, double Latitude, double Longitude)
{
    /// <summary>Nombre del país en español, como el resto del programa.</summary>
    public string CountryName
    {
        get
        {
            try { return new RegionInfo(Country).DisplayName; }
            catch (ArgumentException) { return Country; }
        }
    }
}

/// <summary>Ciudades de más de 15 000 habitantes, de la mayor a la menor. Van dentro del programa: buscar no envía nada. Datos de GeoNames (CC BY 4.0).</summary>
public sealed class Cities
{
    private readonly List<(City City, string[] Names)> _all = [];

    public Cities()
    {
        using var packed = typeof(Cities).Assembly.GetManifestResourceStream("ciudades.gz")!;
        using var reader = new StreamReader(new GZipStream(packed, CompressionMode.Decompress));
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split('|');
            var city = new City(parts[0], parts[1], double.Parse(parts[2], CultureInfo.InvariantCulture), double.Parse(parts[3], CultureInfo.InvariantCulture));
            _all.Add((city, [Plain(city.Name), .. parts[4].Split(',', StringSplitOptions.RemoveEmptyEntries)]));
        }
    }

    /// <summary>Las que empiezan por lo escrito, sin mirar tildes ni mayúsculas. El nombre propio va antes que los de otros idiomas.</summary>
    public IReadOnlyList<City> Find(string text, int most)
    {
        var wanted = Plain(text.Trim());
        if (wanted.Length < 2) return [];
        return _all.Where(c => c.Names.Any(n => n.StartsWith(wanted, StringComparison.Ordinal)))
            .OrderByDescending(c => c.Names.Contains(wanted)).Take(most).Select(c => c.City).ToList();
    }

    private static string Plain(string text) =>
        string.Concat(text.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
}

public enum Sky { Clear, Partly, Cloudy, Fog, Rain, Snow, Storm }

public sealed record WeatherDay(DateOnly Date, Sky Sky, int Highest, int Lowest);
public sealed record WeatherNow(Sky Sky, bool IsDay, int Degrees, int FeelsLike, int Humidity, IReadOnlyList<WeatherDay> Days);

/// <summary>El tiempo de una ciudad, de Open-Meteo. Solo se le envía la situación de la ciudad elegida.</summary>
public sealed class WeatherService(HttpClient http)
{
    public async Task<WeatherNow> ReadAsync(City city, bool fahrenheit = false)
    {
        var place = string.Create(CultureInfo.InvariantCulture, $"latitude={city.Latitude:0.##}&longitude={city.Longitude:0.##}");
        return Parse(await http.GetStringAsync($"https://api.open-meteo.com/v1/forecast?{place}&current=temperature_2m,apparent_temperature,relative_humidity_2m,is_day,weather_code"
            + $"&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=4&timezone=auto{(fahrenheit ? "&temperature_unit=fahrenheit" : "")}"));
    }

    /// <exception cref="JsonException">La respuesta no es la esperada.</exception>
    public static WeatherNow Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        try
        {
            var (now, daily) = (document.RootElement.GetProperty("current"), document.RootElement.GetProperty("daily"));
            int Now(string name) => Round(now.GetProperty(name));
            int Day(string name, int i) => Round(daily.GetProperty(name)[i]);
            var days = daily.GetProperty("time").EnumerateArray()
                .Select((t, i) => new WeatherDay(DateOnly.Parse(t.GetString()!, CultureInfo.InvariantCulture), SkyOf(Day("weather_code", i)), Day("temperature_2m_max", i), Day("temperature_2m_min", i))).ToList();
            return new(SkyOf(Now("weather_code")), Now("is_day") == 1, Now("temperature_2m"), Now("apparent_temperature"), Now("relative_humidity_2m"), days);
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or FormatException) { throw new JsonException("El tiempo ha llegado incompleto.", e); }
    }

    private static int Round(JsonElement value) => (int)Math.Round(value.GetDouble(), MidpointRounding.AwayFromZero);

    /// <summary>Códigos de la Organización Meteorológica Mundial.</summary>
    public static Sky SkyOf(int code) => code switch
    {
        0 or 1 => Sky.Clear, 2 => Sky.Partly, 3 => Sky.Cloudy, 45 or 48 => Sky.Fog, 71 or 73 or 75 or 77 or 85 or 86 => Sky.Snow, >= 95 => Sky.Storm, >= 51 => Sky.Rain, _ => Sky.Cloudy,
    };

    public static string NameOf(Sky sky) => sky switch
    {
        Sky.Clear => "Despejado", Sky.Partly => "Algo nublado", Sky.Cloudy => "Nublado", Sky.Fog => "Niebla", Sky.Rain => "Lluvia", Sky.Snow => "Nieve", _ => "Tormenta",
    };
}
