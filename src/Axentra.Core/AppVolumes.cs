using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Un programa que está usando el sonido, con todos sus canales juntos.</summary>
/// <param name="Path">Vacía en los sonidos de Windows.</param>
/// <param name="IsSounding">Tiene el sonido abierto.</param>
/// <param name="IsHeard">Además le sale algo de sonido en este momento.</param>
public sealed record AppVolume(string Path, string Name, int Percent, bool Muted, bool IsSounding, bool IsHeard = false);

/// <summary>Lo que Windows sabe de un canal de sonido.</summary>
public readonly record struct AppChannel(string Path, float Level, bool Muted, bool IsSounding, bool IsHeard = false);

/// <summary>De todos los que usan el sonido, el que lleva la música.</summary>
public static class MusicApp
{
    /// <param name="app">El identificador que da Windows: «Spotify.exe», «MSEdge», «SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify»…</param>
    public static AppVolume? Find(string app, IReadOnlyList<AppVolume> apps)
    {
        var package = app.IndexOf('_') is > 0 and var end && app.Contains('!') ? app[..(end + 1)] : null;
        bool IsIt(AppVolume a) => a.Path.Length > 0 && (package is not null && a.Path.Contains(package, StringComparison.OrdinalIgnoreCase)
            || app.Contains(Path.GetFileNameWithoutExtension(a.Path.Replace('\\', '/')), StringComparison.OrdinalIgnoreCase));
        if (apps.FirstOrDefault(IsIt) is { } known) return known;
        var heard = apps.Where(a => a.IsHeard && a.Path.Length > 0).ToList(); // Firefox da un número
        return heard.Count == 1 ? heard[0] : null;
    }
}

/// <summary>Cuáles se enseñan: los que se oyen. Al callarse uno sigue un momento, para que su fila no se vaya entre dos frases.</summary>
public sealed class PlayingApps
{
    public static readonly TimeSpan Stay = TimeSpan.FromSeconds(8);
    private readonly Dictionary<string, DateTime> _heard = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<AppVolume> Shown(IReadOnlyList<AppVolume> apps, DateTime at)
    {
        // Uno silenciado con el sonido abierto también sale: si no, no habría dónde volver a oírlo.
        foreach (var app in apps) if (app.IsHeard || app is { Muted: true, IsSounding: true }) _heard[app.Path] = at;
        return [.. apps.Where(a => _heard.TryGetValue(a.Path, out var last) && at - last < Stay)];
    }
}

// El volumen de cada programa: el mismo que cambia el mezclador de Windows, que lo recuerda.
public static partial class Volume
{
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        [PreserveSig] int GetSessionEnumerator(out ISessionList? list);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionList
    {
        int GetCount();
        [PreserveSig] int GetSession(int index, out ISession? session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISession
    {
        [PreserveSig] int GetState(out int state);
        void GetDisplayName();
        void SetDisplayName();
        void GetIconPath();
        void SetIconPath();
        void GetGroupingParam();
        void SetGroupingParam();
        void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();
        void GetSessionIdentifier();
        void GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out int id);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionVolume
    {
        [PreserveSig] int SetMasterVolume(float level, in Guid source);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, in Guid source);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMeter
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    // Muchos programas dejan el sonido abierto sin que suene nada.
    private static bool IsHeard(ISessionVolume channel)
    {
        const float least = 0.0005f;
        return channel is not IMeter meter || meter.GetPeakValue(out var peak) != 0 || peak > least; // si no se puede saber, se da por oído
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    public const string WindowsSounds = "Windows";

    /// <summary>Los programas que están usando el sonido. Tarda unos milisegundos: se llama fuera del hilo de la ventana.</summary>
    public static IReadOnlyList<AppVolume> Apps()
    {
        try
        {
            var channels = new List<AppChannel>();
            foreach (var (path, volume, isSounding) in Channels())
                if (volume.GetMasterVolume(out var level) == 0 && volume.GetMute(out var muted) == 0) channels.Add(new(path, level, muted, isSounding, isSounding && !muted && IsHeard(volume)));
            return Group(channels, path => Names.GetOrAdd(path, TrayApps.NameOf));
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return []; }
    }

    /// <summary>Una fila por programa: primero lo que suena y los sonidos de Windows al final.</summary>
    public static IReadOnlyList<AppVolume> Group(IEnumerable<AppChannel> channels, Func<string, string> nameOf) =>
        channels.GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase).Select(app =>
        {
            // El que suena es el que se oye; los callados pueden haberse quedado con otro nivel.
            var heard = app.OrderByDescending(c => c.IsSounding).First();
            return new AppVolume(app.Key, app.Key.Length == 0 ? WindowsSounds : nameOf(app.Key), (int)Math.Round(heard.Level * 100), app.Where(c => c.IsSounding == heard.IsSounding).All(c => c.Muted), heard.IsSounding, app.Any(c => c.IsHeard));
        }).OrderBy(a => a.Path.Length == 0).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static void SetApp(string path, int percent) => ForApp(path, v => v.SetMasterVolume(Math.Clamp(percent, 0, 100) / 100f, Guid.Empty));

    public static void MuteApp(string path, bool mute) => ForApp(path, v => v.SetMute(mute, Guid.Empty));

    private static void ForApp(string path, Action<ISessionVolume> change)
    {
        try { foreach (var channel in Channels()) if (channel.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) change(channel.Volume); }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
    }

    private static IEnumerable<(string Path, ISessionVolume Volume, bool IsSounding)> Channels()
    {
        const int render = 0, multimedia = 1, sounding = 1, expired = 2;
        const uint active = 1, anyContext = 23;
        var all = (IDevices)new DeviceEnumerator();
        var current = all.GetDefaultAudioEndpoint(render, multimedia, out var used) == 0 ? used?.GetId() : null;
        all.EnumAudioEndpoints(render, active, out var devices);
        var paths = new Dictionary<int, string?>();
        for (uint d = 0, count = devices.GetCount(); d < count; d++)
        {
            var device = devices.Item(d);
            if (device.Activate(typeof(ISessions).GUID, anyContext, 0, out var service) != 0 || service is not ISessions sessions || sessions.GetSessionEnumerator(out var list) != 0 || list is null) continue;
            var isCurrent = device.GetId() == current;
            for (int i = 0, channels = list.GetCount(); i < channels; i++)
            {
                if (list.GetSession(i, out var session) != 0 || session is null || session.GetState(out var state) != 0 || state == expired) continue;
                // En los demás altavoces solo cuenta lo que se oye.
                if (!isCurrent && state != sounding || session is not ISessionVolume volume) continue;
                string? path = "";
                if (session.IsSystemSoundsSession() != 0)
                {
                    if (session.GetProcessId(out var id) < 0 || id == 0) continue;
                    if (!paths.TryGetValue(id, out path)) paths[id] = path = OwnerPath(id);
                }
                if (path is not null) yield return (path, volume, state == sounding);
            }
        }
    }

    // Muchas apps hechas como una web suenan desde un proceso de Edge: la que cuenta es la que lo ha abierto.
    private static string? OwnerPath(int id)
    {
        const int most = 5;
        var path = ProcessService.PathOf(id);
        for (var i = 0; i < most && path is not null && System.IO.Path.GetFileName(path.AsSpan()).Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase); i++)
        {
            id = ProcessService.ParentOf(id);
            if (id == 0 || ProcessService.PathOf(id) is not { } parent) break;
            path = parent;
        }
        return path;
    }
}
