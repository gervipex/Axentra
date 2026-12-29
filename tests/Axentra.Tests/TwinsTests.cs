using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class TwinsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("repetidos").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private string Make(string name, int seed, int bytes = 3 << 20, int change = -1)
    {
        var path = Path.GetFullPath(Path.Combine(_root, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var data = new byte[bytes];
        new Random(seed).NextBytes(data);
        if (change >= 0) data[change] ^= 1;
        File.WriteAllBytes(path, data);
        return path;
    }

    private IReadOnlyList<TwinGroup> Find() => Twins.Find([_root], (_, _) => { }, CancellationToken.None);

    [Fact]
    public void Finds_the_same_content_whatever_the_name()
    {
        Make("a/viaje.mp4", 1);
        Make("b/otro nombre.mp4", 1);
        Make("b/viaje.mp4", 2);
        Make("c/viaje.mp4", 1, change: 3 << 19); // el mismo principio y final, y un solo dato distinto en medio
        var group = Assert.Single(Find());
        Assert.Equal(["otro nombre.mp4", "viaje.mp4"], group.Copies.Select(c => c.Name).Order());
        Assert.Equal(3 << 20, group.Extra);
    }

    [Fact]
    public void Leaves_programs_games_and_small_files_alone()
    {
        foreach (var place in new[] { "x", "My Games/uno", "proyecto/node_modules", ".oculta" }) Make($"{place}/foto.png", 1);
        Make("programa/foto.png", 1); Make("programa/motor.dll", 9, 10);
        Make("y/nota.pdf", 3, 1000); Make("z/nota.pdf", 3, 1000);
        Make("y/datos.sav", 4); Make("z/datos.sav", 4);
        Assert.Empty(Find());
    }

    [Fact]
    public void The_best_placed_goes_first_and_only_obvious_copies_are_marked()
    {
        var old = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        TwinCopy copy(string folder, string name, int day) => new(Path.Combine(folder, name), old.AddDays(day), old);
        var group = new TwinGroup(5, Twins.Order([copy(downloads, "foto.jpg", 0), copy("/fotos", "foto (1).jpg", 1), copy("/fotos", "foto.jpg", 2), copy("/viaje", "foto.jpg", 3)]));
        Assert.Equal([2, 3, 1, 0], group.Copies.Select(c => (c.Created - old).Days));
        Assert.Equal([false, false, true, true], group.Copies.Select(c => Twins.IsSpare(group, c)));
    }

    [Theory]
    [InlineData("foto (1).jpg", true)]
    [InlineData("foto - copia.jpg", true)]
    [InlineData("foto - Copy.jpg", true)]
    [InlineData("Copia de foto.jpg", true)]
    [InlineData("fotocopias.pdf", false)]
    [InlineData("foto (2025) final.jpg", false)]
    public void Knows_the_names_of_copies(string name, bool isCopy) => Assert.Equal(isCopy, Twins.IsNamedCopy(name));

    [Fact]
    public void Never_removes_the_last_one_nor_one_that_has_changed()
    {
        var paths = new[] { Make("a/v.mp4", 1), Make("b/v.mp4", 1), Make("c/v.mp4", 1) };
        var group = Assert.Single(Find());
        TwinCopy of(int i) => group.Copies.Single(c => c.Path == paths[i]);
        Assert.Empty(Twins.Removable(group, group.Copies.ToList()));
        Assert.Equal(2, Twins.Removable(group, [of(1), of(2)]).Count);
        File.AppendAllText(paths[1], "x");
        Assert.Equal([of(2)], Twins.Removable(group, [of(1), of(2)]));
        File.Delete(paths[0]); // la que se quedaba ya no está
        Assert.Empty(Twins.Removable(group, [of(1), of(2)]));
    }

    [Fact]
    public void Can_be_stopped()
    {
        Make("a/v.mp4", 1);
        Assert.Throws<OperationCanceledException>(() => Twins.Find([_root], (_, _) => { }, new(true)));
    }
}
