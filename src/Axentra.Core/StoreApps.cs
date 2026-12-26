using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Apps de la tienda y de Windows que no tienen acceso directo en el menú Inicio.</summary>
public static class StoreApps
{
    public const string Prefix = @"shell:AppsFolder\";

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IItem
    {
        [return: MarshalAs(UnmanagedType.Interface)] IItems BindToHandler(nint context, in Guid handler, in Guid type);
        IItem GetParent();
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetDisplayName(uint form);
    }

    [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IItems { [PreserveSig] int Next(uint count, out IItem? item, out uint fetched); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    [return: MarshalAs(UnmanagedType.Interface)]
    private static extern IItem SHCreateItemFromParsingName(string path, nint context, in Guid type);

    [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivation { [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string? arguments, int options, out uint process); }

    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid type, nint outer, uint context, in Guid wanted, [MarshalAs(UnmanagedType.Interface)] out IActivation? activation);

    /// <summary>La abre sin pasar por el Explorador, que tarda más. Devuelve false si no se ha podido.</summary>
    public static bool Start(string id, string? arguments = null)
    {
        const uint anyServer = 0x17;
        if (!id.Contains('!')) return false;
        try
        {
            return CoCreateInstance(new("45BA127D-10A8-46EA-8AB7-56EA9078943C"), 0, anyServer, typeof(IActivation).GUID, out var activation) == 0
                && activation is not null && activation.ActivateApplication(id, arguments, 0, out _) == 0;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDetails
    {
        void Skip3(); void Skip4(); void Skip5(); void Skip6(); void Skip7(); void Skip8(); void Skip9(); void Skip10(); void Skip11(); void Skip12(); void Skip13();
        [PreserveSig] int GetType(in PropertyKey key, out Guid value);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PropertyKey { public Guid Set; public int Number; }

    /// <summary>Cómo se llama en Windows el programa con ese identificador, sea de la tienda o no. null si no está.</summary>
    public static string? NameOf(string id) => Find(id)?.GetDisplayName(0) is { Length: > 0 } name ? WindowsNames.Translate(new(name, Prefix + id)).Name : null;

    /// <summary>A quién hay que avisar cuando se pulsa una notificación suya.</summary>
    public static Guid? ActivatorOf(string id) =>
        Find(id) is IDetails details && details.GetType(new() { Set = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Number = 26 }, out var type) == 0 && type != Guid.Empty ? type : null;

    private static IItem? Find(string id)
    {
        try { return SHCreateItemFromParsingName(Prefix + id, 0, typeof(IItem).GUID); }
        catch (Exception e) when (e is COMException or InvalidCastException or FileNotFoundException or ArgumentException or DllNotFoundException) { return null; }
    }

    public static IReadOnlyList<LaunchItem> List()
    {
        const uint normalName = 0, relativeId = 0x80018001;
        var found = new List<LaunchItem>();
        try
        {
            var items = SHCreateItemFromParsingName("shell:AppsFolder", 0, typeof(IItem).GUID)
                .BindToHandler(0, new Guid("94F60519-2850-4924-AA5A-D15E84868039"), typeof(IItems).GUID);
            while (items.Next(1, out var item, out var fetched) == 0 && fetched == 1 && item is not null)
            {
                // Con «!» son apps empaquetadas; el resto ya está en el menú Inicio como acceso directo.
                var id = item.GetDisplayName(relativeId);
                if (id.Contains('!')) found.Add(WindowsNames.Translate(new(item.GetDisplayName(normalName), Prefix + id)));
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or FileNotFoundException or ArgumentException or NotImplementedException) { }
        return found;
    }
}
