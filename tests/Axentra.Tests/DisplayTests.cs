using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class DisplayTests
{
    private static readonly ScreenMode Now = new(1920, 1080, 60);

    [Fact]
    public void Only_sizes_with_room_are_offered_and_the_rate_stays_if_it_can()
    {
        var sizes = Displays.Sizes(Now, [new(640, 480, 60), new(1280, 720, 60), new(1280, 720, 144), new(1920, 1080, 60), new(1920, 1080, 144), new(2560, 1440, 144), new(1080, 1920, 60)]);
        Assert.Equal([new(2560, 1440, 144), Now, new(1280, 720, 60)], sizes);
    }

    [Fact]
    public void With_many_sizes_the_present_one_and_those_of_the_same_shape_come_first()
    {
        ScreenMode[] all = [new(1920, 1080, 60), new(1680, 1050, 60), new(1600, 900, 60), new(1440, 900, 60), new(1366, 768, 60), new(1280, 1024, 60), new(1280, 960, 60), new(1280, 800, 60), new(1280, 720, 60)];
        var sizes = Displays.Sizes(new(1280, 1024, 60), all);
        Assert.Equal(6, sizes.Count);
        Assert.Contains(new(1280, 1024, 60), sizes);
        Assert.Contains(new(1280, 720, 60), sizes);
        Assert.Equal(new(1920, 1080, 60), sizes[0]);
    }

    [Fact]
    public void Nearly_equal_rates_are_one()
    {
        var rates = Displays.Rates(new(1920, 1080, 143), [new(1920, 1080, 144), new(1920, 1080, 143), new(1920, 1080, 60), new(1920, 1080, 59), new(1920, 1080, 30), new(1280, 720, 240)]);
        Assert.Equal([143, 60], rates.Select(r => r.Rate));
    }

    [Fact]
    public void A_screen_counts_once_however_many_outputs_could_carry_it()
    {
        static byte[] Path(int id, bool isThere)
        {
            var path = new byte[72];
            BitConverter.TryWriteBytes(path.AsSpan(20), 7L);
            BitConverter.TryWriteBytes(path.AsSpan(28), id);
            BitConverter.TryWriteBytes(path.AsSpan(60), isThere ? 1 : 0);
            return path;
        }
        Assert.Equal(2, Displays.CountTargets([.. Path(1, true), .. Path(1, true), .. Path(2, true), .. Path(3, false)]));
    }

    [Fact]
    public void The_screens_are_read_on_Windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        var screen = Core.Monitor.All()[0];
        var read = Displays.Read(screen.Device);
        Assert.NotNull(read);
        Assert.Equal(screen.Area.Width, read.Value.Now.Width);
        Assert.NotEmpty(Displays.Sizes(read.Value.Now, read.Value.All));
        Assert.InRange(Displays.Connected, 1, 16);
        _ = Displays.Now;
    }
}
