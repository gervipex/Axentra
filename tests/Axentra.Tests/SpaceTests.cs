using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class SpaceTests
{
    [Fact]
    public void Only_real_disks_are_shown()
    {
        Assert.True(LocalDisks.IsCloudName("Google Drive"));
        Assert.False(LocalDisks.IsCloudName("Juegos"));
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        // Una letra inventada, que también dice ser un disco fijo.
        void Subst(params string[] what) => System.Diagnostics.Process.Start("subst", what).WaitForExit();
        Subst("X:", Path.GetTempPath().TrimEnd('\\'));
        try
        {
            Assert.Contains(DriveInfo.GetDrives(), d => d.Name == @"X:\" && d.DriveType == DriveType.Fixed);
            var disks = LocalDisks.All().Select(d => d.Name).ToList();
            Assert.Contains(@"C:\", disks);
            Assert.DoesNotContain(@"X:\", disks);
        }
        finally { Subst("X:", "/d"); }
    }

    [Fact]
    public void Each_place_and_file_counts_as_what_it_is()
    {
        Assert.True(DiskUse.HoldsGames(@"\Program Files (x86)\Steam\steamapps\common"));
        Assert.True(DiskUse.HoldsGames(@"\Program Files\EA Games"));
        Assert.False(DiskUse.HoldsGames(@"\Program Files"));
        Assert.True(DiskUse.IsSkipped(@"\Windows"));
        Assert.False(DiskUse.IsSkipped(@"\Users\ana\Windows"));
        Assert.True(DiskUse.IsInstalled(@"\Users\ana\AppData"));
        Assert.False(DiskUse.IsInstalled(@"\Users\ana\Documents\AppData"));
        Assert.Equal(SpaceKind.Videos, DiskUse.KindOf("Viaje.MP4"));
        Assert.Equal(SpaceKind.Other, DiskUse.KindOf("sin punto"));
    }

    [Fact]
    public void A_disk_is_split_without_losing_or_repeating_anything()
    {
        var root = Directory.CreateTempSubdirectory("axentra-disco").FullName;
        void Make(string path, long bytes, bool isOld = false)
        {
            var file = Path.Combine([root, .. path.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using (var made = File.Create(file)) made.SetLength(bytes);
            if (isOld) { File.SetCreationTimeUtc(file, new(2020, 1, 1)); File.SetLastWriteTimeUtc(file, new(2020, 1, 1)); }
        }
        try
        {
            const long mb = 1 << 20;
            Make("Windows/System32/cosa.dll", 500 * mb);
            Make("Program Files/Editor/editor.exe", 300 * mb);
            Make("Program Files/EA Games/FC/datos.big", 900 * mb);
            Make("Program Files/EA Games/FC/mas/datos.big", 100 * mb);
            Make("Users/ana/Downloads/viejo.mp4", 250 * mb, isOld: true);
            Make("Users/ana/Downloads/nuevo.pdf", 10 * mb);
            Make("Users/ana/Pictures/foto.jpg", 5 * mb);
            var told = 0L;
            var report = DiskUse.Read(root, 4000 * mb, 1000 * mb, Path.Combine(root, "Users", "ana", "Downloads"), new(2026, 6, 1), read => told = read, default);
            Assert.Equal(1000 * mb, report.Kinds[SpaceKind.Games]);
            Assert.Equal(300 * mb, report.Kinds[SpaceKind.Programs]);
            Assert.Equal(250 * mb, report.Kinds[SpaceKind.Videos]);
            Assert.Equal(3000 * mb, report.Kinds.Values.Sum()); // con lo de Windows, todo lo ocupado
            Assert.Equal(["FC", "viejo.mp4"], report.Biggest.Select(b => b.Name)); // ni lo de los programas ni lo de Windows se ofrece
            Assert.True(report.Biggest[0].IsFolder);
            if (OperatingSystem.IsWindows()) Assert.Equal((250 * mb, 1), (report.Old, report.OldCount));
            Assert.True(told > 0);
            Assert.Throws<OperationCanceledException>(() => DiskUse.Read(root, 1, 0, root, DateTime.UtcNow, _ => { }, new CancellationToken(true)));
        }
        finally { Directory.Delete(root, true); }
    }
}
