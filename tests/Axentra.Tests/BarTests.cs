using System.Text;
using Axentra.Core;
using Xunit;
using Monitor = Axentra.Core.Monitor;

namespace Axentra.Tests;

public class ScreenTests
{
    [Fact]
    public void Every_window_belongs_to_the_screen_with_its_center()
    {
        var (first, second) = (new Monitor(new() { Right = 1920, Bottom = 1080 }, 1, true), new Monitor(new() { Left = -1280, Top = 100, Right = 0, Bottom = 1124 }, 1.25, false));
        ScreenRect shared = new() { Left = -200, Top = 200, Right = 900, Bottom = 900 };
        Assert.True(first.Holds(shared));
        Assert.False(second.Holds(shared));
        Assert.True(second.Contains(-1280, 100));
        Assert.False(second.Contains(0, 100));
        Assert.NotEqual(first, first with { Scale = 1.5 }); // al cambiar la escala se vuelve a colocar todo
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(Monitor.All()[0].IsPrimary);
        Assert.NotNull(Monitor.WithPointer());
    }
}

public class BarTests : TempFolder
{
    private const string Store = StoreApps.Prefix + "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App";

    [Fact]
    public void Taskbar_pins_follow_the_saved_order_and_skip_leftovers()
    {
        var links = new[] { "/p/Chrome.lnk", "/p/OBS.lnk", "/p/Viejo.lnk" };
        byte[] order = [1, .. Encoding.Unicode.GetBytes("xxOBS.lnk\0"), .. Encoding.Unicode.GetBytes("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App\0"), .. Encoding.Unicode.GetBytes("Chrome.lnk\0")];
        Assert.Equal(["/p/OBS.lnk", Store, "/p/Chrome.lnk"], TaskbarPins.Sort(links, order));
        Assert.Equal(links, TaskbarPins.Sort(links, null));
    }

    [Fact]
    public void Taskbar_pins_replace_the_automatic_ones_and_keep_what_the_person_chose()
    {
        Assert.Equal(["a", "b"], TaskbarPins.Merge(["a", "b"], null, ["z"]));
        Assert.Equal(["a", "b"], TaskbarPins.Merge(["a", "b"], ["z"], ["z"]));
        Assert.Equal(["a", "b", "mía"], TaskbarPins.Merge(["a", "b"], ["b", "mía"], ["z"]));
        Assert.Equal(["z"], TaskbarPins.Merge([], null, ["z"]));
        // Lo anclado después en Windows entra solo; lo que se quitó aquí no vuelve.
        Assert.Equal(["a", "mía", "nueva"], TaskbarPins.Update(["a", "quitada", "nueva"], ["a", "mía"], ["a", "quitada"]));
    }

    [Fact]
    public void Each_pinned_app_keeps_its_own_icon_and_its_windows()
    {
        const string proxy = @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe", chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
        static OpenWindow Open(string path, string? id = null) => new(1, "x", 1, path, null, id);
        string[] pins = [
            DockApps.KeyOf(new LinkInfo("Google Chrome.lnk", chrome, "--profile-directory=\"Default\"", "Chrome")),
            DockApps.KeyOf(new LinkInfo("Correo.lnk", proxy, "--profile-directory=Default --app-id=aaa", "Chrome._crx_aaa")),
            DockApps.KeyOf(new LinkInfo("Notas.lnk", proxy, "--profile-directory=Default --app-id=bbb", "Chrome._crx_bbb")),
            DockApps.KeyOf(new LinkInfo("Trabajo.lnk", chrome, "--profile-directory=\"Profile 1\"", "Chrome.UserData.Profile1")),
            DockApps.KeyOf(new LinkInfo("Discord.lnk", @"C:\u\Discord\Update.exe", "--processStart Discord.exe", "com.squirrel.Discord.Discord")),
            DockApps.KeyOf(new LinkInfo(Store, Store, "", null))];
        Assert.Equal(pins.Length, pins.Distinct().Count());
        var all = pins.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(pins, new[] { Open(chrome, "Chrome"), Open(chrome, "Chrome._crx_aaa"), Open(chrome, "Chrome._crx_bbb"), Open(chrome, "Chrome.UserData.Profile1"),
            Open(@"C:\u\Discord\app-1.0.9\Discord.exe"), Open(StoreApps.Prefix + "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App") }.Select(w => DockApps.KeyOf(w, all)));
        // Sin anclar, otro perfil va con el navegador; una página instalada, aparte.
        Assert.Equal(chrome, DockApps.KeyOf(Open(chrome, "Chrome.UserData.Profile2"), all));
        Assert.Equal("Chrome._crx_ccc", DockApps.KeyOf(Open(chrome, "Chrome._crx_ccc"), all));
    }

    [Fact]
    public void Windows_links_are_read_with_their_app()
    {
        const string link = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Google Chrome.lnk";
        if (!OperatingSystem.IsWindows() || !File.Exists(link)) return;
        var read = ShellLink.Read(link);
        Assert.EndsWith("chrome.exe", read.Target, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Chrome", read.AppId);
    }

    [Fact]
    public void Store_apps_are_recognised_by_folder_and_by_id()
    {
        const string family = "5319275a.whatsappdesktop_cv1g1gvanyjgm";
        Assert.Equal(family, PackageFamily.Of(Store));
        Assert.Equal(family, PackageFamily.Of(@"C:\Program Files\WindowsApps\5319275A.WhatsAppDesktop_2.24.1.0_x64__cv1g1gvanyjgm\WhatsApp.exe"));
        Assert.Null(PackageFamily.Of(@"C:\Program Files\OBS\obs64.exe"));
    }

    [Fact]
    public void Windows_colours_go_back_exactly()
    {
        var registry = new FakeRegistry();
        const string personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        registry.Set(Hive.User, personalize, "AppsUseLightTheme", 1);
        registry.Set(Hive.User, @"Software\Microsoft\Windows\DWM", "AccentColor", unchecked((int)0xFFD47800));
        var before = registry.Values.ToDictionary();
        var announced = 0;
        var colors = new WindowsColors(registry, Path.Combine(Root, "colores.json"), () => announced++);
        Assert.Equal(0x0078D4, colors.Color);
        colors.SetSystemDark(true);
        colors.SetAppsDark(false);
        Assert.True(colors.SystemIsDark);
        Assert.False(colors.AppsAreDark);
        colors.SetColor(0xC03060);
        colors.SetColorsTitles(true);
        Assert.Equal(0xC03060, colors.Color);
        colors.Restore();
        Assert.Equal(before.OrderBy(v => v.Key.ToString()), registry.Values.OrderBy(v => v.Key.ToString()));
        Assert.False(colors.HasBackup);
        Assert.True(announced >= 5);
    }

    [Fact]
    public void Update_block_is_removed_with_a_copy_and_nothing_else_is_touched()
    {
        var registry = new FakeRegistry();
        registry.Set(Hive.Machine, UpdatePolicies.Key, "TargetReleaseVersion", 1);
        registry.Set(Hive.Machine, UpdatePolicies.Key, "TargetReleaseVersionInfo", "24H2");
        registry.Set(Hive.Machine, UpdatePolicies.Key, "WUServer", "http://x");
        registry.Set(Hive.Machine, UpdatePolicies.Key + @"\AU", "NoAutoUpdate", 1);
        var before = registry.Values.ToDictionary();
        var policies = new UpdatePolicies(registry, Path.Combine(Root, "directivas.json"));
        var found = policies.Read();
        Assert.Equal(["TargetReleaseVersion", "TargetReleaseVersionInfo", "WUServer", @"AU\NoAutoUpdate"], found.Rules.Select(r => r.Name));
        Assert.False(found.IsManaged || found.LetsUserChoose || found.IsServiceOff || found.IsPaused || found.ComesBack);
        policies.Unlock();
        Assert.Empty(policies.Read().Rules);
        Assert.Empty(registry.Values);
        policies.LetUserChoose();
        Assert.True(policies.Read() is { LetsUserChoose: true, Rules.Count: 0 });
        Assert.True(policies.HasBackup);
        policies.Restore();
        Assert.Equal(before.OrderBy(v => v.Key.ToString()), registry.Values.OrderBy(v => v.Key.ToString()));
        Assert.False(policies.HasBackup);
        registry.Set(Hive.Machine, @"SOFTWARE\Microsoft\Enrollments\A", "ProviderID", "MS DM Server");
        registry.Set(Hive.Machine, @"SYSTEM\CurrentControlSet\Services\wuauserv", "Start", 4);
        registry.Set(Hive.Machine, @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseUpdatesExpiryTime", "2199-01-01T00:00:00Z");
        Assert.True(policies.Read() is { IsManaged: true, IsServiceOff: true, IsPaused: true });
    }

    [Fact]
    public void Finds_the_rules_that_windows_puts_back()
    {
        var file = Path.Combine(Root, "Registry.pol");
        File.WriteAllBytes(file, [.. "PReg"u8, 1, 0, 0, 0, .. System.Text.Encoding.Unicode.GetBytes(@"[Software\Policies\Microsoft\Windows\WindowsUpdate;NoAutoUpdate]")]);
        Assert.True(new UpdatePolicies(new FakeRegistry(), Path.Combine(Root, "d.json"), file).Read().ComesBack);
    }

    [Theory, InlineData(100, "100 Mbps"), InlineData(1000, "1 Gbps")]
    public void Cable_speed_is_readable(long speed, string text) => Assert.Equal(text, Wifi.SpeedText(speed));

    [Fact]
    public async Task Windows_answers_about_bluetooth_and_sound()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        var log = new List<string>();
        log.Add($"bluetooth={await Bluetooth.ReadAsync()}");
        log.Add($"salidas={string.Join(";", Volume.Outputs())}");
        log.Add($"cable={Wifi.Cable}");
        log.Add($"subtítulos={Desktop.LiveCaptions}");
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", log));
        // Sin antena la consulta tiene que contestar igualmente y no dar error.
        Assert.NotNull(Wifi.Cable);
    }
}

public class WeatherTests
{
    [Fact]
    public void Cities_are_found_without_accents_and_by_other_names()
    {
        var cities = new Cities();
        Assert.Equal("CO", cities.Find("bogota", 5)[0].Country);
        Assert.Equal("Medellín", cities.Find("MEDELL", 5)[0].Name);
        Assert.Equal("London", cities.Find("londres", 5)[0].Name);
        Assert.Empty(cities.Find("b", 5));
        Assert.Empty(cities.Find("xxxxxx", 5));
        Assert.Equal(3, cities.Find("san", 3).Count);
    }

    private const string Answer = """
        {"current":{"time":"2026-12-25T09:00","temperature_2m":17.5,"apparent_temperature":16.2,"relative_humidity_2m":71,"is_day":1,"weather_code":61},
         "daily":{"time":["2026-12-25","2026-12-26"],"weather_code":[95,0],"temperature_2m_max":[19.6,20.1],"temperature_2m_min":[8.4,-0.6]}}
        """;

    [Fact]
    public void The_answer_is_read_and_a_strange_one_is_rejected()
    {
        var now = WeatherService.Parse(Answer);
        Assert.Equal((Sky.Rain, true, 18, 16, 71), (now.Sky, now.IsDay, now.Degrees, now.FeelsLike, now.Humidity));
        Assert.Equal(new WeatherDay(new(2026, 12, 26), Sky.Clear, 20, -1), now.Days[1]);
        Assert.Throws<System.Text.Json.JsonException>(() => WeatherService.Parse("{\"error\":true}"));
    }

    [Fact]
    public async Task The_real_service_answers_the_same_way()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Solo en GitHub");
        using var http = new HttpClient();
        var now = await new WeatherService(http).ReadAsync(new("Bogotá", "CO", 4.61, -74.08));
        Assert.InRange(now.Degrees, -5, 35);
        Assert.Equal(4, now.Days.Count);
    }
}
