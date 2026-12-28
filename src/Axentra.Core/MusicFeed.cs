namespace Axentra.Core;

/// <summary>Lo último que se sabe de lo que suena, uno solo para toda la aplicación: así la barra y los paneles nunca enseñan canciones distintas.</summary>
public static class MusicFeed
{
    private static readonly Lock Gate = new();
    private static readonly MusicWatch Watch = new();
    private static DateTime _read;
    private static int _asked;
    private static bool _isChanging;

    /// <summary>Por dónde va <see cref="Latest"/>.</summary>
    public static MusicLine? Line { get; private set; }
    public static MusicNow? Latest { get; private set; }
    /// <summary>Lo que va en la barra: sin lo que lleva un rato en pausa.</summary>
    public static MusicNow? ForBar { get; private set; }

    /// <summary>Lo vuelve a mirar si hace más de <paramref name="age"/>. Se llama fuera del hilo de la ventana.</summary>
    public static MusicNow? Read(TimeSpan age)
    {
        lock (Gate)
        {
            // Tras pulsar un botón el programa sigue diciendo la canción de antes: hasta que cambie no se le hace caso.
            if (!_isChanging && DateTime.UtcNow - _read > age) Keep(Look());
            return Latest;
        }
    }

    private static void Keep(MusicNow? now)
    {
        _read = DateTime.UtcNow;
        ForBar = Watch.Shown(now, _read);
        Latest = now ?? ForBar;
    }

    /// <summary>Pide algo al programa que suena y espera a que diga lo nuevo.</summary>
    public static void Ask(Action act) => Ask(act, Look, Thread.Sleep);

    private static MusicNow? Look()
    {
        var now = Music.Read(out var line);
        Line = line;
        return now;
    }

    public static void Ask(Action act, Func<MusicNow?> read, Action<int> pause)
    {
        const int step = 60, longest = 50;
        MusicNow? before;
        int turn;
        lock (Gate) (before, turn, _isChanging) = (Latest, ++_asked, true);
        try
        {
            act();
            MusicNow? last = null;
            for (var i = 0; i < longest && turn == _asked; i++)
            {
                pause(step);
                var now = read();
                // Dos veces lo mismo: algunos programas cambian primero el nombre y después el artista.
                if (now is not null && now != before && now == last) break;
                last = now;
            }
            lock (Gate) if (turn == _asked) Keep(last);
        }
        finally { lock (Gate) if (turn == _asked) _isChanging = false; }
    }
}
