using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Axentra.Core;

public sealed record DocPart(string Text, bool IsBold = false, bool IsItalic = false);

/// <summary>Un párrafo o una tabla de un documento.</summary>
/// <param name="Level">1 a 3 si es un título; 0 si es texto normal.</param>
/// <param name="Table">Las filas, si es una tabla.</param>
public sealed record DocBlock(IReadOnlyList<DocPart> Parts, int Level = 0, bool IsListed = false, bool IsCentered = false, IReadOnlyList<IReadOnlyList<string>>? Table = null)
{
    public string Text => string.Concat(Parts.Select(p => p.Text));
}

public sealed record SheetCell(int Row, int Column, string Text, bool IsNumber, bool IsBold);

/// <summary>El principio de la primera hoja de un libro.</summary>
/// <param name="Widths">Lo ancha que es cada columna, en letras.</param>
/// <param name="HasMore">Hay más filas o columnas de las que se dan.</param>
public sealed record SheetPage(string Name, int Sheets, int Rows, IReadOnlyList<SheetCell> Cells, IReadOnlyList<double> Widths, bool HasMore);

/// <summary>Lee por dentro los documentos de Word y de Excel, sin Office y sin abrirlos: son archivos comprimidos con texto.</summary>
public static partial class OfficePreview
{
    public const int MostRows = 100, MostColumns = 20;
    private const int MostBlocks = 300, MostLetters = 60_000;
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>El principio de un documento de Word. Null si no se puede leer o no tiene texto.</summary>
    public static IReadOnlyList<DocBlock>? Document(string path) => Read<IReadOnlyList<DocBlock>>(path, zip =>
    {
        if (zip.GetEntry("word/document.xml") is not { } main) return null;
        var blocks = new List<DocBlock>();
        var letters = 0;
        using var reader = Xml(main);
        while (blocks.Count < MostBlocks && letters < MostLetters && !reader.EOF)
        {
            // De bloque en bloque: un documento enorme no se carga entero.
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName is not ("p" or "tbl")) { reader.Read(); continue; }
            var block = reader.LocalName == "p" ? Paragraph((XElement)XNode.ReadFrom(reader)) : Table((XElement)XNode.ReadFrom(reader));
            // Las líneas vacías separan, pero una basta.
            if (block.Table is null && string.IsNullOrWhiteSpace(block.Text) && (blocks.Count == 0 || blocks[^1] is { Table: null, Text.Length: 0 })) continue;
            blocks.Add(string.IsNullOrWhiteSpace(block.Text) && block.Table is null ? new([]) : block);
            letters += block.Text.Length;
        }
        return blocks.Any(b => b.Table is not null || b.Text.Length > 0) ? blocks : null;
    });

    [GeneratedRegex(@"^(heading|title|sub|t.?tulo)\D*(\d?)$", RegexOptions.IgnoreCase)] private static partial Regex HeadingName();

    private static DocBlock Paragraph(XElement paragraph)
    {
        var look = Child(paragraph, "pPr");
        var name = HeadingName().Match(Value(Child(look, "pStyle")) ?? "");
        var level = !name.Success ? 0 : int.TryParse(name.Groups[2].Value, out var number) ? Math.Clamp(number, 1, 3) : name.Groups[1].Value.Equals("sub", StringComparison.OrdinalIgnoreCase) ? 3 : 1;
        var parts = new List<DocPart>();
        foreach (var run in paragraph.Descendants().Where(e => e.Name.LocalName == "r" && !IsRepeated(e)))
        {
            var text = new StringBuilder();
            foreach (var piece in run.Elements())
                text.Append(piece.Name.LocalName switch { "t" => piece.Value, "tab" => "    ", "br" or "cr" => "\n", "noBreakHyphen" => "-", _ => "" });
            if (text.Length > 0) parts.Add(new(text.ToString(), IsOn(Child(Child(run, "rPr"), "b")), IsOn(Child(Child(run, "rPr"), "i"))));
        }
        var isListed = level == 0 && (Child(look, "numPr") is not null || (Value(Child(look, "pStyle")) ?? "").StartsWith("List", StringComparison.OrdinalIgnoreCase));
        return new(parts, level, isListed && parts.Count > 0, Value(Child(look, "jc")) == "center");
    }

    // Los cuadros de texto vienen dos veces: como son ahora y para los Word antiguos.
    private static bool IsRepeated(XElement e) => e.Ancestors().Any(a => a.Name.LocalName == "Fallback");

    private static DocBlock Table(XElement table)
    {
        const int mostRows = 60, mostColumns = 12;
        var rows = table.Elements().Where(e => e.Name.LocalName == "tr").Take(mostRows).Select(IReadOnlyList<string> (row) =>
            row.Elements().Where(e => e.Name.LocalName == "tc").Take(mostColumns).Select(cell => string.Join('\n', cell.Elements().Where(e => e.Name.LocalName == "p").Select(p => Paragraph(p).Text)).Trim()).ToList()).ToList();
        return new([], Table: rows);
    }

    /// <summary>El principio de la primera hoja de Excel que está a la vista. Null si no se puede leer o está vacía.</summary>
    public static SheetPage? Sheet(string path) => Read<SheetPage>(path, zip =>
    {
        if (Load(zip, "xl/workbook.xml") is not { } book || Load(zip, "xl/_rels/workbook.xml.rels") is not { } links) return null;
        var sheets = book.Descendants().Where(e => e.Name.LocalName == "sheet" && e.Attribute("state")?.Value is null or "visible").ToList();
        if (sheets.Count == 0) return null;
        var id = sheets[0].Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0)?.Value;
        var target = links.Elements().FirstOrDefault(e => e.Attribute("Id")?.Value == id)?.Attribute("Target")?.Value;
        if (target is null || zip.GetEntry(target.StartsWith('/') ? target[1..] : "xl/" + target) is not { } entry) return null;

        var (raw, widths, hasMore) = Cells(entry);
        var styles = Styles(zip);
        var shared = Shared(zip, raw.Where(c => c.Type == "s").Select(c => int.TryParse(c.Value, out var at) ? at : -1).ToHashSet());
        var cells = new List<SheetCell>();
        foreach (var (row, column, type, style, value) in raw)
        {
            var (format, isBold) = style >= 0 && style < styles.Count ? styles[style] : ("", false);
            var isNumber = type is "" or "n";
            var text = type switch
            {
                "s" => int.TryParse(value, out var at) ? shared.GetValueOrDefault(at, "") : "",
                "b" => value == "1" ? "VERDADERO" : "FALSO",
                "" or "n" => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? Shown(number, format) : value,
                _ => value,
            };
            if (text.Length > 0) cells.Add(new(row, column, text, isNumber, isBold));
        }
        if (cells.Count == 0) return null;
        const double usual = 10;
        var columns = cells.Max(c => c.Column) + 1;
        return new(sheets[0].Attribute("name")?.Value ?? "", sheets.Count, cells.Max(c => c.Row) + 1, cells, [.. Enumerable.Range(0, columns).Select(c => widths.GetValueOrDefault(c, usual))], hasMore);
    });

    private static (List<(int Row, int Column, string Type, int Style, string Value)> Cells, Dictionary<int, double> Widths, bool HasMore) Cells(ZipArchiveEntry entry)
    {
        var (cells, widths, hasMore, row) = (new List<(int, int, string, int, string)>(), new Dictionary<int, double>(), false, -1);
        using var reader = Xml(entry);
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.LocalName == "col" && int.TryParse(reader.GetAttribute("min"), out var from) && int.TryParse(reader.GetAttribute("max"), out var to)
                    && double.TryParse(reader.GetAttribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out var width))
                {
                    if (reader.GetAttribute("hidden") is "1" or "true") width = 0;
                    for (var c = from; c <= Math.Min(to, MostColumns); c++) widths[c - 1] = width;
                }
                else if (reader.LocalName == "row")
                {
                    row = int.TryParse(reader.GetAttribute("r"), out var number) ? number - 1 : row + 1;
                    if (row >= MostRows) { hasMore = true; break; }
                }
                else if (reader.LocalName == "c")
                {
                    var cell = (XElement)XNode.ReadFrom(reader);
                    var column = ColumnOf(cell.Attribute("r")?.Value ?? "");
                    var type = cell.Attribute("t")?.Value ?? "";
                    var value = type == "inlineStr" ? Words(Child(cell, "is")) : Child(cell, "v")?.Value ?? "";
                    if (column >= MostColumns && value.Length > 0) hasMore = true;
                    if (column is >= 0 and < MostColumns && value.Length > 0) cells.Add((row, column, type, int.TryParse(cell.Attribute("s")?.Value, out var style) ? style : 0, value));
                    continue;
                }
                else if (reader.LocalName is "mergeCells" or "pageMargins") break;
            }
            reader.Read();
        }
        return (cells, widths, hasMore);
    }

    /// <summary>De «BC12» a 54: la primera columna es la 0.</summary>
    public static int ColumnOf(string place)
    {
        var column = 0;
        foreach (var letter in place.TakeWhile(char.IsAsciiLetterUpper).Take(3)) column = column * 26 + letter - 'A' + 1;
        return column - 1;
    }

    /// <summary>Solo los textos que se van a enseñar: en un libro grande hay cientos de miles.</summary>
    private static Dictionary<int, string> Shared(ZipArchive zip, HashSet<int> wanted)
    {
        var found = new Dictionary<int, string>();
        if (wanted.Count == 0 || zip.GetEntry("xl/sharedStrings.xml") is not { } entry) return found;
        var (last, at) = (wanted.Max(), 0);
        using var reader = Xml(entry);
        while (!reader.EOF && at <= last)
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si") { reader.Read(); continue; }
            if (wanted.Contains(at)) found[at] = Words((XElement)XNode.ReadFrom(reader));
            else reader.Skip();
            at++;
        }
        return found;
    }

    private static string Words(XElement? holder) => holder is null ? "" : string.Concat(holder.Descendants().Where(e => e.Name.LocalName == "t" && e.Parent?.Name.LocalName != "rPh").Select(e => e.Value));

    private static List<(string Format, bool IsBold)> Styles(ZipArchive zip)
    {
        if (Load(zip, "xl/styles.xml") is not { } styles) return [];
        var custom = styles.Descendants().Where(e => e.Name.LocalName == "numFmt" && e.Parent?.Name.LocalName == "numFmts").GroupBy(e => e.Attribute("numFmtId")?.Value ?? "").ToDictionary(g => g.Key, g => g.First().Attribute("formatCode")?.Value ?? "");
        var bold = Child(styles, "fonts")?.Elements().Select(f => IsOn(Child(f, "b"))).ToList() ?? [];
        return Child(styles, "cellXfs")?.Elements().Select(x =>
        {
            var format = x.Attribute("numFmtId")?.Value ?? "0";
            return (custom.GetValueOrDefault(format) ?? Usual(format), int.TryParse(x.Attribute("fontId")?.Value, out var font) && font >= 0 && font < bold.Count && bold[font]);
        }).ToList() ?? [];
    }

    // Los que Excel no escribe porque los tiene por número.
    private static string Usual(string id) => id switch
    {
        "1" => "0", "2" => "0.00", "3" or "37" or "38" or "41" or "42" => "#,##0", "4" or "39" or "40" or "43" or "44" => "#,##0.00", "9" => "0%", "10" => "0.00%",
        "14" or "15" or "16" or "17" => "d/m/yy", "18" or "19" or "20" or "21" or "45" or "46" or "47" => "h:mm", "22" => "d/m/yy h:mm", _ => "",
    };

    [GeneratedRegex("""\[\$([^\]-]*)[^\]]*\]""")] private static partial Regex CoinCode();
    [GeneratedRegex("""\[[^\]]*\]|"[^"]*"|\\.|_.|\*.""")] private static partial Regex Quoted();

    /// <summary>Un número como lo enseña Excel, a falta de los formatos más raros.</summary>
    public static string Shown(double number, string format)
    {
        var first = format.Split(';')[0];
        var bare = Quoted().Replace(first, "").ToLowerInvariant();
        var (hasDay, hasHour) = (bare.Contains('d') || bare.Contains('y'), bare.Contains('h') || bare.Contains("ss"));
        const double lastDay = 2_958_466;
        if ((hasDay || hasHour || bare.Contains("mmm")) && bare != "general" && number is >= 0 and < lastDay)
            return DateTime.FromOADate(number).ToString(hasDay && hasHour ? "d/MM/yyyy H:mm" : hasHour ? "H:mm" : "d/MM/yyyy", Spanish);
        if (bare.Length == 0 || bare is "general" or "@") return Math.Abs(number) is >= 1e15 or (> 0 and < 1e-9) ? number.ToString("0.#####E+0", Spanish) : Math.Round(number, 9).ToString("0.#########", Spanish);
        var isPercent = bare.Contains('%');
        var dot = bare.IndexOf('.');
        var decimals = dot < 0 ? 0 : bare[(dot + 1)..].TakeWhile(c => c is '0' or '#' or '?').Count();
        decimals = Math.Min(decimals, 9);
        var value = Math.Round(isPercent ? number * 100 : number, decimals, MidpointRounding.AwayFromZero).ToString((bare.Contains("#,") || bare.Contains("0,0") ? "N" : "F") + decimals, Spanish);
        var coin = CoinCode().Match(first) is { Success: true } code ? code.Groups[1].Value : new[] { "$", "€", "£" }.FirstOrDefault(first.Contains) ?? "";
        return (coin.Length > 0 ? coin.Trim() + " " : "") + value + (isPercent ? " %" : "");
    }

    /// <summary>La imagen de la primera diapositiva que PowerPoint guarda en el archivo, si la guardó.</summary>
    public static byte[]? Slide(string path) => Read<byte[]>(path, zip =>
    {
        const long most = 16 << 20;
        if (zip.Entries.FirstOrDefault(e => e.FullName is "docProps/thumbnail.jpeg" or "docProps/thumbnail.jpg" or "docProps/thumbnail.png") is not { Length: > 0 and < most } entry) return null;
        using var stream = entry.Open();
        using var all = new MemoryStream();
        stream.CopyTo(all);
        return all.ToArray();
    });

    private static T? Read<T>(string path, Func<ZipArchive, T?> read) where T : class
    {
        try
        {
            // Aunque lo tenga abierto Word o Excel.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            return read(zip);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or XmlException or ArgumentException or NotSupportedException) { return null; }
    }

    private static XmlReader Xml(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(), new() { CloseInput = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

    private static XElement? Load(ZipArchive zip, string name)
    {
        const long most = 32 << 20;
        if (zip.GetEntry(name) is not { Length: < most } entry) return null;
        using var reader = Xml(entry);
        return XElement.Load(reader);
    }

    private static XElement? Child(XElement? of, string name) => of?.Elements().FirstOrDefault(e => e.Name.LocalName == name);
    private static string? Value(XElement? of) => of?.Attributes().FirstOrDefault(a => a.Name.LocalName == "val")?.Value;
    private static bool IsOn(XElement? of) => of is not null && Value(of) is not ("0" or "false" or "none");
}
