using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class MenuTests
{
    [Theory]
    [InlineData("&Abrir…\tCtrl+A", "Abrir…", "Ctrl+A")]
    [InlineData("Salir", "Salir", "")]
    [InlineData("Cortar && pegar", "Cortar & pegar", "")]
    public void Marks_and_shortcuts_are_split(string text, string name, string keys) => Assert.Equal((name, keys), NativeMenu.Clean(text));

    [Fact]
    public void Lines_never_start_end_or_repeat()
    {
        var a = new MenuEntry("A");
        var b = new MenuEntry("B");
        Assert.Equal([a, MenuEntry.Line, b], MenuEntry.Tidy([MenuEntry.Line, a, MenuEntry.Line, MenuEntry.Line, b, MenuEntry.Line]));
        Assert.Empty(MenuEntry.Tidy([MenuEntry.Line]));
    }

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", false, AppKind.Browser)]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", true, AppKind.Other)]
    [InlineData(@"C:\Windows\explorer.exe", false, AppKind.Explorer)]
    [InlineData(@"C:\Windows\System32\cmd.exe", false, AppKind.Terminal)]
    [InlineData(@"C:\Program Files\Notepad++\notepad++.exe", false, AppKind.Other)]
    public void Each_program_gets_the_menus_that_suit_it(string path, bool isApp, AppKind kind) => Assert.Equal(kind, AppKinds.Of(path, isApp));

    [Fact]
    public void The_bar_only_hides_in_full_screen_unless_changed() => Assert.Equal(DockSettings.InFullScreen, new DockSettings().BarHides);
}

public class TopBarTests : TempFolder
{
    [Fact]
    public void What_is_chosen_for_the_bar_is_kept()
    {
        var file = Path.Combine(Root, "dock.json");
        DockSettings.Change(file, s => (s.TopSize, s.TopClear, s.TopColor, s.TopSpace, s.BarHides, s.LogoStamp, s.HiddenIndicators) = (99, 20, DockSettings.Dark, DockSettings.Wide, DockSettings.Never, 5, ["Buscar"]));
        var read = DockSettings.Load(file);
        Assert.Equal((DockSettings.LargestTop, 20, "oscuro", "amplio", "nunca", 5L), (read.TopTall, read.TopClear, read.TopColor, read.TopSpace, read.BarHides, read.LogoStamp!.Value));
        Assert.Equal(["Buscar"], read.HiddenIndicators);
    }

    [Theory]
    [InlineData(null, null, "programa")]
    [InlineData(null, 5L, "imagen")] // quien ya había puesto la suya la conserva
    [InlineData("axentra", 5L, "axentra")]
    [InlineData("imagen", null, "programa")]
    [InlineData("otra", null, "programa")]
    public void The_bar_shows_the_icon_of_the_app_unless_changed(string? logo, long? stamp, string shown) => Assert.Equal(shown, new DockSettings { Logo = logo, LogoStamp = stamp }.ShownLogo);
}
