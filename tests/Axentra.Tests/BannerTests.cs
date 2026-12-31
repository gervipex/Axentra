using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class BannerTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"axentra-{Guid.NewGuid():N}.json");
    private readonly FakeRegistry _registry = new();

    public void Dispose() => File.Delete(_file);

    private object? Banner(string app) => _registry.Get(Hive.User, $@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\{app}", "ShowBanner");
    private void Put(string app, int value) => _registry.Set(Hive.User, $@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\{app}", "ShowBanner", value);
    private BannerNotes Notes => SharedFile.Load<BannerNotes>(_file);

    [Fact]
    public void Everything_goes_back_to_how_it_was()
    {
        Put("on", 1); Put("off", 0);
        WindowsBanners.Quiet(["new", "on", "off"], [], _file, _registry);
        Assert.All(["new", "on", "off"], a => Assert.Equal(0, Banner(a)));
        Assert.True(WindowsBanners.MayShow("new", Notes, _registry) && WindowsBanners.MayShow("on", Notes, _registry));
        Assert.False(WindowsBanners.MayShow("off", Notes, _registry)); // lo apagó la persona
        WindowsBanners.Quiet(["new", "on", "off"], [], _file, _registry); // otra vez no olvida lo de antes
        WindowsBanners.Restore(_file, _registry);
        Assert.Null(Banner("new")); Assert.Equal(1, Banner("on")); Assert.Equal(0, Banner("off"));
    }

    [Fact]
    public void Calls_and_alarms_stay_with_Windows()
    {
        WindowsBanners.Quiet(["chat", "Microsoft.WindowsAlarms_8wekyb3d8bbwe!App"], [], _file, _registry);
        Assert.Equal(0, Banner("chat"));
        Assert.Null(Banner("Microsoft.WindowsAlarms_8wekyb3d8bbwe!App"));
        WindowsBanners.Quiet(["chat"], ["chat"], _file, _registry); // ha llegado una llamada suya
        Assert.Null(Banner("chat"));
        WindowsBanners.Quiet(["chat"], [], _file, _registry);
        Assert.Null(Banner("chat"));
    }

    [Fact]
    public void What_the_person_turns_on_meanwhile_is_respected()
    {
        Put("mail", 0); Put("web", 1);
        WindowsBanners.Quiet(["web"], [], _file, _registry);
        Put("web", 2);
        WindowsBanners.Restore(_file, _registry);
        Assert.Equal(2, Banner("web"));
    }
}
