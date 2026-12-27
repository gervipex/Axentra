using System.Net;
using System.Security.Cryptography;
using System.Diagnostics;
using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

internal sealed class FakeRegistry : IRegistryStore
{
    public Dictionary<(Hive, string, string), object> Values { get; } = [];
    public string? FailOn { get; set; }
    public object? Get(Hive h, string p, string n) => Values.GetValueOrDefault((h, p, n));
    public void Set(Hive h, string p, string n, object v)
    {
        if (n == FailOn) throw new UnauthorizedAccessException();
        Values[(h, p, n)] = v;
    }
    public void Delete(Hive h, string p, string n) => Values.Remove((h, p, n));
    public IReadOnlyList<string> ValueNames(Hive h, string p) => Values.Keys.Where(k => k.Item1 == h && k.Item2 == p).Select(k => k.Item3).ToList();
    public IReadOnlyList<string> SubKeys(Hive h, string p) => Values.Keys.Where(k => k.Item1 == h && k.Item2.StartsWith(p + "\\"))
        .Select(k => k.Item2[(p.Length + 1)..].Split('\\')[0]).Distinct().ToList();
    public bool KeyExists(Hive h, string p) => Values.Keys.Any(k => k.Item1 == h && k.Item2 == p);
}

public abstract class TempFolder : IDisposable
{
    protected string Root { get; } = Directory.CreateTempSubdirectory("axentra-test-").FullName;
    public void Dispose() => Directory.Delete(Root, true);
    protected string Touch(string relative, int size = 10, double ageDays = 10)
    {
        var path = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        var date = DateTime.UtcNow.AddDays(-ageDays);
        File.SetCreationTimeUtc(path, date);
        File.SetLastWriteTimeUtc(path, date);
        return path;
    }
}

public class TweakTests : TempFolder
{
    private static readonly Tweak Sample = new("x", "X", "", [new(Hive.User, "p", "a", 0, 1), new(Hive.User, "p", "b", 1), new(Hive.User, "p", "c", "0", "1")]);
    private TweakService Service(IRegistryStore r) => new(r, Path.Combine(Root, "backup.json"));

    [Fact]
    public void Revert_restores_the_values_that_were_there_before()
    {
        var r = new FakeRegistry();
        r.Values[(Hive.User, "p", "a")] = 7;
        r.Values[(Hive.User, "p", "c")] = "5";
        Service(r).Apply(Sample);
        Assert.True(Service(r).IsApplied(Sample));
        Service(r).Apply(Sample); // repetir no debe machacar la copia
        Service(r).Revert(Sample); // otra instancia: la copia está en disco
        Assert.Equal(7, r.Get(Hive.User, "p", "a"));
        Assert.Null(r.Get(Hive.User, "p", "b"));
        Assert.Equal("5", r.Get(Hive.User, "p", "c"));
        Assert.False(Service(r).HasBackup(Sample));
    }

    [Fact]
    public void Revert_without_backup_uses_the_windows_default()
    {
        var r = new FakeRegistry();
        foreach (var s in Sample.Settings) r.Set(s.Hive, s.Path, s.Name, s.Value);
        Service(r).Revert(Sample);
        Assert.Equal(1, r.Get(Hive.User, "p", "a"));
        Assert.Null(r.Get(Hive.User, "p", "b"));
    }

    [Fact]
    public void A_failure_halfway_leaves_nothing_changed()
    {
        var r = new FakeRegistry { FailOn = "b" };
        Assert.Throws<UnauthorizedAccessException>(() => Service(r).Apply(Sample));
        Assert.Empty(r.Values);
    }

    [Fact]
    public void Catalog_ids_are_unique_and_machine_settings_need_admin()
    {
        var all = TweakCatalog.All.ToList();
        Assert.Equal(all.Count, all.Select(t => t.Id).Distinct().Count());
        Assert.All(all.Where(t => t.Settings.Any(s => s.Hive == Hive.Machine || s.Path.Contains("Policies"))), t => Assert.True(t.NeedsAdmin));
    }
}

public class CleanerTests : TempFolder
{
    private CleanTarget Target(string sub, string pattern = "*", bool recursive = true) =>
        new("t", "", "", () => [Path.Combine(Root, sub)], TimeSpan.FromDays(1), FilePattern: pattern, Recursive: recursive);

    [Fact]
    public void Deletes_old_files_and_keeps_recent_and_protected_ones()
    {
        var old = Touch("t/a/old.tmp", 100);
        var recent = Touch("t/a/new.tmp", 5, ageDays: 0);
        var runtime = Touch("t/.net/app/lib.dll", 50);
        Assert.Equal(new CleanResult(100, 1, 0), Cleaner.Scan(Target("t")));
        Assert.Equal(new CleanResult(100, 1, 0), Cleaner.Clean(Target("t")));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(runtime));
    }

    [Fact]
    public void Pattern_and_depth_are_respected()
    {
        Touch("t/thumbcache_1.db");
        var other = Touch("t/iconcache.db");
        var deep = Touch("t/sub/thumbcache_2.db");
        Assert.Equal(1, Cleaner.Clean(Target("t", "thumbcache_*.db", false)).Files);
        Assert.True(File.Exists(other) && File.Exists(deep));
    }

    [Fact]
    public void Never_follows_links_out_of_the_folder()
    {
        var outside = Touch("outside/important.txt");
        Directory.CreateDirectory(Path.Combine(Root, "t"));
        try { Directory.CreateSymbolicLink(Path.Combine(Root, "t", "link"), Path.Combine(Root, "outside")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Assert.Skip("Aquí no se pueden crear enlaces"); }
        Assert.Equal(0, Cleaner.Clean(Target("t")).Files);
        Assert.True(File.Exists(outside));
        Assert.Equal(0, Cleaner.Clean(Target("t/link")).Files); // tampoco si la propia raíz es un enlace
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void Missing_folder_is_not_an_error() => Assert.Equal(new CleanResult(0, 0, 0), Cleaner.Clean(Target("nope")));

    [Fact]
    public void File_in_use_is_skipped_on_windows()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Solo Windows bloquea archivos abiertos");
        var path = Touch("t/busy.tmp");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(new CleanResult(0, 0, 1), Cleaner.Clean(Target("t")));
    }
}

public class StartupTests
{
    [Fact]
    public void Toggle_uses_the_task_manager_format_and_keeps_the_entry()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var r = new FakeRegistry();
        r.Values[(Hive.User, run, "Spotify")] = "spotify.exe";
        var service = new StartupService(r, "", "");
        var entry = Assert.Single(service.List());
        Assert.True(entry.Enabled);
        service.SetEnabled(entry, false);
        Assert.False(Assert.Single(service.List()).Enabled);
        var data = Assert.IsType<byte[]>(r.Get(Hive.User, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "Spotify"));
        Assert.Equal((12, 3), (data.Length, data[0]));
        service.SetEnabled(entry, true);
        Assert.True(Assert.Single(service.List()).Enabled);
    }

    [Theory]
    [InlineData("SecurityHealth", @"%windir%\system32\SecurityHealthSystray.exe", StartupNeed.Essential)]
    [InlineData("RtkAudUService", @"""C:\Windows\System32\RtkAudUService64.exe"" -background", StartupNeed.Essential)]
    [InlineData("OneDrive", @"""C:\Users\a\AppData\Local\Microsoft\OneDrive\OneDrive.exe"" /background", StartupNeed.Keep)]
    [InlineData("Rainmeter.lnk", @"C:\Menu\Rainmeter.lnk", StartupNeed.Keep)]
    [InlineData("Wallpaper Engine", @"""D:\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe""", StartupNeed.Keep)]
    [InlineData("Steam", @"""C:\Program Files (x86)\Steam\steam.exe"" -silent", StartupNeed.Optional)]
    [InlineData("MicrosoftEdgeAutoLaunch_0A1B", @"""C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"" --no-startup-window", StartupNeed.Optional)]
    [InlineData("com.squirrel.Teams.Teams", @"C:\Teams\Update.exe --processStart ""Teams.exe""", StartupNeed.Optional)]
    [InlineData("Arranque", @"C:\Discord\Update.exe --processStart Discord.exe", StartupNeed.Optional)]
    [InlineData("Mi programa", @"""D:\Steam\otra\contabilidad.exe""", StartupNeed.Unknown)]
    [InlineData("Presetmaker", @"C:\Presetmaker\preset.exe", StartupNeed.Unknown)]
    public void Knows_what_a_startup_program_is_for(string name, string command, StartupNeed need) =>
        Assert.Equal(need, StartupAdvice.For(name, command, ProgramService.ParseCommand(command).File).Need);

    [Theory]
    [InlineData(2, true)] [InlineData(6, true)] [InlineData(3, false)] [InlineData(7, false)]
    public void Reads_states_written_by_windows(byte first, bool enabled) =>
        Assert.Equal(enabled, StartupService.IsEnabled(new byte[] { first, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
}

public class KeyboardTests
{
    private const string Path = @"SYSTEM\CurrentControlSet\Control\Keyboard Layout";

    [Fact]
    public void Writes_the_documented_windows_format()
    {
        // Ejemplo conocido: Bloq Mayús pasa a ser Control izquierdo.
        byte[] expected = [0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 0x1D, 0, 0x3A, 0, 0, 0, 0, 0];
        Assert.Equal(expected, KeyMapService.Encode(new Dictionary<ushort, ushort> { [KeyMapService.CapsLock] = KeyMapService.LeftCtrl }));
    }

    [Fact]
    public void Keeps_changes_made_by_other_programs_and_cleans_up()
    {
        var r = new FakeRegistry();
        r.Values[(Hive.Machine, Path, "Scancode Map")] = KeyMapService.Encode(new Dictionary<ushort, ushort> { [0x10] = 0x11 });
        var service = new KeyMapService(r);
        service.Set(0xE05B, KeyMapService.Disabled);
        Assert.Equal([(0x10, 0x11), (0xE05B, 0)], service.Read().OrderBy(p => p.Key).Select(p => ((int)p.Key, (int)p.Value)));
        service.Set(0xE05B, null);
        Assert.Single(service.Read());
        service.Set(0x10, null);
        Assert.Empty(r.Values);
    }

    [Fact]
    public void Ignores_damaged_data()
    {
        Assert.Empty(KeyMapService.Decode([1, 2, 3]));
        Assert.Empty(KeyMapService.Decode([0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 255, 255, 0, 0, 0, 0]));
    }
}

public class LauncherAndSettingsTests : TempFolder
{
    [Fact]
    public void Start_menu_skips_duplicates_and_uninstallers()
    {
        Touch("a/Editor.lnk"); Touch("b/sub/Editor.lnk"); Touch("b/Uninstall Editor.lnk"); Touch("b/leeme.txt");
        Assert.Equal("Editor", Assert.Single(Launcher.Scan(Path.Combine(Root, "a"), Path.Combine(Root, "b"), Path.Combine(Root, "no"))).Name);
    }

    [Fact]
    public void Settings_survive_a_damaged_file()
    {
        var file = Path.Combine(Root, "ajustes.json");
        new AppSettings { Theme = "oscuro", Pinned = ["x"] }.Save(file);
        Assert.Equal(("oscuro", "x"), (AppSettings.Load(file).Theme, AppSettings.Load(file).Pinned[0]));
        new AppSettings { Theme = "oscuro", Pinned = ["x", "y"] }.Save(file);
        File.WriteAllText(file, "{");
        Assert.Equal(("oscuro", 1), (AppSettings.Load(file).Theme, AppSettings.Load(file).Pinned.Count)); // lo de la copia
        File.WriteAllText(file + ".copia", new string('\0', 40));
        Assert.Equal("sistema", AppSettings.Load(file).Theme);
    }

    [Theory]
    [InlineData("\"C:\\a b\\x.exe\",3", "C:\\a b\\x.exe", 3)] [InlineData("C:\\x.ico", "C:\\x.ico", 0)] [InlineData("C:\\x.dll,-101", "C:\\x.dll", -101)]
    public void Reads_icon_locations(string value, string file, int index) => Assert.Equal((file, index), IconReader.ParseDisplayIcon(value));

    [Fact]
    public void Reads_a_real_icon()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Solo Windows");
        var icon = IconReader.ForPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Assert.NotNull(icon);
        Assert.Contains(icon.Pixels, b => b != 0);
    }
}

public class ProgramTests : TempFolder
{
    private static InstalledProgram P(string name, string publisher = "", string location = "") => new(name, publisher, "", null, null, "x", location, Hive.User, name);

    [Theory]
    [InlineData("\"C:\\Program Files\\A\\un.exe\" /S", "C:\\Program Files\\A\\un.exe", "/S")]
    [InlineData("C:\\Program Files\\My App\\un.exe /x", "C:\\Program Files\\My App\\un.exe", "/x")]
    [InlineData("MsiExec.exe /I{12345678-1234-1234-1234-123456789ABC}", "msiexec.exe", "/X{12345678-1234-1234-1234-123456789ABC}")]
    [InlineData("MsiExec.exe /X{12345678-1234-1234-1234-123456789ABC}", "msiexec.exe", "/X{12345678-1234-1234-1234-123456789ABC}")]
    public void Parses_uninstall_commands(string command, string file, string args) =>
        Assert.Equal(new ParsedCommand(file, args), ProgramService.ParseCommand(command, f => f == file));

    [Fact]
    public void Unquoted_path_prefers_the_file_that_exists() =>
        Assert.Equal(new ParsedCommand(@"C:\a.exe b\un.exe", "/q"), ProgramService.ParseCommand(@"C:\a.exe b\un.exe /q", f => f == @"C:\a.exe b\un.exe"));

    [Fact]
    public void Lists_visible_programs_only()
    {
        const string root = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
        var r = new FakeRegistry();
        void Add(string key, string name, object value) => r.Values[(Hive.Machine, root + key, name)] = value;
        Add("a", "DisplayName", "Editor"); Add("a", "UninstallString", "u.exe"); Add("a", "EstimatedSize", 2048); Add("a", "InstallDate", "20261215");
        Add("b", "DisplayName", "Oculto"); Add("b", "UninstallString", "u.exe"); Add("b", "SystemComponent", 1);
        Add("c", "DisplayName", "Sin desinstalador");
        var p = Assert.Single(new ProgramService(r).List());
        Assert.Equal(("Editor", 2048L * 1024, new DateOnly(2026, 12, 15)), (p.Name, p.Bytes, p.Installed));
    }

    [Theory]
    [InlineData("Mi App 2.1.0 (64-bit)", "miapp")] [InlineData("Notepad++ (x64)", "notepad")] [InlineData("7-Zip 24.08 (x64)", "7zip")]
    public void Normalizes_names(string name, string expected) => Assert.Equal(expected, LeftoverFinder.Normalize(name));

    [Fact]
    public void Finds_exact_leftovers_only()
    {
        Touch("Mi App/x"); Touch("Mi App Pro/x"); Touch("Acme/Mi App/x"); Touch("Acme/Otra/x"); Touch("Microsoft/x");
        var finder = new LeftoverFinder([Root]);
        var found = finder.Find(P("Mi App 2.0.1", "Acme"), [P("Otra", "Acme")]);
        Assert.Equal([Path.Combine(Root, "Acme", "Mi App"), Path.Combine(Root, "Mi App")], found.Order());
        Assert.Empty(finder.Find(P("Microsoft"), []));
        Assert.Empty(finder.Find(P("Mi App 2.0.1"), [P("Mi App 3.0.0")]));
    }

    [Fact]
    public void Does_not_trust_dangerous_install_locations()
    {
        Touch("Suite/A/x");
        var finder = new LeftoverFinder([Root]);
        Assert.Empty(finder.Find(P("Zeta", location: Root), []));
        Assert.Empty(finder.Find(P("Zeta", location: Path.GetPathRoot(Root)!), []));
        Assert.Empty(finder.Find(P("Zeta", location: Path.Combine(Root, "Suite", "..", "..")), []));
        // La carpeta contiene otro programa instalado.
        Assert.Empty(finder.Find(P("Zeta", location: Path.Combine(Root, "Suite")), [P("A", location: Path.Combine(Root, "Suite", "A"))]));
        Assert.Single(finder.Find(P("Zeta", location: Path.Combine(Root, "Suite")), []));
    }
}

public class ParsingTests
{
    [Fact]
    public void Reads_power_plans_in_spanish()
    {
        var plans = PowerPlans.Parse("""
            Combinaciones de energía existentes (* Activa)
            -----------------------------------
            GUID de plan de energía: 381b4222-f694-41f0-9685-ff5bb260df2e  (Equilibrado) *
            GUID de plan de energía: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (Alto rendimiento (HP))
            """);
        Assert.Equal([("Equilibrado", true), ("Alto rendimiento (HP)", false)], plans.Select(p => (p.Name, p.Active)));
    }

    [Fact]
    public void Windows_apps_hide_essentials_and_reject_odd_names()
    {
        var apps = WindowsApps.Parse("""
            [{"Name":"Microsoft.WindowsCalculator","PackageFullName":"Microsoft.WindowsCalculator_11_x64__8wekyb3d8bbwe"},
             {"Name":"Microsoft.WindowsStore","PackageFullName":"Microsoft.WindowsStore_1_x64__8wekyb3d8bbwe"},
             {"Name":"Raro","PackageFullName":"x'; Remove-Item C:"}]
            """);
        Assert.Equal("Calculadora", Assert.Single(apps).Title);
        Assert.Empty(WindowsApps.Parse(""));
    }

    [Fact]
    public void Ending_a_program_ends_all_of_it()
    {
        static ProcessSample P(int id, int parent, string path) => new(id, parent, id, path, path, path, 0, null, null, 1, false);
        ProcessSample[] all = [P(1, 0, "explorer"), P(2, 1, "chrome"), P(3, 2, "chrome"), P(4, 2, "chrome"), P(5, 3, "otro"), P(6, 1, "chrome2")];
        Assert.Equal(["1", "2 3 4", "5", "6"], ProcessGroup.Of(all).Select(g => string.Join(' ', g.Members.Select(p => p.Id))));
        if (!OperatingSystem.IsWindows()) return;
        using var shell = Process.Start(new ProcessStartInfo("cmd.exe", "/c cmd.exe /c ping -n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        Thread.Sleep(1500);
        var now = new ProcessService().Sample();
        var mine = ProcessService.Tree(now.First(p => p.Id == shell.Id), now).Where(p => p.Name == "cmd").ToList();
        Assert.Equal(2, mine.Count);
        Assert.Contains(ProcessGroup.Of(now), g => mine.All(g.Members.Contains));
        Assert.Empty(ProcessService.End(mine).Left);
        Assert.True(shell.HasExited);
        Assert.Empty(ProcessService.End(ProcessService.Tree(now.First(p => p.Id == shell.Id), now)).Left);
        Assert.DoesNotContain(new ProcessService().Sample(), p => p.Name.StartsWith("ping", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Critical_processes_are_protected() => Assert.True(ProcessService.IsCritical("LSASS") && !ProcessService.IsCritical("notepad"));
}

/// <summary>Contra el registro y el sistema de verdad; solo toca una clave propia.</summary>
public class WindowsIntegrationTests
{
    [Fact]
    public void Registry_round_trip()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Solo Windows");
        const string path = @"Software\AxentraTests";
        var r = new WindowsRegistryStore();
        try
        {
            r.Set(Hive.User, path, "n", 5);
            r.Set(Hive.User, path, "s", "hola");
            r.Set(Hive.User, path, "b", new byte[] { 3, 0 });
            Assert.Equal(5, r.Get(Hive.User, path, "n"));
            Assert.Equal("hola", r.Get(Hive.User, path, "s"));
            Assert.Equal(new byte[] { 3, 0 }, r.Get(Hive.User, path, "b"));
            r.Delete(Hive.User, path, "n");
            Assert.Null(r.Get(Hive.User, path, "n"));
            Assert.True(r.KeyExists(Hive.User, path));
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(path, false); }
    }

    [Fact]
    public async Task Reads_power_plans_from_windows()
    {
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, "powercfg.exe"))) Assert.Skip("Sin powercfg");
        Assert.Single(await PowerPlans.ListAsync(), p => p.Active);
    }

    [Fact]
    public async Task Reads_store_apps_from_windows()
    {
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe")) ||
            !Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps"))) Assert.Skip("Sin apps de Windows");
        Assert.All(await WindowsApps.ListAsync(), a => Assert.NotEmpty(a.Title));
    }

    [Fact]
    public void System_readings_make_sense()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Solo Windows");
        Assert.InRange(new SystemMonitor().CpuPercent(), 0, 100);
        Assert.InRange(SystemMonitor.Memory().Percent, 1, 100);
        Assert.Contains(new ProcessService().Sample(), p => p.Id == Environment.ProcessId);
    }
}

public class UpdateTests : TempFolder
{
    private sealed class FakeHttp(HttpStatusCode code, byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t) =>
            Task.FromResult(new HttpResponseMessage(code) { Content = new ByteArrayContent(body) });
    }

    private const string Good = "https://github.com/a/b/releases/download/v0.3.0/Axentra.exe";
    private static readonly byte[] Body = [1, 2, 3];
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Body));
    private static UpdateService Service(HttpStatusCode code = HttpStatusCode.OK) => new(new HttpClient(new FakeHttp(code, Body)), "a/b");
    private static string Json(string tag, string url = Good, string digest = "sha256:aa") =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"otro.zip"},{"name":"Axentra.exe","size":3,"digest":"{{digest}}","browser_download_url":"{{url}}"}]}""";

    [Theory]
    [InlineData("v0.3.0", true)] [InlineData("v0.10.0", true)] [InlineData("v0.2.0", false)] [InlineData("v0.1.9", false)] [InlineData("prueba", false)]
    public void Offers_only_newer_versions(string tag, bool offered) =>
        Assert.Equal(offered, Service().Parse(Json(tag), new Version(0, 2, 0, 0)) is not null);

    [Fact]
    public void Rejects_other_addresses_and_missing_fingerprints()
    {
        var current = new Version(0, 2, 0, 0);
        Assert.Null(Service().Parse(Json("v0.3.0", "https://example.com/Axentra.exe"), current));
        Assert.Null(Service().Parse(Json("v0.3.0", digest: ""), current));
    }

    [Fact]
    public async Task Private_or_empty_repository_is_explained() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(HttpStatusCode.NotFound).CheckAsync(new Version(0, 2, 0)));

    [Fact]
    public async Task Keeps_a_good_download_and_deletes_a_bad_one()
    {
        var file = Path.Combine(Root, "x");
        await Service().DownloadAsync(new(new(0, 3, 0), Good, Hash, 3), file);
        Assert.Equal(Body, File.ReadAllBytes(file));
        await Assert.ThrowsAsync<InvalidDataException>(() => Service().DownloadAsync(new(new(0, 3, 0), Good, "00", 3), file));
        Assert.False(File.Exists(file));
        await Assert.ThrowsAsync<InvalidDataException>(() => Service().DownloadAsync(new(new(0, 3, 0), Good, Hash, 2), file));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Replaces_a_program_that_is_running()
    {
        var source = Path.Combine(Environment.SystemDirectory, "ping.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(source)) Assert.Skip("Solo Windows");
        var exe = Path.Combine(Root, "app.exe");
        File.Copy(source, exe);
        using var running = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            File.WriteAllBytes(UpdateService.NewFile(exe), Body);
            UpdateService.Swap(exe);
            Assert.Equal(Body, File.ReadAllBytes(exe));
        }
        finally { running.Kill(); running.WaitForExit(); }
        await UpdateService.RemoveOldAsync(exe);
        Assert.Equal([exe], Directory.GetFiles(Root));
    }

    [Fact]
    public void Failed_swap_keeps_the_current_version()
    {
        var exe = Touch("app.exe", 7);
        Assert.Throws<FileNotFoundException>(() => UpdateService.Swap(exe));
        Assert.Equal(7, new FileInfo(exe).Length);
    }
}

public class TweakRunnerTests : TempFolder
{
    private sealed class FakeTasks : ITaskStore
    {
        public Dictionary<string, bool> States { get; } = [];
        public Task<bool?> IsEnabledAsync(string p) => Task.FromResult(States.TryGetValue(p, out var on) ? on : (bool?)null);
        public Task SetEnabledAsync(string p, bool on) { States[p] = on; return Task.CompletedTask; }
    }
    private sealed class FakeServices : IServiceControl
    {
        public List<string> Calls { get; } = [];
        public Task StopAsync(string n) { Calls.Add("stop"); return Task.CompletedTask; }
        public Task StartAsync(string n) { Calls.Add("start"); return Task.CompletedTask; }
        public Task ConfigureAsync(string n, int s) { Calls.Add($"config {s}"); return Task.CompletedTask; }
    }

    private readonly FakeRegistry _registry = new();
    private readonly FakeTasks _tasks = new();
    private readonly FakeServices _services = new();
    private TweakRunner Runner() => new(_registry, new(_registry, Path.Combine(Root, "a.json")), _tasks, _services, Path.Combine(Root, "t.json"));
    private static Tweak Get(string id) => TweakCatalog.Privacy.Single(t => t.Id == id);

    [Fact]
    public async Task Service_goes_back_to_how_it_started()
    {
        var tweak = Get("diagtrack");
        Assert.False(await Runner().IsAvailableAsync(tweak));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Runner().ApplyAsync(tweak));
        Assert.Empty(_registry.Values); // no inventa un servicio que no existe
        var s = tweak.Settings[0];
        _registry.Set(s.Hive, s.Path, s.Name, 3);
        await Runner().ApplyAsync(tweak);
        Assert.True(await Runner().IsAppliedAsync(tweak));
        await Runner().RevertAsync(tweak);
        Assert.Equal(3, _registry.Get(s.Hive, s.Path, s.Name));
        Assert.Equal(["config 4", "stop", "config 3"], _services.Calls);
    }

    [Fact]
    public async Task Only_tasks_that_were_on_are_turned_back_on()
    {
        var tweak = Get("telemetry-tasks");
        Assert.False(await Runner().IsAvailableAsync(tweak));
        _tasks.States[tweak.Tasks![0]] = true;
        _tasks.States[tweak.Tasks[1]] = false;
        Assert.False(await Runner().IsAppliedAsync(tweak));
        await Runner().ApplyAsync(tweak);
        Assert.True(await Runner().IsAppliedAsync(tweak) && Runner().HasBackup(tweak));
        await Runner().RevertAsync(tweak);
        Assert.Equal((true, false), (_tasks.States[tweak.Tasks[0]], _tasks.States[tweak.Tasks[1]]));
        Assert.False(Runner().HasBackup(tweak));
    }

    [Fact]
    public void Task_state_ignores_its_triggers()
    {
        Assert.True(WindowsTaskStore.ParseEnabled("<T><LogonTrigger><Enabled>false</Enabled></LogonTrigger><Settings><Hidden>true</Hidden></Settings></T>"));
        Assert.False(WindowsTaskStore.ParseEnabled("<T><Settings>\n<Enabled>false</Enabled></Settings></T>"));
    }

    /// <summary>En las máquinas desechables de GitHub: cambia de verdad todos los ajustes y los devuelve.</summary>
    [Fact]
    public async Task Every_setting_can_be_applied_and_reverted_on_windows()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") Assert.Skip("Solo en GitHub");
        var registry = new WindowsRegistryStore();
        var runner = new TweakRunner(registry, new(registry, Path.Combine(Root, "a.json")), new WindowsTaskStore(), new WindowsServiceControl(), Path.Combine(Root, "t.json"));
        foreach (var tweak in TweakCatalog.All)
        {
            if (!await runner.IsAvailableAsync(tweak)) { TestContext.Current.SendDiagnosticMessage($"No disponible: {tweak.Id}"); continue; }
            var before = tweak.Settings.Select(s => registry.Get(s.Hive, s.Path, s.Name)).ToList();
            var alreadyOn = await runner.IsAppliedAsync(tweak);
            try
            {
                await runner.ApplyAsync(tweak);
                Assert.True(await runner.IsAppliedAsync(tweak), tweak.Id);
                await runner.RevertAsync(tweak);
            }
            catch (Exception e) when (e is not Xunit.Sdk.XunitException) { throw new InvalidOperationException($"{tweak.Id}: {e.Message}", e); }
            // Apagarlo tiene que notarse siempre, también si ya venía activado de antes.
            Assert.False(await runner.IsAppliedAsync(tweak), tweak.Id);
            if (!alreadyOn) Assert.Equal(before, tweak.Settings.Select(s => registry.Get(s.Hive, s.Path, s.Name)));
            Assert.False(runner.HasBackup(tweak), tweak.Id);
        }
    }
}

public class PackageInfoTests : TempFolder
{
    [Theory]
    [InlineData("ms-resource:AppName", "ms-resource://App/Resources/AppName")]
    [InlineData("ms-resource:/Files/x", "ms-resource://App/Files/x")]
    [InlineData("ms-resource:Strings/x", "ms-resource://App/Strings/x")]
    [InlineData("ms-resource://Otra/x", "ms-resource://Otra/x")]
    public void Builds_resource_addresses(string text, string expected) => Assert.Equal(expected, PackageInfo.ResourceUri(text, "App"));

    [Fact]
    public void Reads_the_manifest_and_picks_a_logo()
    {
        Touch("Assets/Logo.scale-100.png"); Touch("Assets/Logo.scale-200.png"); Touch("Assets/Logo.contrast-white_targetsize-48.png"); Touch("Assets/LogoWide.png");
        File.WriteAllText(Path.Combine(Root, "AppxManifest.xml"),
            """<Package xmlns="a" xmlns:u="b"><Properties><DisplayName>P</DisplayName><PublisherDisplayName>HP Inc.</PublisherDisplayName><Logo>x.png</Logo></Properties><Applications><Application><u:VisualElements DisplayName="HP Smart" Square44x44Logo="Assets\Logo.png"/></Application></Applications></Package>""");
        var info = PackageInfo.Read(Root, "App", "App_1");
        Assert.Equal(("HP Smart", "HP Inc.", "Logo.scale-200.png"), (info.Title, info.Publisher, Path.GetFileName(info.LogoFile)));
        Assert.Null(PackageInfo.Read(Path.Combine(Root, "no"), "App", "App_1").Title);
    }
}

public class MeterTests
{
    private static ProcessSample Process(int id, int parent, long created, bool isProtected = false) =>
        new(id, parent, created, $"p{id}", $"p{id}", null, 0, null, null, 1, isProtected);

    [Fact]
    public void Process_tree_skips_protected_and_reused_parents()
    {
        var root = Process(1, 0, 100);
        ProcessSample[] all = [root, Process(2, 1, 110), Process(3, 2, 120), Process(4, 1, 50), Process(5, 1, 130, true), Process(6, 9, 140)];
        Assert.Equal([1, 2, 3], ProcessService.Tree(root, all).Select(p => p.Id));
    }

    [Fact]
    public void Rates_need_two_readings_and_never_go_negative()
    {
        var (meter, second) = (new RateMeter(), System.Diagnostics.Stopwatch.Frequency);
        Assert.Equal(0, meter.Next(1000, second));
        Assert.Equal(500, meter.Next(2000, 3 * second));
        Assert.Equal(0, meter.Next(10, 4 * second));
    }

    [Fact]
    public void Hardware_text_uses_what_windows_reports()
    {
        var info = new HardwareInfo("cpu", 0, 22, 3, "31,4 GB", "", "", "", "").With(
            """{"Cores":16,"Memory":[{"Capacity":1,"Type":35,"Speed":7467},{"Capacity":1,"Type":35,"Speed":7467}],"Graphics":["A","B",""],"Disks":[{"Name":"WD","Media":"SSD","Bus":"NVMe","Size":1024}]}""");
        Assert.Equal((16, "31,4 GB  ·  2 módulos  ·  LPDDR5  ·  7467 MT/s", "A + B"), (info.Cores, info.Memory, info.Graphics));
        Assert.StartsWith("WD (SSD NVMe, 1", info.Storage);
    }

    [Fact]
    public async Task Live_readings_work_on_windows()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Solo Windows");
        var (cores, processes, disk) = (new CoreMeter(), new ProcessService(), new DiskMeter("C:"));
        cores.Sample(); processes.Sample(); disk.Sample(); new NetworkMeter().Sample();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(Environment.ProcessorCount, cores.Sample().Count);
        var mine = processes.Sample().Single(p => p.Id == Environment.ProcessId);
        Assert.NotNull(mine.CpuPercent);
        Assert.InRange(mine.MemoryBytes, 1 << 20, 1L << 34);
        Assert.InRange(mine.Threads, 1, 10_000);
        Assert.InRange(SystemTotals.Read().Processes, 2, 100_000);
        Assert.NotNull(disk.Sample());
        var hardware = await HardwareInfo.ReadAsync(new WindowsRegistryStore());
        Assert.NotEmpty(hardware.Processor);
        Assert.InRange(hardware.Cores, 1, 1000);
    }
}

public class StuckTweakTests : TempFolder
{
    [Fact]
    public void Reverting_a_backup_that_was_already_on_uses_the_windows_default()
    {
        var registry = new FakeRegistry();
        var tweak = new Tweak("x", "", "", [new(Hive.User, "k", "v", 0, 1)]);
        registry.Set(Hive.User, "k", "v", 0);
        var service = new TweakService(registry, Path.Combine(Root, "b.json"));
        service.Apply(tweak);
        service.Revert(tweak);
        Assert.False(service.IsApplied(tweak));
    }
}

public class DockTests : TempFolder
{
    [Fact]
    public void Icons_grow_around_the_pointer_and_never_overlap()
    {
        double[] widths = [48, 48, 48, 48, 48];
        var rest = DockLayout.Place(widths, 10, 1.7, 0, 0);
        Assert.Equal([-116, -58, 0, 58, 116], rest.Select(p => p.Center));
        var zoomed = DockLayout.Place(widths, 10, 1.7, 0, 1);
        Assert.Equal(48 * 1.7, zoomed[2].Size, 3);
        Assert.True(zoomed[2].Size > zoomed[1].Size && zoomed[1].Size > zoomed[0].Size);
        for (var i = 1; i < 5; i++)
            Assert.Equal(10, zoomed[i].Center - zoomed[i].Size / 2 - (zoomed[i - 1].Center + zoomed[i - 1].Size / 2), 6);
    }

    [Fact]
    public void Settings_survive_changes_from_both_processes()
    {
        var file = Path.Combine(Root, "dock.json");
        DockSettings.Change(file, s => s.Enabled = true);
        DockSettings.Change(file, s => s.Pinned = ["a"]);
        var read = DockSettings.Load(file);
        Assert.True(read.Enabled);
        Assert.Equal(["a"], read.Pinned);
    }

    [Fact]
    public void Desktop_readings_work_on_windows()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") Assert.Skip("Solo en GitHub");
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Assert.InRange(IconReader.LargeForPath(explorer)!.Size, 48, 256);
        Assert.NotNull(IconReader.RecycleBin(false));
        Assert.Contains(Launcher.StartMenu(), i => ShellLink.Resolve(i.Path).EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        var before = Taskbar.AutoHide;
        Taskbar.AutoHide = !before;
        Assert.Equal(!before, Taskbar.AutoHide);
        Taskbar.AutoHide = before;
        Assert.Equal(before, Taskbar.AutoHide);
    }
}
