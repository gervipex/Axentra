using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class SpaceTests(ITestOutputHelper output)
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, int[] info);

    [Fact]
    public void Provisional()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        foreach (var root in new[] { @"C:\Program Files\Microsoft Visual Studio", @"C:\Program Files (x86)\Windows Kits", @"C:\Android", @"C:\ghcup", @"C:\hostedtoolcache", @"C:\ProgramData" })
        {
            if (!Directory.Exists(root)) continue;
            var (length, real, linked, count) = (0L, 0L, 0L, 0);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(f => f.Length >= 1 << 20).Take(1500))
            {
                count++;
                length += file.Length;
                var on = DiskUse.OnDisk(file.FullName, file.Length);
                real += on;
                try
                {
                    using var handle = File.OpenHandle(file.FullName, share: FileShare.ReadWrite | FileShare.Delete);
                    var info = new int[13];
                    if (GetFileInformationByHandle(handle, info) && info[10] > 1) linked += on - on / info[10];
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            output.WriteLine($"medida {root}: {count} archivos, miden {length >> 20} MB, ocupan {real >> 20} MB, repetido por enlaces {linked >> 20} MB, {clock.ElapsedMilliseconds} ms");
        }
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
