using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <param name="CanConnect">Es de sonido: Windows también deja conectarlo desde aquí. Un mando o un teclado se conecta él al encenderlo.</param>
public sealed record BluetoothDevice(ulong Address, string Name, bool IsConnected, bool CanConnect);

/// <summary>Conecta y desconecta los auriculares y altavoces Bluetooth igual que el botón de Configuración, sin olvidarlos.</summary>
public static class BluetoothLink
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class DeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints(int flow, uint state, out IDeviceList devices);
        void GetDefaultAudioEndpoint();
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice { [PreserveSig] int Activate(in Guid type, uint context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object? made); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceList
    {
        uint GetCount();
        IDevice Item(uint index);
    }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITopology
    {
        void GetConnectorCount();
        [PreserveSig] int GetConnector(uint index, out IConnector? connector);
    }

    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IConnector
    {
        void GetKind();
        void GetDataFlow();
        void ConnectTo();
        void Disconnect();
        void IsConnected();
        void GetConnectedTo();
        void GetConnectorIdConnectedTo();
        [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string? id);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Property { public Guid Group; public uint Id, Flags; }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IControl { [PreserveSig] int KsProperty(in Property property, uint length, nint data, uint dataLength, out uint returned); }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(nint device, uint code, in ulong input, uint inputSize, nint output, uint outputSize, out uint returned, nint overlapped);

    /// <summary>La dirección como sale en los nombres internos de Windows.</summary>
    public static string TextOf(ulong address) => address.ToString("x12");

    // El sonido de cada aparato pasa por uno o dos controladores, que son los que saben conectarlo.
    private static List<(string Id, IControl Control)> Controls()
    {
        const int every = 2;
        const uint anyState = 0xF, all = 23;
        var (topologyType, controlType) = (typeof(ITopology).GUID, typeof(IControl).GUID);
        var found = new List<(string, IControl)>();
        var devices = (IDevices)new DeviceEnumerator();
        devices.EnumAudioEndpoints(every, anyState, out var list);
        for (uint i = 0; i < list.GetCount(); i++)
        {
            if (list.Item(i).Activate(topologyType, all, 0, out var made) != 0 || made is not ITopology topology) continue;
            if (topology.GetConnector(0, out var connector) != 0 || connector is null || connector.GetDeviceIdConnectedTo(out var id) != 0 || id is null) continue;
            if (!id.Contains("bth", StringComparison.OrdinalIgnoreCase) || found.Any(f => f.Item1 == id)) continue;
            if (devices.GetDevice(id, out var device) == 0 && device is not null && device.Activate(controlType, all, 0, out var control) == 0 && control is IControl ready) found.Add((id, ready));
        }
        return found;
    }

    private static T Try<T>(Func<T> work, T otherwise)
    {
        try { return work(); }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or DllNotFoundException or EntryPointNotFoundException) { return otherwise; }
    }

    /// <summary>Los que tienen sonido, por su dirección en el nombre interno.</summary>
    public static IReadOnlyList<string> WithSound() => Try(() => Controls().Select(c => c.Id.ToLowerInvariant()).ToList(), []);

    private static bool Ask(ulong address, uint what)
    {
        const uint get = 1;
        var property = new Property { Group = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"), Id = what, Flags = get };
        var done = false;
        foreach (var (_, control) in Controls().Where(c => c.Id.Contains(TextOf(address), StringComparison.OrdinalIgnoreCase)))
            done |= control.KsProperty(property, (uint)Marshal.SizeOf<Property>(), 0, 0, out _) == 0;
        return done;
    }

    public static bool Connect(BluetoothDevice device) => Try(() => Ask(device.Address, 0), false);

    /// <summary>Los que no son de sonido se sueltan desde la antena; siguen emparejados.</summary>
    public static bool Disconnect(BluetoothDevice device) => Try(() => Ask(device.Address, 1), false) || Bluetooth.WithRadio(radio =>
    {
        const uint disconnect = 0x41000C;
        return DeviceIoControl(radio, disconnect, device.Address, sizeof(ulong), 0, 0, out _, 0);
    });
}
