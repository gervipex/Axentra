using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class CopiedTests
{
    private static CopiedItem Words(string text) => new() { Text = text };
    private static CopiedItem Photo(int size, byte first) { var image = new byte[size]; image[0] = first; return new() { Image = image }; }

    [Fact]
    public void Lo_repetido_sube_arriba_sin_salir_dos_veces()
    {
        var list = new CopiedList();
        foreach (var text in new[] { "uno", "dos", "uno" }) list.Add(Words(text));
        Assert.Equal(["uno", "dos"], list.Items.Select(i => i.Text));
        list.Remove(list.Items[0]);
        Assert.Equal(["dos"], list.Items.Select(i => i.Text));
        list.Clear();
        Assert.Empty(list.Items);
    }

    [Fact]
    public void No_guarda_mas_de_lo_que_toca()
    {
        var list = new CopiedList();
        for (var i = 0; i < 30; i++) list.Add(Words($"texto {i}"));
        Assert.Equal(CopiedList.Most, list.Items.Count);
        Assert.Equal("texto 29", list.Items[0].Text);
        for (byte i = 0; i < 8; i++) list.Add(Photo(100, i));
        Assert.Equal(CopiedList.MostImages, list.Items.Count(i => i.Image is not null));
        list.Add(Photo(CopiedList.MostBytes - 150, 9));
        Assert.Equal(2, list.Items.Count(i => i.Image is not null));
    }

    [Fact]
    public void El_titulo_cabe_en_una_linea()
    {
        Assert.Equal("Hola, qué tal", Words("\r\n  Hola,\n\tqué   tal \n").Title);
        Assert.True(Words(new('a', 5000)).Title.Length <= 160);
        Assert.Equal("Imagen", Photo(10, 1).Title);
        Assert.Equal("carta.pdf", new CopiedItem { Files = ["carta.pdf"] }.Title);
        Assert.Equal("a.txt y 2 más", new CopiedItem { Files = ["a.txt", "b.txt", "c.txt"] }.Title);
        Assert.False(Words("a").IsSame(Photo(10, 1)));
        Assert.False(new CopiedItem { Files = ["a"] }.IsSame(new() { Files = ["b"] }));
    }

    [Fact]
    public void Los_archivos_van_como_los_espera_Windows()
    {
        var block = CopiedWatch.FileBlock([@"C:\a.txt", @"C:\b.txt"]);
        Assert.Equal(20, BitConverter.ToInt32(block, 0));
        Assert.Equal(1, BitConverter.ToInt32(block, 16));
        Assert.Equal("C:\\a.txt\0C:\\b.txt\0\0", System.Text.Encoding.Unicode.GetString(block, 20, block.Length - 20));
    }

    [Theory]
    [InlineData(40, 10, 10, 32, 0, 0, 440L, 40)]
    [InlineData(40, 10, -10, 32, 3, 0, 452L, 52)]
    [InlineData(124, 10, 10, 32, 3, 0, 524L, 124)]
    [InlineData(40, 10, 10, 8, 0, 0, 1184L, 1064)]
    [InlineData(40, 10, 10, 32, 0, 0, 439L, null)]
    [InlineData(40, 10, 10, 32, 5, 0, 9999L, null)]
    [InlineData(40, 0, 10, 32, 0, 0, 9999L, null)]
    [InlineData(40, int.MaxValue, int.MaxValue, 32, 0, 0, 9999L, null)]
    public void Se_sabe_donde_empiezan_los_puntos(int header, int width, int height, int bits, int compression, int colors, long size, int? start) =>
        Assert.Equal(start, WindowPicture.PixelsAt(header, width, height, bits, compression, colors, size));

    [Fact]
    public void Un_programa_con_varios_canales_es_una_sola_fila()
    {
        var apps = Volume.Group([new("", 1, false, false), new(@"C:\web.exe", 1, false, false), new(@"C:\WEB.exe", 0.3f, false, true), new(@"C:\musica.exe", 0.5f, true, true)], p => p.Contains("web", StringComparison.OrdinalIgnoreCase) ? "Navegador" : "Música");
        Assert.Equal(["Música", "Navegador", Volume.WindowsSounds], apps.Select(a => a.Name));
        Assert.Equal((30, false, true), (apps[1].Percent, apps[1].Muted, apps[1].IsSounding));
        Assert.Equal((50, true), (apps[0].Percent, apps[0].Muted));
    }

    [Fact]
    public void Se_sabe_quien_ha_abierto_un_programa()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c pause") { RedirectStandardInput = true, UseShellExecute = false })!;
        try { Assert.Equal(Environment.ProcessId, ProcessService.ParentOf(child.Id)); }
        finally { child.Kill(); }
        Assert.Equal(0, ProcessService.ParentOf(int.MaxValue - 3));
    }
}
