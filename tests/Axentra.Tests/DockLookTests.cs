using Xunit;
using System.Text.Json;
using Axentra.Core;

namespace Axentra.Tests;

public sealed class DockLookTests
{
    [Theory]
    [InlineData("{}", DockSettings.WhenMaximized)]
    [InlineData("""{ "HidesForWindows": false }""", DockSettings.Never)] // lo elegido antes de la 0.8.17
    [InlineData("""{ "HidesForWindows": false, "DockHides": "siempre" }""", DockSettings.Always)]
    [InlineData("""{ "DockHides": "otra cosa" }""", DockSettings.WhenMaximized)]
    public void The_old_choice_of_when_to_hide_is_kept(string saved, string expected)
    {
        var settings = JsonSerializer.Deserialize<DockSettings>(saved)!;
        Assert.Equal((expected, expected != DockSettings.Never), (settings.DockHiding, settings.StepsAside));
    }

    [Fact]
    public void Sizes_out_of_range_are_brought_back()
    {
        var wild = new DockSettings { DockAir = 900, DockEdge = -5, DockSpace = 9000, DockRound = 900, ZoomSize = 5 };
        Assert.Equal((DockSettings.MostAir, 0, 2.6, 0.5, 1.1), (wild.ShownAir, wild.ShownEdge, wild.SpaceScale, wild.RoundScale, wild.ZoomScale));
        var normal = new DockSettings();
        Assert.Equal((0, 6, 1.0, 0.38, 1.65), (normal.ShownAir, normal.ShownEdge, normal.SpaceScale, normal.RoundScale, normal.ZoomScale));
        Assert.Equal((24, 48), (normal.TraySide, new DockSettings { TrayIcon = 500 }.TraySide));
    }

    [Fact]
    public void Launcher_forgets_the_order_by_use_only_once()
    {
        var settings = new LauncherSettings { Order = ["b"], UsedOrder = ["c"] };
        settings.UseNames();
        Assert.Empty(settings.Order.Concat(settings.UsedOrder));
        settings.UsedOrder = ["a"]; // puesto a mano después
        settings.UseNames();
        Assert.Equal(["a"], settings.UsedOrder);
    }

    [Fact]
    public void Launcher_offers_to_uninstall_only_the_program_behind_the_link()
    {
        static InstalledProgram Program(string name, string location = "", string uninstall = "MsiExec.exe", string icon = "", string key = "x") => new(name, "", "", null, null, uninstall, location, Hive.Machine, key, icon);
        InstalledProgram chrome = Program("Google Chrome", @"C:\Program Files\Google\Chrome\Application"), page = Program("Correo", uninstall: @"""C:\Program Files\Google\Chrome\Application\chrome.exe"" --uninstall-app-id=abc"),
            zip = Program("7-Zip 24.08 (x64)", @"C:\Program Files\7-Zip\"), game = Program("Carreras", key: @"Uninstall\Steam App 77"), old = Program("Editor viejo", uninstall: @"""C:\Viejo\Editor\unins000.exe"""),
            icon = Program("Dibujo 5", icon: @"C:\Dibujo\d.exe,0");
        InstalledProgram[] all = [chrome, page, zip, game, old, icon];
        InstalledProgram? Owner(string name, string target, string arguments = "") => ProgramService.Owner(name, new("", target, arguments, null), all);
        Assert.Equal(chrome, Owner("Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe"));
        Assert.Equal(page, Owner("Correo web", @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe", "--profile-directory=Default --app-id=abc"));
        Assert.Null(Owner("Mapas", @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe", "--app-id=zzz")); // nunca el navegador
        Assert.Equal(zip, Owner("7-Zip File Manager", @"C:\Program Files\7-Zip\7zFM.exe"));
        Assert.Equal(game, Owner("Otro nombre", "steam://rungameid/77"));
        Assert.Equal(old, Owner("Editor", @"C:\Viejo\Editor\editor.exe"));
        Assert.Equal(icon, Owner("Dibujo", @"C:\Dibujo\d.exe"));
        Assert.Null(Owner("Suelto", @"D:\cosas\suelto.exe"));
    }

    [Fact]
    public void Recent_documents_are_only_those_the_program_opens()
    {
        (string, string)[] files = [("a.docx", @"C:\a.docx"), ("b.png", @"C:\b.png"), ("c.DOCX", @"C:\c.DOCX"), ("d.docx", @"C:\d.docx")];
        string? Opener(string extension) => extension.ToLowerInvariant() is ".docx" ? @"C:\Word.exe" : null;
        Assert.Equal(["a.docx", "c.DOCX"], RecentFiles.Of(files, Opener, @"c:\word.EXE", 2).Select(f => f.Name));
        Assert.Empty(RecentFiles.Of(files, Opener, @"C:\Paint.exe", 8));
    }
}
