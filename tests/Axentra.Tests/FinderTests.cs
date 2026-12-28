using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class FinderTests
{
    [Theory]
    [InlineData("18 % de 240000", "43.200", "43200")]
    [InlineData("18% de 240.000", "43.200", "43200")]
    [InlineData("2+3*4", "14", "14")]
    [InlineData("(2+3)*4=", "20", "20")]
    [InlineData("10/4", "2,5", "2,5")]
    [InlineData("1,5 x 3", "4,5", "4,5")]
    [InlineData("200 + 10 %", "220", "220")]
    [InlineData("200 - 10%", "180", "180")]
    [InlineData("2^10", "1.024", "1024")]
    [InlineData("-5 + 2", "-3", "-3")]
    [InlineData("1.234,56 * 2", "2.469,12", "2469,12")]
    [InlineData("1/3", "0,333333333333", "0,333333333333")]
    public void It_solves_what_people_write(string text, string shown, string plain) => Assert.Equal((shown, plain), Calculator.Solve(text));

    [Theory]
    [InlineData("chrome")]
    [InlineData("240000")]
    [InlineData("5/0")]
    [InlineData("2 +")]
    [InlineData("(2+3")]
    [InlineData("7-zip")]
    [InlineData("%")]
    [InlineData("9^9999")]
    [InlineData("")]
    public void What_is_not_a_sum_gives_nothing(string text) => Assert.Null(Calculator.Solve(text));

    [Fact]
    public void Settings_are_found_without_accents_and_by_other_words()
    {
        Assert.Equal("Pantalla", WindowsPages.Find("pantalla", 4)[0].Name);
        Assert.Contains(WindowsPages.Find("resolucion", 4), p => p.Page == "display");
        Assert.Equal("Ratón", WindowsPages.Find("raton", 4)[0].Name);
        Assert.Contains(WindowsPages.Find("desinstalar", 4), p => p.Page == "appsfeatures");
        Assert.Empty(WindowsPages.Find("pa", 4));
        Assert.Empty(WindowsPages.Find("zzz", 4));
        Assert.Equal(WindowsPages.All.Count, WindowsPages.All.Select(p => p.Page).Distinct().Count());
    }

    [Fact]
    public void Files_come_with_the_closest_name_first()
    {
        var folder = Directory.CreateTempSubdirectory("axentra-busca").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "dentro", "node_modules"));
            File.WriteAllText(Path.Combine(folder, "mi presupuesto.txt"), "");
            File.WriteAllText(Path.Combine(folder, "dentro", "Présupuesto 2026.xlsx"), "");
            File.WriteAllText(Path.Combine(folder, "dentro", "node_modules", "presupuesto.js"), "");
            Assert.Equal(["Présupuesto 2026.xlsx", "mi presupuesto.txt"], FileFinder.Find("presupuesto", [folder], 5, default).Select(f => f.Name));
            Assert.Equal(["Présupuesto 2026.xlsx"], FileFinder.Find("2026 presu", [folder], 5, default).Select(f => f.Name));
            Assert.Equal("dentro", FileFinder.Find("2026", [folder], 5, default)[0].Place);
            Assert.Empty(FileFinder.Find("pr", [folder], 5, default));
            Assert.Empty(FileFinder.Find("presupuesto", [folder], 5, new CancellationToken(true)));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_folder_inside_another_is_not_read_twice()
    {
        var (home, inside) = (Path.Combine(Path.GetTempPath(), "casa"), Path.Combine(Path.GetTempPath(), "casa", "Documentos"));
        Assert.Equal([home], FileFinder.Outermost([inside, home, home]));
    }
}

public sealed class PreviewTests
{
    [Fact]
    public void Text_is_read_however_it_was_saved()
    {
        var file = Path.GetTempFileName();
        try
        {
            string? Read(byte[] bytes) { File.WriteAllBytes(file, bytes); return FilePreview.ReadText(file); }
            Assert.Equal("año", Read(System.Text.Encoding.UTF8.GetBytes("año")));
            Assert.Equal("año", Read([0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("año")]));
            Assert.Equal("año", Read([0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes("año")]));
            Assert.Equal("año", Read(System.Text.Encoding.Latin1.GetBytes("año")));
            Assert.Equal("a", Read([(byte)'a', 0xC3])); // media letra al final
            Assert.Null(Read([1, 0, 2, 0]));
            Assert.EndsWith("…", Read(new byte[300_000].Select(_ => (byte)'x').ToArray()));
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData("a.PDF", PreviewKind.Pages)]
    [InlineData("a.TXT", PreviewKind.Text)]
    [InlineData("a.docx", PreviewKind.Document)]
    [InlineData("a.XLSX", PreviewKind.Sheet)]
    [InlineData("a.jpg", PreviewKind.Picture)]
    [InlineData("a.exe", PreviewKind.Plain)]
    public void Each_file_is_shown_its_way(string name, PreviewKind kind) => Assert.Equal(kind, FilePreview.KindOf(name));

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "muestras", name);

    [Fact]
    public void A_document_is_read_without_word()
    {
        var blocks = OfficePreview.Document(Sample("informe.docx"))!;
        Assert.Equal(("Informe de ejemplo", 1), (blocks[0].Text, blocks[0].Level));
        Assert.Equal(2, blocks.Single(b => b.Text == "Detalle").Level);
        Assert.Contains(blocks.SelectMany(b => b.Parts), p => p is { Text: "en negrita", IsBold: true });
        Assert.Contains(blocks.SelectMany(b => b.Parts), p => p is { Text: "en cursiva", IsItalic: true, IsBold: false });
        Assert.Equal(3, blocks.Count(b => b.IsListed));
        Assert.Equal(["Febrero", "1.350", "Mejor"], blocks.Single(b => b.Table is not null).Table![2]);
        Assert.Equal("Fin del informe.", blocks[^1].Text);
    }

    [Fact]
    public void A_sheet_is_read_without_excel()
    {
        var sheet = OfficePreview.Sheet(Sample("gastos.xlsx"))!;
        string At(int row, int column) => sheet.Cells.Single(c => (c.Row, c.Column) == (row, column)).Text;
        Assert.Equal(("Gastos", 2, 7, false), (sheet.Name, sheet.Sheets, sheet.Rows, sheet.HasMore));
        Assert.Equal("Gastos de la casa, de enero a junio", At(0, 0));
        Assert.Equal(["5/02/2026", "Mercado", "$ 640.501", "30,4 %"], [At(4, 0), At(4, 1), At(4, 2), At(4, 3)]);
        Assert.True(sheet.Cells.Single(c => c.Text == "Concepto").IsBold);
        Assert.Equal(14, sheet.Widths[0], 1.0);
    }

    [Fact]
    public void A_broken_document_is_not_read()
    {
        var file = Path.GetTempFileName();
        File.WriteAllText(file, "esto no es un documento");
        Assert.Null(OfficePreview.Document(file));
        Assert.Null(OfficePreview.Sheet(file));
        File.WriteAllText(file, "");
        Assert.Null(OfficePreview.Slide(file));
        File.Delete(file);
    }

    [Theory]
    [InlineData(1234.5, "", "1234,5")]
    [InlineData(0.1 + 0.2, "General", "0,3")]
    [InlineData(1234.5, "#,##0.00", "1.234,50")]
    [InlineData(0.256, "0%", "26 %")]
    [InlineData(45000, "[$-240A]d/mm/yyyy;@", "15/03/2023")]
    [InlineData(0.75, "h:mm", "18:00")]
    [InlineData(3000, "[$$-240A]\\ #,##0", "$ 3.000")]
    [InlineData(5, "0 \"días\"", "5")]
    public void Numbers_look_as_in_excel(double number, string format, string shown) => Assert.Equal(shown, OfficePreview.Shown(number, format));

    [Fact]
    public void Columns_are_counted_from_their_letters() => Assert.Equal([0, 25, 26, 54, -1], new[] { "A1", "Z9", "AA3", "BC12", "" }.Select(OfficePreview.ColumnOf));
}
