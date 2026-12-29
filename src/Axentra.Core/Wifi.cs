using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace Axentra.Core;

public enum WifiSecurity { Open, Password, Other }

/// <param name="Profile">Nombre con el que Windows la tiene guardada; vacío si es nueva.</param>
/// <param name="Signal">De 0 a 100.</param>
public sealed record WifiNetwork(string Name, string Profile, int Signal, WifiSecurity Security, bool IsConnected, int Authentication, int Cipher)
{
    public bool IsKnown => Profile.Length > 0;
}

/// <summary>Las redes wifi, con las funciones que Windows da a cualquier programa.</summary>
public sealed class Wifi : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Adapter { public Guid Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description; public int State; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Available
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Profile;
        public int NameLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Name;
        public int Kind, Points, Connectable, Reason, PhyCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public int[] Phys;
        public int MorePhys, Signal, Secured, Authentication, Cipher, Flags, Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Connection { public int Mode; [MarshalAs(UnmanagedType.LPWStr)] public string Profile; public nint Name, Points; public int Kind, Flags; }

    [StructLayout(LayoutKind.Sequential)] private struct Radio { public int Phy, Software, Hardware; }

    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(uint version, nint reserved, out uint negotiated, out nint handle);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(nint handle, nint reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(nint handle, nint reserved, out nint list);
    [DllImport("wlanapi.dll")] private static extern int WlanGetAvailableNetworkList(nint handle, in Guid adapter, uint flags, nint reserved, out nint list);
    [DllImport("wlanapi.dll")] private static extern int WlanScan(nint handle, in Guid adapter, nint name, nint data, nint reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanConnect(nint handle, in Guid adapter, in Connection connection, nint reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanDisconnect(nint handle, in Guid adapter, nint reserved);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern int WlanSetProfile(nint handle, in Guid adapter, uint flags, string xml, string? security, bool overwrite, nint reserved, out uint reason);
    [DllImport("wlanapi.dll")] private static extern int WlanQueryInterface(nint handle, in Guid adapter, int code, nint reserved, out int size, out nint data, nint kind);
    [DllImport("wlanapi.dll")] private static extern int WlanSetInterface(nint handle, in Guid adapter, int code, int size, in Radio data, nint reserved);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(nint memory);

    private const int RadioState = 4, On = 1, Off = 2, AccessDenied = 5;
    private readonly nint _handle;
    private readonly Guid _adapter;

    private Wifi(nint handle, Guid adapter) => (_handle, _adapter) = (handle, adapter);

    /// <summary>null si el PC no tiene wifi.</summary>
    public static Wifi? Open()
    {
        try
        {
            if (WlanOpenHandle(2, 0, out _, out var handle) != 0) return null;
            if (WlanEnumInterfaces(handle, 0, out var list) == 0)
                try { if (Marshal.ReadInt32(list) > 0) return new(handle, Marshal.PtrToStructure<Adapter>(list + 8).Id); }
                finally { WlanFreeMemory(list); }
            WlanCloseHandle(handle, 0);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return null;
    }

    public bool IsOn
    {
        get
        {
            if (WlanQueryInterface(_handle, _adapter, RadioState, 0, out _, out var data, 0) != 0) return true;
            try
            {
                var count = Marshal.ReadInt32(data);
                return count == 0 || Enumerable.Range(0, count).Select(i => Marshal.PtrToStructure<Radio>(data + 4 + i * Marshal.SizeOf<Radio>())).Any(r => r is { Software: not Off, Hardware: not Off });
            }
            finally { WlanFreeMemory(data); }
        }
    }

    public void Turn(bool on)
    {
        if (WlanQueryInterface(_handle, _adapter, RadioState, 0, out _, out var data, 0) is not 0 and var error) throw new Win32Exception(error);
        int count;
        try { count = Marshal.ReadInt32(data); } finally { WlanFreeMemory(data); }
        for (var phy = 0; phy < count; phy++)
            Check(WlanSetInterface(_handle, _adapter, RadioState, Marshal.SizeOf<Radio>(), new Radio { Phy = phy, Software = on ? On : Off }, 0));
    }

    /// <summary>Pide a Windows que vuelva a buscar; tarda unos segundos en notarse en la lista.</summary>
    public void Scan() => WlanScan(_handle, _adapter, 0, 0, 0);

    /// <summary>La conectada primero y las demás de mejor a peor señal. null si Windows no deja verlas sin permiso de ubicación.</summary>
    public IReadOnlyList<WifiNetwork>? List()
    {
        var error = WlanGetAvailableNetworkList(_handle, _adapter, 0, 0, out var list);
        if (error == AccessDenied) return null;
        if (error != 0) return []; // apagada
        try
        {
            var size = Marshal.SizeOf<Available>();
            return Order(Enumerable.Range(0, Marshal.ReadInt32(list)).Select(i => Read(Marshal.PtrToStructure<Available>(list + 8 + i * size))));
        }
        finally { WlanFreeMemory(list); }
    }

    private static WifiNetwork Read(Available a)
    {
        const int connected = 1, open = 1, wpa = 4, wpa2 = 7, wpa3 = 9;
        var security = a.Secured == 0 && a.Authentication == open ? WifiSecurity.Open : a.Authentication is wpa or wpa2 or wpa3 ? WifiSecurity.Password : WifiSecurity.Other;
        return new(Encoding.UTF8.GetString(a.Name, 0, Math.Clamp(a.NameLength, 0, 32)), a.Profile, a.Signal, security, (a.Flags & connected) != 0, a.Authentication, a.Cipher);
    }

    /// <summary>Una misma red sale varias veces: por cada antena y otra más si está guardada.</summary>
    public static IReadOnlyList<WifiNetwork> Order(IEnumerable<WifiNetwork> networks) => networks.Where(n => n.Name.Length > 0)
        .GroupBy(n => n.Name).Select(g => g.OrderByDescending(n => n.IsConnected).ThenByDescending(n => n.IsKnown).ThenByDescending(n => n.Signal).First())
        .OrderByDescending(n => n.IsConnected).ThenByDescending(n => n.Signal).ToList();

    public void Connect(WifiNetwork network, string? password = null)
    {
        const int infrastructure = 1;
        var profile = network.Profile;
        if (password is not null || !network.IsKnown)
        {
            profile = network.Name;
            Check(WlanSetProfile(_handle, _adapter, 0, ProfileXml(network, password), null, true, 0, out _));
        }
        Check(WlanConnect(_handle, _adapter, new Connection { Profile = profile, Kind = infrastructure }, 0));
    }

    public void Disconnect() => Check(WlanDisconnect(_handle, _adapter, 0));

    /// <summary>La red tal como la guarda Windows.</summary>
    public static string ProfileXml(WifiNetwork network, string? password)
    {
        const int tkip = 2;
        var authentication = network.Security == WifiSecurity.Open ? "open" : network.Authentication switch { 4 => "WPAPSK", 9 => "WPA3SAE", _ => "WPA2PSK" };
        var encryption = network.Security == WifiSecurity.Open ? "none" : network.Cipher == tkip ? "TKIP" : "AES";
        var key = password is null ? "" : $"<sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>{SecurityElement.Escape(password)}</keyMaterial></sharedKey>";
        return $"""
            <?xml version="1.0"?>
            <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1"><name>{SecurityElement.Escape(network.Name)}</name>
            <SSIDConfig><SSID><hex>{Convert.ToHexString(Encoding.UTF8.GetBytes(network.Name))}</hex></SSID></SSIDConfig>
            <connectionType>ESS</connectionType><connectionMode>auto</connectionMode>
            <MSM><security><authEncryption><authentication>{authentication}</authentication><encryption>{encryption}</encryption><useOneX>false</useOneX></authEncryption>{key}</security></MSM></WLANProfile>
            """;
    }

    /// <summary>Una clave wifi tiene de 8 a 63 caracteres.</summary>
    public static bool IsValidPassword(string password) => password.Length is >= 8 and <= 63;

    /// <summary>Hay un cable de red conectado y funcionando.</summary>
    public static bool HasCable => Cable is not null;

    /// <summary>Tarjeta de red por la que sale el cable y su velocidad en Mbps.</summary>
    public static (string Name, long Speed)? Cable
    {
        get
        {
            try
            {
                var card = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n is { OperationalStatus: OperationalStatus.Up, NetworkInterfaceType: NetworkInterfaceType.Ethernet } && n.GetIPProperties().GatewayAddresses.Count > 0);
                return card is null ? null : (card.Description, card.Speed / 1_000_000);
            }
            catch (NetworkInformationException) { return null; } // se acaba de desenchufar
        }
    }

    /// <summary>A qué velocidad va el wifi. Vacío si no está conectado.</summary>
    public static string AirSpeed
    {
        get
        {
            try { return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n is { OperationalStatus: OperationalStatus.Up, NetworkInterfaceType: NetworkInterfaceType.Wireless80211 } && n.GetIPProperties().GatewayAddresses.Count > 0) is { Speed: > 0 } card ? SpeedText(card.Speed / 1_000_000) : ""; }
            catch (NetworkInformationException) { return ""; }
        }
    }

    public static string SpeedText(long speed) => speed >= 1000 ? $"{speed / 1000.0:0.#} Gbps" : $"{speed} Mbps";

    private static void Check(int error) { if (error != 0) throw new Win32Exception(error); }

    public void Dispose() => WlanCloseHandle(_handle, 0);
}
