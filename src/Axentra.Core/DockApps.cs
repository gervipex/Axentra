using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Axentra.Core;

/// <summary>
/// De qué programa es cada acceso y cada ventana, con lo mismo que mira la barra de Windows: el identificador que lleva apuntado y, si no tiene, el archivo que abre.
/// Así las páginas instaladas como app salen aparte de su navegador, y las que cambian de carpeta en cada versión siguen siendo la misma.
/// </summary>
public static partial class DockApps
{
    // Slack, Discord y otras: el acceso abre «Update.exe --processStart App.exe» y la ventana es de «app-1.2.3\App.exe».
    [GeneratedRegex(@"--processStart(?:AndWait)?[ =]+""?([^""]+?\.exe)", RegexOptions.IgnoreCase)] private static partial Regex Started();
    [GeneratedRegex(@"\\app-\d[^\\]*(?=\\[^\\]+$)", RegexOptions.IgnoreCase)] private static partial Regex VersionFolder();
    [GeneratedRegex(@"--profile-directory=(?!""?Default\b)|--app(-id)?=", RegexOptions.IgnoreCase)] private static partial Regex OwnWindow();

    /// <summary>Lo que distingue a un acceso anclado.</summary>
    public static string KeyOf(LinkInfo link)
    {
        if (PackageFamily.Of(link.Path) is { } family) return family;
        if (FamilyOf(link.AppId) is { } hosted) return hosted;
        if (Started().Match(link.Arguments) is { Success: true } start && link.Target.LastIndexOf('\\') is > 0 and var end) return $@"{link.Target[..end]}\{start.Groups[1].Value}";
        if (OwnWindow().IsMatch(link.Arguments) || IsWebApp(link.AppId)) return link.AppId ?? $"{link.Target} {link.Arguments}";
        return PackageFamily.Of(link.Target) ?? VersionFolder().Replace(link.Target, "");
    }

    /// <summary>El de una ventana abierta. Coincide con el del acceso que la abre, si está anclado.</summary>
    public static string KeyOf(OpenWindow window, IReadOnlySet<string> pins)
    {
        if (FamilyOf(window.AppId) is { } family) return family;
        if (window.AppId is { } id && (pins.Contains(id) || IsWebApp(id))) return id;
        var path = window.StoreFolder ?? window.Path;
        return PackageFamily.Of(path) ?? VersionFolder().Replace(path, "");
    }

    internal static string? FamilyOf(string? id) => id?.Contains('!') == true ? PackageFamily.Of(StoreApps.Prefix + id) : null;

    /// <summary>Página instalada como app en Chrome, Edge, Brave…</summary>
    public static bool IsWebApp(string? id) => id?.Contains("._crx_", StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>Lo que hay escrito en un acceso directo.</summary>
/// <param name="AppId">Identificador con el que Windows junta sus ventanas; null si no lleva.</param>
public sealed record LinkInfo(string Path, string Target, string Arguments, string? AppId);

/// <summary>Identificador de app que lleva apuntado una ventana o un acceso directo.</summary>
public static class AppIds
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct Key { public Guid Set; public int Number; }
    [StructLayout(LayoutKind.Sequential)] internal struct Value { public ushort Kind, A, B, C; public nint Data, More; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out Key key);
        [PreserveSig] int GetValue(in Key key, out Value value);
    }

    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint window, in Guid type, [MarshalAs(UnmanagedType.Interface)] out IStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Value value);

    internal static string? Read(IStore store)
    {
        const ushort text = 31;
        if (store.GetValue(new() { Set = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Number = 5 }, out var value) != 0) return null;
        try { return value.Kind == text && Marshal.PtrToStringUni(value.Data) is { Length: > 0 } id ? id : null; }
        finally { PropVariantClear(ref value); }
    }

    private static readonly Dictionary<nint, (int Process, long Since, string? Id)> Known = [];

    /// <summary>Se apunta una vez, al crear la ventana: pasados unos segundos ya no se vuelve a preguntar.</summary>
    public static string? Of(nint window, int process)
    {
        const int settles = 10_000, most = 400;
        var now = Environment.TickCount64;
        lock (Known)
        {
            if (Known.TryGetValue(window, out var known) && known.Process == process && (known.Id is not null || now - known.Since > settles)) return known.Id;
            if (Known.Count > most) Known.Clear();
            string? id = null;
            try
            {
                if (SHGetPropertyStoreForWindow(window, typeof(IStore).GUID, out var store) == 0 && store is not null)
                    try { id = Read(store); } finally { Marshal.ReleaseComObject(store); }
            }
            catch (Exception e) when (e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException) { }
            Known[window] = (process, known.Process == process && known.Since != 0 ? known.Since : now, id);
            return id;
        }
    }
}
