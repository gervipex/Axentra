using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Volumen del altavoz o los auriculares que se están usando.</summary>
public static class Volume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class DeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice { [PreserveSig] int Activate(in Guid type, uint context, nint parameters, [MarshalAs(UnmanagedType.Interface)] out IEndpoint? endpoint); }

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

    private static IEndpoint? Open()
    {
        const int render = 0, multimedia = 1;
        const uint anyContext = 23;
        try
        {
            return ((IDevices)new DeviceEnumerator()).GetDefaultAudioEndpoint(render, multimedia, out var device) == 0 && device is not null &&
                device.Activate(typeof(IEndpoint).GUID, anyContext, 0, out var endpoint) == 0 ? endpoint : null;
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

    public static void Mute(bool mute)
    {
        try { Open()?.SetMute(mute, Guid.Empty); }
        catch (COMException) { }
    }
}
