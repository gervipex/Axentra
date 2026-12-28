using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Axentra.Core;

/// <param name="App">Identificador de Windows del programa que suena.</param>
public sealed record MusicNow(string Title, string Artist, string App, bool IsPlaying, bool CanGoBack, bool CanGoOn);

/// <summary>Cuándo se enseña en la barra: al sonar algo, y un rato después de ponerlo en pausa por si se quiere seguir.</summary>
public sealed class MusicWatch
{
    public static readonly TimeSpan Stay = TimeSpan.FromMinutes(2);
    /// <summary>Entre una canción y otra algunos programas dicen por un momento que no suena nada.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(3);
    private DateTime _played, _seen;
    private MusicNow? _last;

    public MusicNow? Shown(MusicNow? now, DateTime at)
    {
        if (now is not null) (_last, _seen) = (now, at);
        else if (at - _seen < Gap) now = _last;
        if (now?.IsPlaying == true) _played = at;
        return now is not null && at - _played < Stay ? now : null;
    }
}

/// <summary>
/// Lo que está sonando, en cualquier programa que se lo diga a Windows: Spotify, el navegador, el reproductor…
/// Los números son el sitio de cada función en las interfaces de Windows.Media.Control. Todo puede tardar: no se llama desde el hilo de la ventana.
/// </summary>
public static unsafe class Music
{
    private static readonly Guid Statics = new("2050c4ee-11a0-57de-aed7-c97c70338245"), AsyncInfo = new("00000036-0000-0000-c000-000000000046"), Stream = new("0000000c-0000-0000-c000-000000000046");
    private const int Release = 2, RequestManager = 6, CurrentSession = 6, SessionApp = 6, SessionProperties = 7, SessionPlayback = 9, SkipNext = 16, SkipPrevious = 17, TogglePlay = 20,
        Title = 6, AlbumArtist = 8, Artist = 9, Thumbnail = 15, Controls = 6, PlaybackStatus = 7, NextEnabled = 12, PreviousEnabled = 13, OpenRead = 6, AsyncStatus = 7, AsyncResults = 8;
    private const int Playing = 4;

    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint type, in Guid wanted, out nint factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out nint made);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
    [DllImport("combase.dll")] private static extern char* WindowsGetStringRawBuffer(nint text, out uint length);
    [DllImport("shcore.dll")] private static extern int CreateStreamOverRandomAccessStream(nint from, in Guid wanted, out nint stream);

    private static void* Slot(nint on, int place) => (*(void***)on)[place];

    private static void Free(nint thing) { if (thing != 0) Marshal.Release(thing); }

    /// <summary>Llama a una función que devuelve un objeto. 0 si no lo hay.</summary>
    private static nint Get(nint on, int place)
    {
        nint found = 0;
        return on != 0 && ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(on, place))(on, &found) >= 0 ? found : 0;
    }

    private static int Number(nint on, int place)
    {
        var value = 0;
        return on != 0 && ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(on, place))(on, &value) >= 0 ? value : 0;
    }

    private static bool Flag(nint on, int place)
    {
        byte value = 0;
        return on != 0 && ((delegate* unmanaged[Stdcall]<nint, byte*, int>)Slot(on, place))(on, &value) >= 0 && value != 0;
    }

    private static string Text(nint on, int place)
    {
        var text = Get(on, place);
        if (text == 0) return "";
        var letters = WindowsGetStringRawBuffer(text, out var length);
        var read = new string(letters, 0, (int)length);
        WindowsDeleteString(text);
        return read;
    }

    /// <summary>Espera a que termine lo que se ha pedido, y lo suelta.</summary>
    private static bool Wait(nint operation)
    {
        const int longest = 2000, pause = 10, done = 1;
        if (operation == 0 || Marshal.QueryInterface(operation, in AsyncInfo, out var info) < 0) return false;
        try
        {
            for (var start = Environment.TickCount64; Number(info, AsyncStatus) == 0; Thread.Sleep(pause))
                if (Environment.TickCount64 - start > longest) return false;
            return Number(info, AsyncStatus) == done;
        }
        finally { Free(info); }
    }

    private static nint Result(nint operation)
    {
        try { return Wait(operation) ? Get(operation, AsyncResults) : 0; }
        finally { Free(operation); }
    }

    private static T? With<T>(Func<nint, T?> use)
    {
        const string name = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
        nint factory = 0, manager = 0, session = 0;
        try
        {
            if (WindowsCreateString(name, name.Length, out var type) < 0) return default;
            var failed = RoGetActivationFactory(type, in Statics, out factory);
            WindowsDeleteString(type);
            if (failed < 0) return default;
            manager = Result(Get(factory, RequestManager));
            session = Get(manager, CurrentSession);
            return session == 0 ? default : use(session);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return default; }
        finally { Free(session); Free(manager); Free(factory); }
    }

    /// <summary>null si no hay nada sonando ni en pausa.</summary>
    public static MusicNow? Read() => With(session =>
    {
        nint properties = 0, playback = 0, controls = 0;
        try
        {
            properties = Result(Get(session, SessionProperties));
            playback = Get(session, SessionPlayback);
            controls = Get(playback, Controls);
            var title = Text(properties, Title);
            if (title.Length == 0) return null;
            var artist = Text(properties, Artist);
            return new MusicNow(title, artist.Length > 0 ? artist : Text(properties, AlbumArtist), Text(session, SessionApp), Number(playback, PlaybackStatus) == Playing, Flag(controls, PreviousEnabled), Flag(controls, NextEnabled));
        }
        finally { Free(controls); Free(playback); Free(properties); }
    });

    /// <summary>La carátula, tal como la da el programa. null si no tiene.</summary>
    public static byte[]? Cover() => With(session =>
    {
        nint properties = 0, reference = 0, content = 0, stream = 0;
        try
        {
            properties = Result(Get(session, SessionProperties));
            reference = Get(properties, Thumbnail);
            if (reference == 0) return null;
            content = Result(Get(reference, OpenRead));
            if (content == 0 || CreateStreamOverRandomAccessStream(content, in Stream, out stream) < 0) return null;
            return ReadAll((IStream)Marshal.GetObjectForIUnknown(stream));
        }
        catch (COMException) { return null; }
        finally { Free(stream); Free(content); Free(reference); Free(properties); }
    });

    private static byte[]? ReadAll(IStream stream)
    {
        const int most = 4 << 20;
        using var all = new MemoryStream();
        var part = new byte[32768];
        var read = 0;
        do
        {
            stream.Read(part, part.Length, (nint)(&read));
            all.Write(part, 0, read);
        }
        while (read > 0 && all.Length < most);
        Marshal.ReleaseComObject(stream);
        return all.Length is > 0 and < most ? all.ToArray() : null;
    }

    public static void Toggle() => Ask(TogglePlay);
    public static void Next() => Ask(SkipNext);
    public static void Previous() => Ask(SkipPrevious);

    private static void Ask(int what) => With<object>(session =>
    {
        var asked = Get(session, what);
        Wait(asked);
        Free(asked);
        return null;
    });
}
