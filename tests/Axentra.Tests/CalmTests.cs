using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class CalmTests
{
    private static readonly ScreenRect Whole = new() { Left = 0, Top = 0, Right = 1920, Bottom = 1080 }, Part = new() { Left = 100, Top = 100, Right = 800, Bottom = 700 };
    private const string Web = @"C:\Programas\web.exe", Mail = @"C:\Programas\correo.exe", Work = @"C:\Programas\hoja.exe";

    [Fact]
    public void Solo_cuenta_como_sin_ver_lo_minimizado_o_tapado_del_todo()
    {
        var apps = CalmRules.Group([(Work, Whole), (Web, Part), (Mail, null)]);
        Assert.Equal([(Work, false), (Web, true), (Mail, true)], apps.Select(a => (a.Path, a.IsUnseen)));
        // Con una de sus ventanas a la vista, el programa se está viendo.
        Assert.False(CalmRules.Group([(Web, Part), (Work, Whole), (Web, null)]).First(a => a.Path == Web).IsUnseen);
        Assert.False(CalmRules.Group([(Work, Part), (Web, Whole)]).First(a => a.Path == Web).IsUnseen);
    }

    [Fact]
    public void No_se_calma_lo_que_suena_lo_que_se_usa_ni_lo_elegido()
    {
        CalmApp[] apps = [new(Web, true), new(Mail, true), new(Work, true)];
        string[] Pick(string? front, string[] sounding, params string[] except) => [.. CalmRules.Pick(apps, front, sounding.ToHashSet(), new() { Except = [.. except] }, @"C:\Windows")];
        Assert.Equal([Web, Mail, Work], Pick(null, []));
        Assert.Equal([Mail], Pick(Work, [Web]));
        Assert.Equal([Web, Work], Pick(null, [], Mail.ToUpperInvariant()));
    }

    [Theory]
    [InlineData(@"C:\Programas\Google\Chrome\chrome.exe", true)]
    [InlineData(@"C:\Users\x\AppData\Roaming\Spotify\Spotify.exe", true)]
    [InlineData(@"C:\Program Files\EA Games\FC 26\FC26.exe", false)]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Juego\juego.exe", false)]
    [InlineData(@"C:\Program Files\Electronic Arts\EA Desktop\EADesktop.exe", false)]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", false)]
    [InlineData(@"C:\Program Files\EA\AC\EAAntiCheat.GameService.exe", false)]
    [InlineData(@"C:\Program Files\obs-studio\bin\64bit\obs64.exe", false)]
    [InlineData(@"C:\Juegos\Rockstar Games\RockstarLauncher.exe", false)]
    [InlineData(@"C:\Windows\explorer.exe", false)]
    [InlineData(@"C:\Program Files\Avast Software\AvastUI.exe", false)]
    [InlineData(@"C:\Axentra\Axentra.exe", false)]
    public void Los_juegos_sus_tiendas_y_lo_importante_no_se_tocan(string path, bool may) => Assert.Equal(may, CalmRules.MayCalm(path, @"C:\Windows"));

    [Fact]
    public void Windows_calma_un_programa_y_lo_devuelve_como_estaba()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c pause") { RedirectStandardInput = true, UseShellExecute = false })!;
        try
        {
            var before = child.PriorityClass;
            child.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
            Assert.True(CalmKeeper.Settle(child.Id));
            Assert.True(CalmKeeper.IsCalm(child.Id));
            Assert.False(CalmKeeper.Settle(child.Id)); // ya no está normal: no se toca dos veces
            CalmKeeper.Restore(child.Id);
            Assert.False(CalmKeeper.IsCalm(child.Id));
            child.Refresh();
            Assert.Equal(System.Diagnostics.ProcessPriorityClass.Normal, child.PriorityClass);
        }
        finally { child.Kill(); }
    }

    [Fact]
    public void La_revision_avisa_de_la_pantalla_lenta()
    {
        var found = PcCheck.Screens([(60, 144), (143, 144), (1, 60)]);
        Assert.Equal([("Pantalla 1", false), ("Pantalla 2", true)], found.Select(f => (f.Title, f.IsFine)));
        Assert.Contains("144 Hz", found[0].Detail);
        Assert.Equal("Pantalla", PcCheck.Screens([(60, 60)])[0].Title);
    }

    [Fact]
    public void La_revision_mira_la_memoria_solo_si_se_puede_cambiar()
    {
        Assert.False(PcCheck.Memory([(26, 2133), (26, 2133)], false)!.IsFine);
        Assert.True(PcCheck.Memory([(26, 3200), (26, 3200)], false)!.IsFine);
        Assert.False(PcCheck.Memory([(26, 3200)], false)!.IsFine);
        Assert.Null(PcCheck.Memory([(26, 2133)], true));
        Assert.Null(PcCheck.Memory([], false));
    }

    [Fact]
    public void La_revision_mira_el_disco_la_energia_y_el_reinicio()
    {
        const long giga = 1L << 30;
        Assert.False(PcCheck.Disk(8 * giga, 500 * giga).IsFine);
        Assert.True(PcCheck.Disk(60 * giga, 2000 * giga).IsFine);
        Assert.True(PcCheck.Disk(15 * giga, 120 * giga).IsFine);
        var saver = new PowerPlan(new("a1841308-3541-4fab-bc81-f71556f20b4a"), "Economizador", true);
        Assert.False(PcCheck.Power(saver, false)!.IsFine);
        Assert.True(PcCheck.Power(saver, true)!.IsFine);
        Assert.False(PcCheck.Uptime(TimeSpan.FromDays(20)).IsFine);
        Assert.True(PcCheck.Uptime(TimeSpan.FromHours(3)).IsFine);
    }

    [Fact]
    public void Lo_que_espera_su_turno_vuelve_a_Windows_como_estaba()
    {
        var folder = Directory.CreateTempSubdirectory("axentra-turnos").FullName;
        try
        {
            var (file, startup) = (Path.Combine(folder, "turnos.json"), Path.Combine(folder, "inicio"));
            Directory.CreateDirectory(startup);
            File.WriteAllText(Path.Combine(startup, "chat.lnk"), "");
            File.WriteAllText(Path.Combine(startup, "musica.lnk"), "");
            var service = new StartupService(new FakeRegistry(), startup, "");
            StartupEntry Find(string name) => service.List().Single(e => e.Name == name);
            DelayedStart.Set(file, service, Find("chat.lnk"), true);
            Assert.False(Find("chat.lnk").Enabled);
            Assert.Equal(["chat.lnk"], SharedFile.Load<DelayedStart>(file).Due(service.List()).Select(e => e.Name));
            // Si se vuelve a encender en Windows, ya lo abre él: no se abre dos veces.
            service.SetEnabled(Find("chat.lnk"), true);
            Assert.Empty(SharedFile.Load<DelayedStart>(file).Due(service.List()));
            service.SetEnabled(Find("chat.lnk"), false);
            Assert.Empty(DelayedStart.GiveBack(file, service));
            Assert.True(Find("chat.lnk").Enabled);
            Assert.Empty(SharedFile.Load<DelayedStart>(file).Waiting);
        }
        finally { Directory.Delete(folder, true); }
    }
}
