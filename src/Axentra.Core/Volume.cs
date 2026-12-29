using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Volumen del altavoz o los auriculares que se están usando.</summary>
public static partial class Volume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class DeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints(int flow, uint state, out IDeviceList devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(in Guid type, uint context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object? service);
        void OpenPropertyStore(uint access, out IProperties properties);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetId();
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceList
    {
        uint GetCount();
        IDevice Item(uint index);
    }

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Group; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] private struct Variant { public ushort Kind, Reserved1, Reserved2, Reserved3; public nint Value, Rest; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProperties
    {
        void GetCount();
        void GetAt();
        void GetValue(in PropertyKey key, out Variant value);
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);

    // Windows no tiene una función publicada para cambiar de altavoz: esta es la que usa su propio panel de sonido.
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] private class PolicyConfig;

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpoint
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar(float level, in Guid source);
        void GetMasterVolumeLevel();
        float GetMasterVolumeLevelScalar();
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, in Guid source);
        [return: MarshalAs(UnmanagedType.Bool)] bool GetMute();
    }

    /// <summary>Silencia o vuelve a abrir el micrófono que se está usando.</summary>
    public static void ToggleMicrophone()
    {
        const int capture = 1;
        try { if (Open(capture) is { } microphone) microphone.SetMute(!microphone.GetMute(), Guid.Empty); }
        catch (COMException) { }
    }

    private static IEndpoint? Open(int kind = 0)
    {
        const int multimedia = 1;
        const uint anyContext = 23;
        try
        {
            return ((IDevices)new DeviceEnumerator()).GetDefaultAudioEndpoint(kind, multimedia, out var device) == 0 && device is not null &&
                device.Activate(typeof(IEndpoint).GUID, anyContext, 0, out var endpoint) == 0 ? endpoint as IEndpoint : null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return null; }
    }

    /// <summary>null si no hay ningún altavoz.</summary>
    public static (int Percent, bool Muted)? Read()
    {
        try { return Open() is { } endpoint ? ((int)Math.Round(endpoint.GetMasterVolumeLevelScalar() * 100), endpoint.GetMute()) : null; }
        catch (COMException) { return null; } // se acaba de desenchufar
    }

    public static void Set(int percent)
    {
        try { Open()?.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, Guid.Empty); }
        catch (COMException) { }
    }

    /// <summary>Sube o baja un poco. Al subir también se quita el silencio. null si no hay altavoz.</summary>
    public static (int Percent, bool Muted)? Turn(int by)
    {
        if (Read() is not { } now) return null;
        var next = After(now, by);
        if (next.Percent != now.Percent) Set(next.Percent);
        if (next.Muted != now.Muted) Mute(next.Muted);
        return next;
    }

    public static (int Percent, bool Muted) After((int Percent, bool Muted) now, int by) => (Math.Clamp(now.Percent + by, 0, 100), now.Muted && by <= 0);

    public static (int Percent, bool Muted)? ToggleMute()
    {
        if (Read() is not { } now) return null;
        Mute(!now.Muted);
        return now with { Muted = !now.Muted };
    }

    public static void Mute(bool mute)
    {
        try { Open()?.SetMute(mute, Guid.Empty); }
        catch (COMException) { }
    }

    /// <summary>Altavoces, auriculares y pantallas por los que puede salir el sonido.</summary>
    public static IReadOnlyList<AudioOutput> Outputs() => All(Render);

    /// <summary>Los micrófonos que hay.</summary>
    public static IReadOnlyList<AudioOutput> Inputs() => All(Capture);

    private const int Render = 0, Capture = 1;

    private static IReadOnlyList<AudioOutput> All(int flow)
    {
        const int multimedia = 1;
        const uint active = 1;
        try
        {
            var all = (IDevices)new DeviceEnumerator();
            var current = all.GetDefaultAudioEndpoint(flow, multimedia, out var device) == 0 ? device?.GetId() : null;
            all.EnumAudioEndpoints(flow, active, out var list);
            var outputs = new List<AudioOutput>();
            for (uint i = 0, count = list.GetCount(); i < count; i++)
            {
                var item = list.Item(i);
                var id = item.GetId();
                outputs.Add(new(id, NameOf(item), id == current));
            }
            return outputs;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return []; }
    }

    private static string NameOf(IDevice device)
    {
        const ushort text = 31;
        device.OpenPropertyStore(0, out var properties);
        properties.GetValue(new PropertyKey { Group = new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 }, out var value);
        try { return value.Kind == text ? Marshal.PtrToStringUni(value.Value) ?? "Altavoz" : "Altavoz"; }
        finally { PropVariantClear(ref value); }
    }

    /// <summary>Saca el sonido por otro sitio, o usa otro micrófono. false si Windows no lo ha cambiado.</summary>
    public static bool Use(AudioOutput output)
    {
        const int roles = 3; // sistema, multimedia y llamadas
        try
        {
            var config = (IPolicyConfig)new PolicyConfig();
            for (var role = 0; role < roles; role++) config.SetDefaultEndpoint(output.Id, role);
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
        return Outputs().Concat(Inputs()).Any(o => o.IsCurrent && o.Id == output.Id);
    }
}

public sealed record AudioOutput(string Id, string Name, bool IsCurrent)
{
    /// <summary>«Altavoces (Realtek Audio)» se queda en «Altavoces», si no hay otra que se llame igual.</summary>
    public static IReadOnlyList<string> ShortNames(IReadOnlyList<string> names)
    {
        static string Short(string name) => name.IndexOf(" (", StringComparison.Ordinal) is > 0 and var end ? name[..end] : name;
        return [.. names.Select(name => names.Count(other => Short(other) == Short(name)) > 1 ? name : Short(name))];
    }
}
