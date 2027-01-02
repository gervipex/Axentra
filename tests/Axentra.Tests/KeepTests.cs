using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

/// <summary>Los ajustes no se pueden perder: ni al actualizar, ni si el archivo está ocupado o dañado.</summary>
public sealed class KeepTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("axentra").FullName;
    private string DockFile => Path.Combine(_root, "dock.json");
    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void Options_of_an_older_version_survive_an_update()
    {
        // Lo que guardaba la 0.5.0, con todo cambiado.
        File.WriteAllText(DockFile, """{"Enabled":true,"TopBar":false,"HideTaskbar":false,"Zoom":false,"IconSize":72,"Pinned":["C:\\a.lnk"],"OriginalWallpaper":"C:\\f.jpg","YaNoExiste":3}""");
        for (var i = 0; i < 2; i++)
        {
            var saved = DockSettings.Change(DockFile, s => s.HasTaskbarPins = true);
            Assert.Equal((true, false, false, false, 72, @"C:\f.jpg"), (saved.Enabled, saved.TopBar, saved.HideTaskbar, saved.Zoom, saved.IconSize, saved.OriginalWallpaper));
            Assert.Equal(@"C:\a.lnk", Assert.Single(saved.Pinned!));
            Assert.True(saved.AllScreens); // lo nuevo llega con su valor normal
        }
    }

    [Theory]
    [InlineData("")] [InlineData("{\"Enabled\":true,")] [InlineData("null")] [InlineData("\0\0\0\0")]
    public void A_damaged_file_falls_back_to_its_copy(string damage)
    {
        DockSettings.Change(DockFile, s => (s.Enabled, s.IconSize) = (true, 64));
        DockSettings.Change(DockFile, s => s.Zoom = false);
        File.WriteAllText(DockFile, damage);
        Assert.Equal((true, 64), (DockSettings.Load(DockFile).Enabled, DockSettings.Load(DockFile).IconSize));
        var changed = DockSettings.Change(DockFile, s => s.TopBar = false);
        Assert.Equal((true, 64, false), (changed.Enabled, changed.IconSize, changed.TopBar));
        Assert.Equal(64, SharedFile.Read<DockSettings>(DockFile + ".copia")!.IconSize); // lo dañado no pisa la copia
    }

    [Fact]
    public void A_missing_file_comes_back_from_its_copy()
    {
        DockSettings.Change(DockFile, s => s.IconSize = 64);
        DockSettings.Change(DockFile, s => s.Zoom = false);
        File.Delete(DockFile);
        Assert.Equal(64, DockSettings.Load(DockFile).IconSize);
    }

    [Fact]
    public void A_busy_file_is_waited_for_and_never_replaced_by_defaults()
    {
        DockSettings.Change(DockFile, s => (s.Enabled, s.IconSize) = (true, 64));
        var busy = new FileStream(DockFile, FileMode.Open, FileAccess.Read, FileShare.None);
        // Un hilo propio: con todas las pruebas a la vez, el de Task.Run puede tardar segundos en empezar.
        var release = new Thread(() => { Thread.Sleep(200); busy.Dispose(); });
        release.Start();
        Assert.Equal(64, DockSettings.Change(DockFile, s => s.Zoom = false).IconSize);
        release.Join();

        using (new FileStream(DockFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => DockSettings.Change(DockFile, s => s.Zoom = true));
            var unread = AppSettings.Load(DockFile);
            Assert.True(unread.IsUnread);
            Assert.ThrowsAny<IOException>(() => unread.Save(DockFile));
        }
        Assert.Equal((true, 64, false), (DockSettings.Load(DockFile).Enabled, DockSettings.Load(DockFile).IconSize, DockSettings.Load(DockFile).Zoom));
    }

    [Fact]
    public void Uninstalled_apps_are_told_apart_from_unplugged_disks()
    {
        var app = Path.Combine(_root, "app.exe");
        File.WriteAllText(app, "");
        Assert.False(Apps.IsGone(app));
        File.Delete(app);
        Assert.True(Apps.IsGone(app));
        Assert.False(Apps.IsGone(@"\\servidor\apps\app.exe"));
        if (!OperatingSystem.IsWindows()) return;
        var free = Enumerable.Range('D', 23).Select(c => $"{(char)c}:\\").First(d => !Directory.Exists(d));
        Assert.False(Apps.IsGone(free + "app.exe"));
        Assert.True(Apps.IsGone(StoreApps.Prefix + "NoExiste.Nada_1234567890abc!App"));
    }

    [Theory]
    [InlineData("Uninstall VLC", true)] [InlineData("Ayuda de WinRAR", true)] [InlineData("Release Notes", true)] [InlineData("VLC media player - reset preferences", false)]
    [InlineData("Python Manuals", false)] [InlineData("Google Chrome", false)] [InlineData("HelpDesk Pro", false)] [InlineData("Manual de usuario", true)] [InlineData("Word", false)]
    public void Extras_are_not_apps(string name, bool isExtra) => Assert.Equal(isExtra, Apps.IsExtra(new(name, $@"C:\menu\{name}.exe")));

    [Fact]
    public void Ranking_reads_what_windows_counts_and_what_axentra_opened()
    {
        var now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        const string root = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{F4E57C4B}\Count";
        var registry = new FakeRegistry();
        byte[] Data(int count, int days)
        {
            var data = new byte[72];
            BitConverter.GetBytes(count).CopyTo(data, 4);
            BitConverter.GetBytes(now.AddDays(-days).ToFileTimeUtc()).CopyTo(data, 60);
            return data;
        }
        // Con las letras corridas trece puestos: Chrome.lnk, Viejo.lnk y Calc_x!App.
        registry.Set(Hive.User, root, @"{0139Q44R}\Puebzr.yax", Data(10, 0));
        registry.Set(Hive.User, root, @"{0139Q44R}\Ivrwb.yax", Data(900, 200));
        registry.Set(Hive.User, root, "Pnyp_k!Ncc", Data(4, 30));
        var own = new AppUse();
        own.Add(@"C:\menu\Editor.lnk", now); own.Add(@"C:\barra\editor.lnk", now);
        var ranking = new AppRanking(registry, own, now);
        double Of(string path) => Math.Round(ranking.Of(new("x", path)), 2);
        Assert.Equal((10, 0, 2, 2, 0), (Of(@"C:\menu\Chrome.lnk"), Of(@"C:\menu\Viejo.lnk"), Of(StoreApps.Prefix + "Calc_x!App"), Of(@"C:\menu\Editor.lnk"), Of(@"C:\menu\Otra.lnk")));
    }

    [Fact]
    public void Launcher_shows_the_most_used_first_and_never_ends_up_empty()
    {
        var items = Enumerable.Range(0, 12).Select(i => new LaunchItem($"App {i}", $"{i}.lnk")).ToList();
        var used = LauncherSettings.Used(items, i => int.Parse(i.Path[..^4]), i => i.Path == "11.lnk", i => i.Path == "0.lnk", 40);
        Assert.Equal(["10.lnk", "9.lnk", "1.lnk", "0.lnk"], used.Take(2).Concat(used.TakeLast(2)).Select(i => i.Path));
        Assert.Equal(11, LauncherSettings.Used(items, i => i.Path == "5.lnk" ? 3 : 0, i => i.Path == "11.lnk", _ => false, 40).Count);
        Assert.Equal(["b", "a", "c"], LauncherSettings.Reorder(["b"], ["a", "b", "c"]));
    }
}

public sealed class LiveWallpaperTests
{
    [Theory]
    [InlineData(0, 0, 1920, 1080, true)] [InlineData(0, 0, 3840, 1080, true)] [InlineData(0, 0, 1920, 1040, true)]
    [InlineData(1920, 0, 3840, 1080, false)] [InlineData(100, 100, 700, 500, false)]
    public void Only_a_window_that_fills_the_screen_is_a_wallpaper(int left, int top, int right, int bottom, bool fills) =>
        Assert.Equal(fills, LiveWallpaper.Fills(new() { Left = left, Top = top, Right = right, Bottom = bottom }, new() { Right = 1920, Bottom = 1080 }));
}

public sealed class StartTests
{
    [Fact]
    public void After_a_crash_the_task_listens_for_that_program_only()
    {
        var task = System.Xml.Linq.XDocument.Parse(LogonTask.DescribeAfterCrash(@"C:\Mis cosas & más\Axentra.exe", "--dock --vuelve", @"PC\Ana"));
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var query = System.Xml.Linq.XDocument.Parse(task.Descendants(ns + "Subscription").Single().Value);
        Assert.Contains("Data='Axentra.exe'", query.Descendants("Select").Single().Value);
        Assert.Empty(task.Descendants(ns + "LogonTrigger"));
    }

    [Fact]
    public void Logon_task_is_valid_and_opens_for_one_user_only()
    {
        var task = System.Xml.Linq.XDocument.Parse(LogonTask.Describe(@"C:\Mis cosas & más\Axentra.exe", "--dock --inicio", @"PC\Ana"));
        string Of(string name) => task.Descendants().First(e => e.Name.LocalName == name).Value;
        Assert.Equal((@"C:\Mis cosas & más\Axentra.exe", @"PC\Ana", "LeastPrivilege", "false"), (Of("Command"), Of("UserId"), Of("RunLevel"), Of("DisallowStartIfOnBatteries")));
    }

    [Fact]
    public void Logon_task_can_be_created_and_removed()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && OperatingSystem.IsWindows(), "Solo en GitHub");
        const string name = "Axentra prueba";
        Assert.True(LogonTask.Set(name, Environment.ProcessPath!, "--dock"));
        Assert.True(LogonTask.Exists(name));
        LogonTask.Remove(name);
        Assert.False(LogonTask.Exists(name));
    }

    [Fact]
    public async Task Quiet_work_returns_its_result_and_its_errors()
    {
        Assert.Equal(3, await Quiet.RunAsync(() => 3));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Quiet.RunAsync<int>(() => throw new InvalidOperationException()));
    }
}

public sealed class BatteryTests
{
    private const uint System = 0x80000000, ShortTerm = 0x20000000, Relative = 0x40000000;

    [Fact]
    public void Health_compares_with_the_factory_capacity()
    {
        var battery = BatteryHealth.Sum([new() { Capabilities = System, Designed = 52000, Full = 45240, Cycles = 312 }]);
        Assert.Equal((87, 312), (battery!.Percent, battery.Cycles));
        Assert.Equal(100, BatteryHealth.Sum([new() { Capabilities = System, Designed = 50000, Full = 51500 }])!.Percent);
    }

    [Fact]
    public void Desktop_with_a_ups_has_no_battery() => Assert.Null(BatteryHealth.Sum(
        [new() { Capabilities = System | ShortTerm, Designed = 9000, Full = 9000 }, new() { Capabilities = System | Relative, Designed = 100, Full = 100 }, new() { Capabilities = System, Designed = uint.MaxValue, Full = uint.MaxValue }]));

    [Fact]
    public void Windows_answers_without_a_battery()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        BatteryHealth.Read();
    }
}

public sealed class LoginTimeTests
{
    private static readonly DateTime Login = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Splits_what_windows_and_axentra_took()
    {
        var time = LoginTime.Of(Login, Login.AddSeconds(3), Login.AddSeconds(3.5))!;
        Assert.Equal((3.5, 0.5), (time.Total, time.Own));
    }

    [Fact]
    public void Opening_the_dock_later_is_not_a_login() => Assert.Null(LoginTime.Of(Login, Login.AddHours(2), Login.AddHours(2).AddSeconds(1)));

    [Fact]
    public void Windows_tells_when_the_session_began()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        LoginTime.Now();
    }
}

public sealed class ReviewTests
{
    [Fact]
    public void Startup_warns_again_only_when_something_new_appears()
    {
        string[] many = ["a", "b", "c", "d", "e", "f", "g"];
        var first = ReviewNotes.Compare(many, null, false, false);
        Assert.Equal(ReviewState.Pending, first.State);
        var visited = ReviewNotes.Compare(many, first.Notes, false, true);
        Assert.Equal(ReviewState.Seen, visited.State);
        Assert.Equal(ReviewState.Seen, ReviewNotes.Compare(many, visited.Notes, false, false).State);
        var added = ReviewNotes.Compare([.. many, "h"], visited.Notes, false, false);
        Assert.Equal(ReviewState.Pending, added.State);
        Assert.Equal(["h"], added.New);
        // Sigue pendiente hasta que se mira, y lo que se quitó y vuelve avisa.
        Assert.Equal(ReviewState.Pending, ReviewNotes.Compare([.. many, "h"], added.Notes, false, false).State);
        var fewer = ReviewNotes.Compare(["a"], visited.Notes, true, false);
        Assert.Equal(ReviewState.Good, fewer.State);
        Assert.Equal(ReviewState.Pending, ReviewNotes.Compare(["a", "b"], fewer.Notes, true, false).State);
    }

    [Fact]
    public void Notes_are_kept_on_disk()
    {
        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        SharedFile.Change<ReviewNotes>(file, n => (n.Startup, n.Leftovers) = (["a"], 5));
        var saved = SharedFile.Load<ReviewNotes>(file);
        Assert.Equal(["a"], saved.Startup!);
        Assert.Equal((5L, null), (saved.Leftovers, saved.Privacy));
        foreach (var made in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(made);
    }

    [Fact]
    public void Amounts_warn_again_when_they_get_worse()
    {
        Assert.Equal((ReviewState.Pending, null), ReviewNotes.Compare(600, null, false, false, 600, 500));
        Assert.Equal((ReviewState.Seen, 600L), ReviewNotes.Compare(600, null, false, true, 600, 500));
        Assert.Equal((ReviewState.Seen, 600L), ReviewNotes.Compare(900, 600, false, false, 300, 500));
        Assert.Equal((ReviewState.Pending, 600L), ReviewNotes.Compare(1200, 600, false, false, 600, 500));
        Assert.Equal((ReviewState.Good, null), ReviewNotes.Compare(10, 600, true, false, -590, 500)); // limpio: la próxima vez avisa
    }
}

public sealed class TrayTests
{
    [Fact]
    public void Same_program_once_but_different_ones_stay()
    {
        var registry = new FakeRegistry();
        foreach (var (id, path) in new[] { ("1", @"C:\N\a.exe"), ("2", @"C:\N\a.exe"), ("3", @"C:\N\b.exe"), ("4", @"C:\N\c.exe") })
            registry.Set(Hive.User, $@"Control Panel\NotifyIconSettings\{id}", "ExecutablePath", path);
        var found = TrayApps.List(registry, new HashSet<string> { @"C:\N\a.exe", @"C:\N\b.exe", @"C:\N\c.exe" }, p => p.EndsWith("c.exe") ? "Panel" : "Servicio", a => true);
        Assert.Equal(["Panel", "Servicio"], found.Select(a => a.Name));
        // Sigue abierto, pero Windows ya no tiene su icono: no sale.
        Assert.Equal(["Servicio"], TrayApps.List(registry, new HashSet<string> { @"C:\N\a.exe", @"C:\N\c.exe" }, p => p.EndsWith("c.exe") ? "Panel" : "Servicio", a => !a.Path.EndsWith("c.exe")).Select(a => a.Name));
        // Uno oculto sigue oculto cuando se actualiza y cambia de carpeta.
        Assert.Equal(TrayApps.IdOf(@"C:\N\chat\app-1.0.9\Chat.exe"), TrayApps.IdOf(@"C:\N\chat\app-1.10.23\chat.exe"));
        Assert.Equal(TrayApps.IdOf(@"C:\W\nv_dispi.inf_amd64_0a1bc2d3\NVDisplay.Container.exe"), TrayApps.IdOf(@"C:\W\nv_dispi.inf_amd64_ff93ab01\NVDisplay.Container.exe"));
        Assert.NotEqual(TrayApps.IdOf(@"C:\N\a.exe"), TrayApps.IdOf(@"C:\N\b.exe"));
    }

    [Fact]
    public void Axentra_is_always_there_first_and_once()
    {
        TrayApp other = new(@"C:\N\a.exe", "Aaa", null, false), own = new(@"C:\N\Axentra.exe", "Axentra", null, true, 3);
        Assert.Equal([own, other], TrayApps.WithAxentra([other, own], @"c:\n\axentra.exe"));
        Assert.Equal(["Axentra", "Aaa"], TrayApps.WithAxentra([other], own.Path).Select(a => a.Name));
    }

    [Fact]
    public void Nvidia_shows_with_its_own_name() => Assert.Equal("NVIDIA", TrayApps.NameOf(@"C:\W\nv_dispi.inf_amd64_0a1bc2d3\Display.NvContainer\NVDisplay.Container.exe"));

    [Fact]
    public void Device_paths_get_their_letter()
    {
        (string, string)[] drives = [("C:", @"\Device\HarddiskVolume1"), ("D:", @"\Device\HarddiskVolume12")];
        Assert.Equal(@"D:\N\a.exe", NativeInfo.WithLetter(@"\Device\HarddiskVolume12\N\a.exe", drives));
        Assert.Null(NativeInfo.WithLetter(@"\Device\HarddiskVolume3\N\a.exe", drives));
    }

    [Fact]
    public void System_processes_show_their_file_without_opening_them()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows.");
        Assert.Equal(Environment.ProcessPath, NativeInfo.ImageOf(Environment.ProcessId), ignoreCase: true);
        // Es del sistema: sin permiso de administrador no se puede abrir.
        using var service = System.Diagnostics.Process.GetProcessesByName("winlogon")[0];
        Assert.EndsWith(@"\System32\winlogon.exe", NativeInfo.ImageOf(service.Id), StringComparison.OrdinalIgnoreCase);
        // Con ninguno falla, aunque no tenga archivo.
        foreach (var process in new ProcessService().Sample()) NativeInfo.ImageOf(process.Id);
    }
}

public sealed class LauncherChoiceTests
{
    private static readonly LaunchItem Settings = new("Configuración", StoreApps.Prefix + "windows.immersivecontrolpanel_cw5n1h2txyewy!App"), Snip = new("Recortes", StoreApps.Prefix + "Microsoft.ScreenSketch_8wekyb3d8bbwe!App"),
        Outlook = new("Outlook", StoreApps.Prefix + "Microsoft.OutlookForWindows_8wekyb3d8bbwe!App"), WhatsApp = new("WhatsApp", StoreApps.Prefix + "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"), Game = new("Un juego", @"C:\menu\Un juego.url");
    [Fact]
    public void Changing_style_keeps_the_dock_as_it_was()
    {
        var settings = new DockSettings { IconSize = 64, Style = DockSettings.GlassBar, MacIcons = true };
        Assert.Equal((24, false), (settings.ShownIcon, settings.StepsAside));
        settings.MacIcons = false;
        Assert.Equal(20, settings.ShownIcon); // sueltos, el tamaño de siempre
        settings.Style = DockSettings.Mac;
        Assert.Equal((64, true), (settings.ShownIcon, settings.StepsAside));
        // La barra crece con sus iconos, y un valor imposible no la rompe.
        Assert.Equal((28, 18), (new DockSettings { Style = DockSettings.GlassBar, BarSize = 5 }.BarTall, new DockSettings { Style = DockSettings.GlassBar, MacIcons = true, BarSize = 5 }.ShownIcon));
        Assert.Equal((56, 37), (new DockSettings { Style = DockSettings.GlassBar, BarSize = 900 }.BarTall, new DockSettings { Style = DockSettings.GlassBar, MacIcons = true, BarSize = 900 }.ShownIcon));
        Assert.Equal((0.36, 0.18, 1), (Math.Round(new DockSettings().BarStrength, 2), new DockSettings { BarClear = 300 }.BarStrength, new DockSettings { BarClear = -4 }.BarStrength));
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<DockSettings>("{ \"Enabled\": true, \"IconSize\": 40 }")!.IsBar); // quien ya tenía el dock se queda con él
    }

    [Fact]
    public void Each_program_shows_its_main_app_and_not_its_tools()
    {
        const string adobe = @"C:\Program Files\Adobe\Acrobat DC\Acrobat", office = @"C:\Program Files\Microsoft Office\root\Office16", game = @"D:\Juegos\Carreras";
        LaunchItem acrobat = new("Adobe Acrobat", $@"{adobe}\Acrobat.exe"), distiller = new("Adobe Acrobat Distiller", $@"{adobe}\acrodist.exe"),
            excel = new("Excel", $@"{office}\EXCEL.EXE"), word = new("Word", $@"{office}\WINWORD.EXE"), compare = new("Spreadsheet Compare", $@"{office}\DCF\SPREADSHEETCOMPARE.EXE"),
            races = new("Carreras", $@"{game}\carreras.exe"), config = new("Carreras Configuration", $@"{game}\config.exe"),
            alone = new("Console", @"C:\Program Files\Console\console.exe"), code = new("Visual Studio Code", @"C:\p\code\Code.exe"), studio = new("Visual Studio", @"C:\p\vs\devenv.exe");
        LaunchItem[] items = [acrobat, distiller, excel, word, compare, races, config, alone, code, studio];
        Assert.Equal([distiller, compare, config], Apps.Tools(items).OrderBy(i => Array.IndexOf(items, i)));
        Assert.DoesNotContain(distiller, LauncherSettings.Select(LauncherSettings.Automatic, items, [], _ => 9, _ => false, _ => false));
        Assert.Contains(distiller, LauncherSettings.Select(LauncherSettings.Automatic, items, [], _ => 9, i => i == distiller, _ => false)); // con estrella, sí
    }

    [Fact]
    public void Only_the_main_program_of_each_one_is_shown()
    {
        const string files = @"C:\Program Files", mine = @"C:\Users\x\AppData\Local";
        LaunchItem[] main = [new("Editor", $@"{files}\Marca\Editor\editor.exe"), new("Fotos", $@"{files}\Marca\Fotos\fotos.exe"), new("EaseUS Data Recovery Wizard", $@"{files}\EaseUS\drw.exe"),
            new("Discord", $@"{mine}\Discord\Update.exe"), new("Correo web", $@"{files}\Google\Chrome\chrome_proxy.exe"), new("Mapas web", $@"{files}\Google\Chrome\chrome_proxy.exe"), new("Epic Games Launcher", $@"{files}\Epic Games\launcher.exe"),
            new("Backup and Sync", $@"{files}\Nube\sync.exe")];
        LaunchItem[] rest = [new("Marca Software Update", $@"{files}\Marca\Update\asu.exe"), new("Marca Installer", $@"{files}\Marca\Setup\inst.exe"), new("Recovery", $@"{files}\Otra\rec.exe"), new("System Recovery", @"D:\r\sys.exe"),
            new("Buscar actualizaciones", $@"{files}\Java\jucheck.exe"), new("Mantener al día", $@"{files}\Otra\AutoUpdater.exe"), new("Editor (sin complementos)", $@"{files}\Marca\Editor\editor.exe")];
        Assert.Equal(rest.Select(i => i.Name).Order(), Apps.Tools([.. main, .. rest]).Select(i => i.Name).Order());
    }

    private static readonly LaunchItem[] All = [Settings, Snip, Outlook, WhatsApp, Game, .. Enumerable.Range(1, 6).Select(i => new LaunchItem($"App {i}", $@"C:\p\{i}.exe"))];

    private static IReadOnlyList<LaunchItem> Select(string mode, params string[] chosen) => LauncherSettings.Select(mode, All, chosen, i => i == Settings || i == Game || i == Outlook ? 0 : 5, _ => false, i => i == Snip);

    [Fact]
    public void Automatic_leaves_out_windows_apps_and_keeps_games()
    {
        var shown = Select(LauncherSettings.Automatic);
        Assert.Contains(Settings, shown); // la única de Windows que sale
        Assert.DoesNotContain(Snip, shown);
        Assert.DoesNotContain(Outlook, shown); // no se usa
        Assert.Contains(Game, shown);
        Assert.Contains(WhatsApp, shown);
    }

    [Fact]
    public void Installed_picked_and_everything()
    {
        Assert.Equal(All.Length - 1, Select(LauncherSettings.Installed).Count);
        Assert.Equal([Snip], Select(LauncherSettings.Picked, Snip.Path));
        Assert.Equal(All, Select(LauncherSettings.Everything));
    }

    [Fact]
    public void Windows_apps_are_named_in_spanish_and_found_either_way()
    {
        var settings = WindowsNames.Translate(Settings with { Name = "Settings" });
        Assert.Equal("Configuración", settings.Name);
        Assert.All(["conf", "configuracion", "Configuración", "settings"], s => Assert.True(WindowsNames.Matches(settings, s)));
        Assert.False(WindowsNames.Matches(settings, "fotos"));
        // El acceso del Explorador no dice adónde apunta: se conoce por su nombre.
        Assert.Equal("Explorador de archivos", WindowsNames.Translate(new("File Explorer", "/menu/File Explorer.lnk")).Name);
        var other = new LaunchItem("Settings", @"C:\p\juego\settings.exe"); // no es de Windows
        Assert.Equal(other, WindowsNames.Translate(other));
    }

    [Fact]
    public void Older_choice_is_kept()
    {
        Assert.Equal(LauncherSettings.Everything, new LauncherSettings { OnlyUsed = false }.Mode);
        Assert.Equal(LauncherSettings.Automatic, new LauncherSettings().Mode);
        Assert.Equal(LauncherSettings.Picked, new LauncherSettings { OnlyUsed = false, Shows = LauncherSettings.Picked }.Mode);
    }
}
