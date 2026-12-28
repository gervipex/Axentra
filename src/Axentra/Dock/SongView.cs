using Avalonia.Media.Imaging;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Cambia el nombre y la carátula a la vez, y una sola vez por canción.</summary>
/// <param name="side">Tamaño al que se ve la carátula.</param>
public sealed class SongView(double side, Action<MusicNow?> write, Action<Bitmap?> draw)
{
    private MusicNow? _shown;
    private Bitmap? _picture;
    private byte[]? _bytes;
    private int _turn;

    private static bool IsSame(MusicNow? a, MusicNow? b) => a?.Title == b?.Title && a?.Artist == b?.Artist && a?.App == b?.App;

    private int _waiting;

    /// <summary>Lo que se ve cambia en el momento de pulsar; el programa puede tardar en decirlo. Si al final no lo ha hecho, vuelve como estaba.</summary>
    /// <param name="answer">Lo que dice el programa después.</param>
    public async Task PressAsync(Action act, Func<MusicNow, MusicNow> guess, Func<MusicNow?> answer)
    {
        if (_shown is { } now) Set(guess(now));
        _waiting++;
        try { await Task.Run(() => MusicFeed.Ask(act)); }
        finally { _waiting--; }
        Show(answer());
    }

    public static MusicNow Turned(MusicNow now) => now with { IsPlaying = !now.IsPlaying };
    public static MusicNow Same(MusicNow now) => now;

    public void Show(MusicNow? now)
    {
        if (_waiting == 0) Set(now);
    }

    private async void Set(MusicNow? now)
    {
        if (now == _shown) return;
        var (isOther, isFirst) = (!IsSame(now, _shown), _shown is null);
        _shown = now;
        if (!isOther)
        {
            // Con la canción nueva todavía por enseñar, ya saldrá con esto.
            if (_turn == _written) write(now);
            return;
        }
        var turn = ++_turn;
        if (now is null) { Finish(turn, null); return; }
        if (isFirst) write(now); // no hay otra canción a la vista con la que mezclarse
        const int most = 500;
        var cover = Task.Run(Music.Cover);
        await Task.WhenAny(cover, Task.Delay(most));
        if (turn != _turn) return;
        Finish(turn, cover.IsCompletedSuccessfully ? cover.Result : null);
        // Algunos programas tardan más en cambiar la carátula que el nombre.
        foreach (var wait in new[] { 700, 2000 })
        {
            await Task.Delay(wait);
            if (turn != _turn) return;
            var later = await Task.Run(Music.Cover);
            if (turn != _turn) return;
            if (later is not null) Draw(later);
        }
    }

    private int _written;

    private void Finish(int turn, byte[]? cover)
    {
        _written = turn;
        write(_shown);
        Draw(cover);
    }

    // Se guarda al tamaño al que se ve: las hay de miles de píxeles.
    private void Draw(byte[]? bytes)
    {
        if (bytes is null ? _bytes is null : _bytes is not null && bytes.AsSpan().SequenceEqual(_bytes)) return;
        _bytes = bytes;
        var old = _picture;
        try { _picture = bytes is null ? null : Bitmap.DecodeToWidth(new MemoryStream(bytes), (int)side * 3, BitmapInterpolationMode.HighQuality); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException) { _picture = null; }
        draw(_picture);
        old?.Dispose();
    }
}
