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
