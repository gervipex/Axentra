using Axentra.Core;
using Xunit;

public class ActivityLogTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"axentra-{Guid.NewGuid():N}", "registro.txt");
    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_file)!, true);

    [Fact]
    public void The_same_error_again_and_again_is_written_once()
    {
        var log = new ActivityLog(_file);
        for (var i = 0; i < 50; i++) log.Write("Error al actualizar");
        log.Write("Otra cosa");
        log.Write("Error al actualizar");
        Assert.Equal(3, File.ReadAllLines(_file).Length);
    }

    [Fact]
    public void It_does_not_grow_forever_and_keeps_the_newest()
    {
        var log = new ActivityLog(_file);
        var text = new string('x', 2000);
        for (var i = 0; i < 1200; i++) log.Write($"{i} {text}");
        Assert.True(new FileInfo(_file).Length < 1_200_000);
        Assert.Contains("1199 x", File.ReadLines(_file).Last());
    }
}
