using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace Axentra.Core;

/// <summary>Lo que un paquete de Windows cuenta de sí mismo en su AppxManifest.xml.</summary>
public sealed record PackageInfo(string? Title, string? Publisher, string? LogoFile)
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder output, int size, nint reserved);

    public static PackageInfo Read(string folder, string name, string fullName)
    {
        try
        {
            var root = XDocument.Load(Path.Combine(folder, "AppxManifest.xml")).Root!;
            XElement? Find(string local) => root.Descendants().FirstOrDefault(e => e.Name.LocalName == local);
            var visual = Find("VisualElements");
            var properties = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties");
            string? Property(string local) => properties?.Elements().FirstOrDefault(e => e.Name.LocalName == local)?.Value;
            var logo = visual?.Attribute("Square44x44Logo")?.Value ?? Property("Logo");
            return new(Resolve(visual?.Attribute("DisplayName")?.Value, name, fullName) ?? Resolve(Property("DisplayName"), name, fullName),
                Resolve(Property("PublisherDisplayName"), name, fullName), logo is null ? null : FindLogo(folder, logo));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return new(null, null, null); }
    }

    private static string? Resolve(string? text, string name, string fullName)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!text.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return text;
        var output = new StringBuilder(512);
        return SHLoadIndirectString($"@{{{fullName}?{ResourceUri(text, name)}}}", output, output.Capacity, 0) == 0 && output.Length > 0
            ? output.ToString() : null;
    }

    public static string ResourceUri(string text, string name)
    {
        var key = text["ms-resource:".Length..];
        if (key.StartsWith("//")) return text;
        if (key.StartsWith('/')) return $"ms-resource://{name}{key}";
        return key.Contains('/') ? $"ms-resource://{name}/{key}" : $"ms-resource://{name}/Resources/{key}";
    }

    /// <summary>El manifiesto dice "logo.png", pero en la carpeta suele haber "logo.scale-200.png" y parecidos.</summary>
    public static string? FindLogo(string folder, string logo)
    {
        var path = Path.GetFullPath(Path.Combine(folder, logo.Replace('\\', Path.DirectorySeparatorChar)));
        if (Path.GetDirectoryName(path) is not { } directory || !Directory.Exists(directory)) return null;
        var stem = Path.GetFileNameWithoutExtension(path);
        string[] order = ["targetsize-48", "targetsize-64", "scale-200", "targetsize-32", "scale-150", "scale-100", "targetsize-"];
        return Directory.EnumerateFiles(directory, stem + "*.png")
            .Where(f => !f.Contains("contrast", StringComparison.OrdinalIgnoreCase))
            .Where(f => Path.GetFileName(f)[stem.Length] == '.')
            .Select(f => (File: f, Rank: Array.FindIndex(order, o => Path.GetFileName(f).Contains(o, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(f => f.Rank < 0 ? order.Length : f.Rank).ThenBy(f => f.File.Length).Select(f => f.File).FirstOrDefault();
    }
}
