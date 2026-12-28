using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Algo que se ha copiado: un texto, una imagen o unos archivos.</summary>
public sealed class CopiedItem
{
    public string? Text { get; init; }
    public IReadOnlyList<string> Files { get; init; } = [];
    /// <summary>La imagen como la da Windows, comprimida.</summary>
    public byte[]? Image { get; init; }
    public WindowPicture? Thumbnail { get; init; }
    public DateTime At { get; set; } = DateTime.Now;

    public bool IsSame(CopiedItem other) => Text is not null ? Text == other.Text
        : Image is not null ? other.Image is not null && Image.AsSpan().SequenceEqual(other.Image)
        : other.Text is null && other.Image is null && Files.SequenceEqual(other.Files);

    /// <summary>Lo que se lee en su fila, en una sola línea.</summary>
    public string Title
    {
        get
        {
            if (Text is { } text)
            {
                const int most = 160;
                var start = text.AsSpan().TrimStart();
                return string.Join(' ', start[..Math.Min(most, start.Length)].ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            }
            if (Image is not null) return "Imagen";
            var first = Path.GetFileName(Files[0].TrimEnd('\\')) is { Length: > 0 } name ? name : Files[0];
            return Files.Count == 1 ? first : $"{first} y {Files.Count - 1} más";
        }
    }
}

/// <summary>Lo último que se ha copiado, lo más nuevo primero. Solo vive en la memoria.</summary>
public sealed class CopiedList
{
    public const int Most = 20, MostImages = 5, LongestText = 200_000;
    /// <summary>Lo que pueden ocupar todas las imágenes juntas, ya comprimidas.</summary>
    public const int MostBytes = 24 * 1024 * 1024;
    private readonly Lock _turn = new();
    private readonly List<CopiedItem> _items = [];

    public IReadOnlyList<CopiedItem> Items { get { lock (_turn) return [.. _items]; } }

    public void Add(CopiedItem item)
    {
        lock (_turn)
        {
            // Lo que ya estaba sube arriba en vez de salir dos veces.
            if (_items.Find(item.IsSame) is { } known)
            {
                _items.Remove(known);
                known.At = item.At;
                item = known;
            }
            _items.Insert(0, item);
            var (images, bytes) = (0, 0L);
            _items.RemoveAll(i => i.Image is { } image && (++images > MostImages || (bytes += image.Length) > MostBytes));
            if (_items.Count > Most) _items.RemoveRange(Most, _items.Count - Most);
        }
    }

    public void Remove(CopiedItem item) { lock (_turn) _items.Remove(item); }
    public void Clear() { lock (_turn) _items.Clear(); }
}

/// <summary>Escucha lo que se copia y lo recuerda hasta que se apaga el PC. No guarda nada en el disco.</summary>
public sealed class CopiedWatch : IDisposable
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowExW(uint extra, string kind, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(in Message message);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFileW(nint drop, uint index, [Out] char[]? name, int size);
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Id; public nint WParam, LParam; public uint Time; public int X, Y; }

    private const uint TextFormat = 13, ImageFormat = 8, FilesFormat = 15;
    private const uint Changed = 0x031D, Asked = 0x8001, Leave = 0x8002;
    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _work = [];
    private volatile nint _window;
    private volatile bool _isGone;

    public CopiedList List { get; } = new();
    /// <summary>Ha cambiado la lista. Llega desde otro hilo.</summary>
    public event Action? Updated;

    public CopiedWatch()
    {
        _thread = new(Listen) { IsBackground = true, Name = "Copiado" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    // Leer lo copiado puede hacer esperar al programa que lo tiene: por eso va en su propio hilo.
    private void Listen()
    {
        const nint messagesOnly = -3;
        var window = CreateWindowExW(0, "Static", "Copiado de Axentra", 0, 0, 0, 0, 0, messagesOnly, 0, 0, 0);
        if (window == 0) return;
        AddClipboardFormatListener(window);
        _window = window;
        if (_isGone) PostMessageW(window, Leave, 0, 0);
        else if (!_work.IsEmpty) PostMessageW(window, Asked, 0, 0);
        while (GetMessageW(out var message, 0, 0, 0) > 0)
        {
            if (message.Id == Leave) break;
            try
            {
                if (message.Id == Asked) { while (_work.TryDequeue(out var work)) work(); }
                else if (message.Id == Changed) Note();
                else DispatchMessageW(message);
            }
            catch (Exception e) when (e is OutOfMemoryException or IOException or ArgumentException or InvalidDataException) { } // esa copia no se recuerda
        }
        RemoveClipboardFormatListener(window);
        DestroyWindow(window);
    }

    private void Note()
    {
        // Algunos programas copian en varias veces, y otros vuelven a mirar lo suyo justo después: se les deja acabar.
        const int calm = 150;
        do Thread.Sleep(calm);
        while (PeekMessageW(out _, _window, Changed, Changed, 1));
        if (Read() is not { } item) return;
        List.Add(item);
        Updated?.Invoke();
    }

    private CopiedItem? Read()
    {
        if (!Open()) return null;
        try
        {
            if (IsSecret()) return null;
            if (IsClipboardFormatAvailable(FilesFormat)) return GetClipboardData(FilesFormat) is not 0 and var drop && FilesOf(drop) is { Count: > 0 } files ? new() { Files = files } : null;
            if (IsClipboardFormatAvailable(TextFormat)) return Use(TextFormat, TextOf) is { } text && !string.IsNullOrWhiteSpace(text) ? new() { Text = text } : null;
            return IsClipboardFormatAvailable(ImageFormat) ? Use(ImageFormat, ImageOf) : null;
        }
        finally { CloseClipboard(); }
    }

    // Los gestores de contraseñas marcan lo suyo para que nadie lo recuerde.
    private static bool IsSecret()
    {
        if (IsClipboardFormatAvailable(RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing")) || IsClipboardFormatAvailable(RegisterClipboardFormatW("Clipboard Viewer Ignore"))) return true;
        var allowed = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
        return IsClipboardFormatAvailable(allowed) && Use(allowed, (data, size) => size >= sizeof(int) && Marshal.ReadInt32(data) == 0 ? "no" : null) is not null;
    }

    private bool Open()
    {
        // Otro programa puede tenerlo cogido un momento.
        const int tries = 10, wait = 40;
        for (var i = 0; i < tries; i++)
        {
            if (OpenClipboard(_window)) return true;
            Thread.Sleep(wait);
        }
        return false;
    }

    private static T? Use<T>(uint format, Func<nint, long, T?> read) where T : class
    {
        if (GetClipboardData(format) is not (not 0 and var memory) || GlobalLock(memory) is not (not 0 and var data)) return null;
        try { return read(data, (long)GlobalSize(memory)); }
        finally { GlobalUnlock(memory); }
    }

    private static unsafe string? TextOf(nint data, long size)
    {
        var letters = new ReadOnlySpan<char>((void*)data, (int)Math.Min(size / sizeof(char), CopiedList.LongestText + 1));
        var end = letters.IndexOf('\0');
        return end >= 0 ? letters[..end].ToString() : letters.Length > CopiedList.LongestText ? null : letters.ToString();
    }

    private static List<string> FilesOf(nint drop)
    {
        const uint howMany = uint.MaxValue;
        const int most = 500;
        var files = new List<string>();
        for (uint i = 0, count = DragQueryFileW(drop, howMany, null, 0); i < count; i++)
        {
            if (count > most) return [];
            var name = new char[DragQueryFileW(drop, i, null, 0) + 1];
            files.Add(new(name, 0, (int)DragQueryFileW(drop, i, name, name.Length)));
        }
        return files;
    }

    private static unsafe CopiedItem? ImageOf(nint data, long size)
    {
        const long largest = 160L * 1024 * 1024;
        const int side = 96;
        if (size is < 40 or > largest) return null;
        var packed = new MemoryStream();
        using (var press = new BrotliStream(packed, CompressionLevel.Fastest, true))
        using (var raw = new UnmanagedMemoryStream((byte*)data, size)) raw.CopyTo(press, 1 << 20);
        return packed.Length > CopiedList.MostBytes ? null : new() { Image = packed.ToArray(), Thumbnail = WindowPicture.FromImage(data, size, side) };
    }

    /// <summary>Lo deja listo para pegar.</summary>
    public void Use(CopiedItem item) => Do(() =>
    {
        var (format, memory) = item.Text is { } text ? (TextFormat, Memory(MemoryMarshal.AsBytes((text + '\0').AsSpan())))
            : item.Image is { } image ? (ImageFormat, Memory(Unpack(image)))
            : (FilesFormat, Memory(FileBlock(item.Files)));
        if (memory == 0) return;
        if (!Open()) { GlobalFree(memory); return; }
        try
        {
            EmptyClipboard();
            if (SetClipboardData(format, memory) == 0) GlobalFree(memory); // si lo acepta, pasa a ser de Windows
        }
        finally { CloseClipboard(); }
    });

    /// <summary>Olvida todo, también lo que estaba listo para pegar.</summary>
    public void Clear()
    {
        List.Clear();
        Do(() =>
        {
            if (Open())
            {
                EmptyClipboard();
                CloseClipboard();
            }
            List.Clear();
            Updated?.Invoke();
        });
    }

    public void Remove(CopiedItem item)
    {
        List.Remove(item);
        Updated?.Invoke();
    }

    private void Do(Action work)
    {
        _work.Enqueue(work);
        if (_window is not 0 and var window) PostMessageW(window, Asked, 0, 0);
    }

    private static byte[] Unpack(byte[] image)
    {
        var whole = new MemoryStream();
        using (var open = new BrotliStream(new MemoryStream(image), CompressionMode.Decompress)) open.CopyTo(whole);
        return whole.ToArray();
    }

    /// <summary>La lista de archivos como la espera Windows: una cabecera y los nombres, con un final doble.</summary>
    public static byte[] FileBlock(IReadOnlyList<string> files)
    {
        const int header = 20, wideAt = 16;
        var names = MemoryMarshal.AsBytes((string.Join('\0', files) + "\0\0").AsSpan());
        var block = new byte[header + names.Length];
        BitConverter.TryWriteBytes(block, header);
        BitConverter.TryWriteBytes(block.AsSpan(wideAt), 1);
        names.CopyTo(block.AsSpan(header));
        return block;
    }

    private static unsafe nint Memory(ReadOnlySpan<byte> content)
    {
        const uint movable = 2;
        var memory = GlobalAlloc(movable, (nuint)content.Length);
        if (memory == 0) return 0;
        var data = GlobalLock(memory);
        if (data == 0) { GlobalFree(memory); return 0; }
        content.CopyTo(new((void*)data, content.Length));
        GlobalUnlock(memory);
        return memory;
    }

    public void Dispose()
    {
        _isGone = true;
        if (_window is not 0 and var window) PostMessageW(window, Leave, 0, 0);
        List.Clear();
    }
}
