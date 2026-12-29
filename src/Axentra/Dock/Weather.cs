using Axentra.Controls;
using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>El tiempo de la ciudad elegida, el mismo para todas las barras. Pregunta cada media hora, y nada si no hay ciudad.</summary>
public sealed class Weather
{
    private static readonly TimeSpan Usual = TimeSpan.FromMinutes(30), AfterFailure = TimeSpan.FromMinutes(5);
    private readonly WeatherService _service = new(new HttpClient { Timeout = TimeSpan.FromSeconds(20) });
    private readonly DispatcherTimer _timer = new();

    public City? City { get; private set; }
    public WeatherNow? Now { get; private set; }
    public bool HasFailed { get; private set; }
    public event Action? Changed;

    public Weather() => _timer.Tick += (_, _) => _ = ReadAsync();

    public void Show(City? city)
    {
        if (city == City) return;
        (City, Now, HasFailed) = (city, null, false);
        _timer.Stop();
        Changed?.Invoke();
        if (city is not null) _ = ReadAsync();
    }

    public void Choose(City city)
    {
        DockSettings.Change(Services.DockFile, s => s.City = city);
        Show(city);
    }

    private async Task ReadAsync()
    {
        if (City is not { } city) return;
        _timer.Stop();
        // Con un juego delante no se usa la conexión: se pregunta al rato.
        if (Now is not null && DockHost.IsPlaying)
        {
            _timer.Interval = AfterFailure;
            _timer.Start();
            return;
        }
        try
        {
            var now = await _service.ReadAsync(city, RegionInfo.CurrentRegion.TwoLetterISORegionName == "US");
            if (city != City) return;
            (Now, HasFailed) = (now, false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            if (city != City) return;
            HasFailed = true;
            Services.Log.Write($"No se ha podido leer el tiempo: {e.Message}");
        }
        _timer.Interval = HasFailed ? AfterFailure : Usual;
        _timer.Start();
        Changed?.Invoke();
    }
}

public sealed class WeatherPanel : BarPanel
{
    private readonly Weather _weather;
    private readonly TextBlock _degrees = Text("", "figure"), _city = Text("", "h2"), _detail = Text("", "muted"), _message = Text("", "muted");
    private readonly StackPanel _days = new() { Spacing = 8 }, _found = new() { Spacing = 2 }, _shown = new() { Spacing = 10 }, _search = new() { Spacing = 8 };
    private readonly TextBox _box = new() { PlaceholderText = "Escribe tu ciudad" };
    private readonly Button _change = LineButton(new FineText { Text = "Cambiar de ciudad…", FontWeight = FontWeight.Medium }, "Cambiar de ciudad");
    private Cities? _cities;
    private bool _searching;
    private readonly Border _card;

    public WeatherPanel(Weather weather) : base("El tiempo", 300, TimeSpan.FromSeconds(30))
    {
        _weather = weather;
        _searching = weather.City is null;
        Avalonia.Automation.AutomationProperties.SetName(_box, "Tu ciudad");
        _search.Children.AddRange([Text("¿De qué ciudad?", "h2"), _box, _found, Text("Se busca en tu PC. Después solo se pide a Open-Meteo el tiempo de la ciudad que elijas.", "muted")]);
        var source = Small("Datos: Open-Meteo.com · Ciudades: GeoNames");
        source.Margin = new(8, 0, 8, 2);
        _card = Card(_days, 12);
        _shown.Children.AddRange([new StackPanel { Spacing = 2, Margin = new(8, 2, 8, 0), Children = { _city, _degrees, _detail, _message } }, _card, _change, source]);
        Body.Margin = new(Around);
        _search.Margin = new(4);
        Body.Children.AddRange([_search, _shown]);
        _box.TextChanged += (_, _) => Find();
        _change.Click += (_, _) => { _searching = true; Refresh(); };
        weather.Changed += Refresh;
        Closed += (_, _) => weather.Changed -= Refresh;
        Opened += (_, _) => { if (_searching) _box.Focus(); };
    }

    private void Find()
    {
        _found.Children.Clear();
        foreach (var city in (_cities ??= new()).Find(_box.Text ?? "", 6))
        {
            var button = new Button { Content = Row(Text(city.Name), Text(city.CountryName, "muted")), Classes = { "flat" }, Padding = new(10, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Avalonia.Automation.AutomationProperties.SetName(button, $"{city.Name}, {city.CountryName}");
            button.Click += (_, _) =>
            {
                _searching = false;
                _weather.Choose(city);
                Refresh();
            };
            _found.Children.Add(button);
        }
    }

    protected override void Refresh()
    {
        var wasSearching = _search.IsVisible;
        (_search.IsVisible, _shown.IsVisible) = (_searching, !_searching);
        if (_searching) { if (!wasSearching) _box.Focus(); return; }
        _city.Text = _weather.City?.Name;
        var now = _weather.Now;
        _degrees.IsVisible = _detail.IsVisible = _card.IsVisible = now is not null;
        _message.IsVisible = now is null || _weather.HasFailed;
        _message.Text = _weather.HasFailed ? "No se ha podido leer. Se vuelve a intentar en unos minutos." : "Leyendo el tiempo…";
        if (now is null) return;
        _degrees.Text = $"{now.Degrees}°";
        _detail.Text = $"{WeatherService.NameOf(now.Sky)}. Sensación de {now.FeelsLike}°, humedad {now.Humidity}\u00a0%.";
        _days.Children.Clear();
        foreach (var day in now.Days)
        {
            var name = day == now.Days[0] ? "Hoy" : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(day.Date.ToString("dddd", CultureInfo.CurrentCulture));
            var icon = Line(Icons.ForSky(day.Sky, true));
            var degrees = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { icon, new FineText { Text = $"{day.Lowest}° / {day.Highest}°", Width = 76, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center } } };
            _days.Children.Add(Row(Text(name), degrees));
        }
    }
}
