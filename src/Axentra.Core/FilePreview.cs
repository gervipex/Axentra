using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using static Axentra.Core.ComSlots;

namespace Axentra.Core;

/// <summary>Qué archivo está marcado en el Explorador o en el escritorio.</summary>
public static unsafe class ExplorerPick
{
    [StructLayout(LayoutKind.Sequential)] private struct Focus { public int Size, Flags; public nint Active, Focused, Capture, Menu, Move, Caret; public ScreenRect Area; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public int Number; }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, nint process);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref Focus info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, char* text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string type, string? title);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid type, nint outer, uint where, in Guid wanted, out nint made);
    [DllImport("ole32.dll")] private static extern void CoTaskMemFree(nint memory);

    private static readonly Guid ShellWindows = new("9ba05972-f6a8-11cf-a442-00a0c90a8f39"), IShellWindows = new("85cb6900-4d95-11cf-960c-0080c7f4ee85"), IServiceProvider = new("6d5140c1-7436-11ce-8034-00aa006009fa"),
        TopBrowser = new("4c96be40-915c-11cf-99d3-00aa004ae837"), IShellBrowser = new("000214e2-0000-0000-c000-000000000046"), IFolderView = new("cde725b0-ccc9-4519-917e-325d72fab4ce"), IShellItemArray = new("b63ea76d-1f85-456f-a19c-48159efa858b");
    private const int Count = 7, Item = 8, FindDesktop = 15, QueryService = 3, GetWindow = 3, ActiveView = 15, SelectedItems = 8, ItemCount = 7, ItemAt = 8, DisplayName = 5;

    private static string ClassOf(nint window)
    {
        const int most = 64;
        var text = stackalloc char[most];
        return new(text, 0, GetClassNameW(window, text, most));
    }

    private static bool IsDesktop(string type) => type is "Progman" or "WorkerW";

    /// <summary>
    /// Se está en la lista de archivos: no en un nombre que se cambia, ni en el buscador ni en la dirección. Se llama con cada espacio que se escribe:
    /// solo pregunta lo que Windows contesta al momento.
    /// </summary>
    public static bool IsInList(nint window)
    {
        var type = ClassOf(window);
        if (type != "CabinetWClass" && !IsDesktop(type)) return false;
        var info = new Focus { Size = sizeof(Focus) };
        if (!GetGUIThreadInfo(GetWindowThreadProcessId(window, 0), ref info) || info.Focused == 0) return false;
        return ClassOf(info.Focused) is "DirectUIHWND" or "SysListView32" && ClassOf(GetAncestor(info.Focused, 1)) == "SHELLDLL_DefView";
    }

    /// <summary>El único archivo marcado en esa ventana; null si no hay o hay varios. Pregunta al Explorador: no se llama desde el hilo de la ventana.</summary>
    public static string? Selected(nint window, Action<string>? note = null)
    {
        const uint anywhere = 1 | 4;
        var made = CoCreateInstance(in ShellWindows, 0, anywhere, in IShellWindows, out var windows);
        note?.Invoke($"crear {made:x}");
        if (made < 0) return null;
        try
        {
            if (IsDesktop(ClassOf(window)))
            {
                const ushort number = 3;
                const int desktop = 8, needObject = 1;
                var (place, nothing, found, handle) = (new Variant { Type = number }, new Variant(), (nint)0, 0);
                var failed = ((delegate* unmanaged[Stdcall]<nint, Variant*, Variant*, int, int*, int, nint*, int>)Slot(windows, FindDesktop))(windows, &place, &nothing, desktop, &handle, needObject, &found);
                try { return failed < 0 || found == 0 ? null : FromView(BrowserOf(found)); }
                finally { Free(found); }
            }
            // Con pestañas, cada una es una ventana más dentro de la misma: la que se ve es la primera.
            var tab = FindWindowExW(window, 0, "ShellTabWindowClass", null);
            note?.Invoke($"ventana {window:x}, pestaña {tab:x}, cuántas {Number(windows, Count)}");
            for (var i = 0; i < Number(windows, Count); i++)
            {
                nint one = 0;
                var at = new Variant { Type = 3, Number = i };
                var gave = ((delegate* unmanaged[Stdcall]<nint, Variant, nint*, int>)Slot(windows, Item))(windows, at, &one);
                note?.Invoke($"la {i}: {gave:x} {one != 0}");
                if (gave < 0 || one == 0) continue;
                nint browser = 0;
                try
                {
                    browser = BrowserOf(one);
                    var handle = Get(browser, GetWindow);
                    note?.Invoke($"navegador {browser != 0}, suya {handle:x}");
                    if (handle == 0 || handle != window && handle != tab) continue;
                    var view = browser;
                    browser = 0; // FromView lo suelta
                    return FromView(view, note);
                }
                finally { Free(browser); Free(one); }
            }
            return null;
        }
        finally { Free(windows); }
    }

    private static nint BrowserOf(nint window)
    {
        if (Marshal.QueryInterface(window, in IServiceProvider, out var services) < 0) return 0;
        nint browser = 0;
        fixed (Guid* what = &TopBrowser)
        fixed (Guid* wanted = &IShellBrowser)
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Slot(services, QueryService))(services, what, wanted, &browser) < 0) browser = 0;
        Free(services);
        return browser;
    }

    private static string? FromView(nint browser, Action<string>? note = null)
    {
        const uint selection = 1, filePath = 0x80058000;
        nint view = 0, folder = 0, items = 0, item = 0, name = 0;
        try
        {
            view = Get(browser, ActiveView);
            var asked = view == 0 ? 0 : Marshal.QueryInterface(view, in IFolderView, out folder);
            note?.Invoke($"vista {view != 0}, carpeta {asked:x}");
            if (view == 0 || asked < 0) return null;
            var (gave, marked, all) = (0, 0, 0);
            fixed (Guid* wanted = &IShellItemArray) gave = ((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)Slot(folder, SelectedItems))(folder, selection, wanted, &items);
            if (note is not null)
            {
                var a = ((delegate* unmanaged[Stdcall]<nint, uint, int*, int>)Slot(folder, 7))(folder, selection, &marked);
                var b = ((delegate* unmanaged[Stdcall]<nint, uint, int*, int>)Slot(folder, 7))(folder, 2, &all);
                note($"lista {gave:x} {items != 0}, señalados {a:x} {marked}, en total {b:x} {all}");
                nint second = 0, chosen = 0;
                var q = Marshal.QueryInterface(folder, new Guid("1af3a467-214f-4298-908e-06b03e0b39f9"), out second);
                var g = second == 0 ? 0 : ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(second, 32))(second, 0, &chosen);
                note($"segunda {q:x}, elegidos {g:x} {chosen != 0}, {Number(chosen, ItemCount)}");
                Free(chosen); Free(second);
            }
            if (gave < 0 || items == 0) return null;
            note?.Invoke($"marcados {Number(items, ItemCount)}");
            if (Number(items, ItemCount) != 1) return null;
            if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(items, ItemAt))(items, 0, &item) < 0) return null;
            return ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(item, DisplayName))(item, filePath, &name) < 0 ? null : Marshal.PtrToStringUni(name);
        }
        finally
        {
            if (name != 0) CoTaskMemFree(name);
            Free(item); Free(items); Free(folder); Free(view); Free(browser);
        }
    }
}

public enum PreviewKind { Picture, Text, Pages, Plain }

/// <summary>Lo que se puede enseñar de un archivo sin abrir su programa.</summary>
public static unsafe class FilePreview
{
    private static readonly HashSet<string> Texts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".csv", ".tsv", ".json", ".xml", ".ini", ".cfg", ".conf", ".yml", ".yaml", ".toml", ".srt", ".vtt", ".sql", ".cs", ".js", ".ts", ".py", ".java", ".c", ".cpp", ".h", ".css", ".html", ".htm",
        ".php", ".rb", ".go", ".rs", ".sh", ".bat", ".cmd", ".ps1", ".reg", ".inf", ".m3u", ".tex",
    };

    public static PreviewKind KindOf(string path) => Path.GetExtension(path) switch
    {
        var e when Texts.Contains(e) => PreviewKind.Text,
        var e when e.Equals(".pdf", StringComparison.OrdinalIgnoreCase) => PreviewKind.Pages,
        ".lnk" or ".url" or ".exe" or "" => PreviewKind.Plain,
        _ => PreviewKind.Picture, // si Windows sabe hacer una miniatura
    };

    /// <summary>«3,2 MB · 12 de mayo de 2026», o cuántas cosas hay en una carpeta.</summary>
    public static string Describe(string path)
    {
        const int most = 1000;
        try
        {
            if (Directory.Exists(path))
            {
                var count = Directory.EnumerateFileSystemEntries(path).Take(most).Count();
                return count == most ? $"Carpeta con más de {most - 1} elementos" : $"Carpeta con {Format.Count(count, "elemento", "elementos")}";
            }
            var file = new FileInfo(path);
            return file.Exists ? $"{Format.Bytes(file.Length)} · {file.LastWriteTime.ToString("d 'de' MMMM 'de' yyyy", System.Globalization.CultureInfo.GetCultureInfo("es"))}" : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>El principio del texto, con las letras en su sitio sea cual sea el programa que lo guardó. Null si no es texto.</summary>
    public static string? ReadText(string path)
    {
        const int most = 128 << 10;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[(int)Math.Min(most, file.Length)];
            var read = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            var text = Decode(bytes.AsSpan(0, read));
            return text is null ? null : file.Length > most ? text + "\n…" : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        if (bytes.Contains((byte)0)) return null;
        // Una letra puede quedar partida al final: no por eso deja de ser UTF-8.
        var decoder = new UTF8Encoding(false, true).GetDecoder();
        var letters = new char[bytes.Length + 4];
        try { return new(letters, 0, decoder.GetChars(bytes, letters, flush: false)); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Bitmap { public int Type, Width, Height, Stride; public short Planes, Bits; public nint Data; }
    [StructLayout(LayoutKind.Sequential)] private struct Header { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, XPels, YPels, Used, Important; }
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageFactory { [PreserveSig] int GetImage(long size, int flags, out nint bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid type, [MarshalAs(UnmanagedType.Interface)] out IImageFactory? item);
    [DllImport("gdi32.dll")] private static extern int GetObjectW(nint thing, int size, out Bitmap found);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, ref Header header, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint thing);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);

    /// <summary>La miniatura que hace Windows, grande: de fotos, videos y lo que sepan los programas instalados. BGRA de arriba abajo; null si no la hay.</summary>
    public static (int Width, int Height, byte[] Pixels)? Thumbnail(string path, int side)
    {
        const int biggerIsFine = 1, thumbnailOnly = 8;
        if (SHCreateItemFromParsingName(path, 0, typeof(IImageFactory).GUID, out var item) != 0 || item is null || item.GetImage((long)side << 32 | (uint)side, biggerIsFine | thumbnailOnly, out var bitmap) != 0) return null;
        var dc = GetDC(0);
        try
        {
            if (GetObjectW(bitmap, sizeof(Bitmap), out var info) == 0 || info.Width <= 0 || info.Height == 0) return null;
            var tall = Math.Abs(info.Height);
            var header = new Header { Size = sizeof(Header), Width = info.Width, Height = -tall, Planes = 1, Bits = 32 };
            var pixels = new byte[info.Width * tall * 4];
            if (GetDIBits(dc, bitmap, 0, (uint)tall, pixels, ref header, 0) != tall) return null;
            // Las que no llevan transparencia vienen con ella a cero.
            var isPlain = true;
            for (var i = 3; i < pixels.Length && isPlain; i += 4) isPlain = pixels[i] == 0;
            if (isPlain) for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return (info.Width, tall, pixels);
        }
        finally
        {
            DeleteObject(bitmap);
            ReleaseDC(0, dc);
        }
    }

    private static readonly Guid PdfStatics = new("433a0b5f-c007-4788-90f2-08143d922599"), PageOptions = new("3c98056f-b7cf-4c29-9a04-52d90267f425"), RandomStream = new("905a0fe1-bc53-11df-8c49-001e4fc686da");
    private const int LoadFromStream = 8, GetPage = 6, PageCount = 7, RenderWithOptions = 7, SetWidth = 9;

    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint type, in Guid wanted, out nint factory);
    [DllImport("combase.dll")] private static extern int RoActivateInstance(nint type, out nint made);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out nint made);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
    [DllImport("shcore.dll", CharSet = CharSet.Unicode)] private static extern int CreateRandomAccessStreamOnFile(string file, uint access, in Guid wanted, out nint stream);
    [DllImport("shcore.dll")] private static extern int CreateRandomAccessStreamOverStream(nint from, uint options, in Guid wanted, out nint stream);
    [DllImport("shlwapi.dll")] private static extern nint SHCreateMemStream(nint start, uint size);

    /// <summary>Las primeras páginas de un PDF, con lo que trae Windows para leerlos. Va entregando cada una como imagen PNG.</summary>
    /// <returns>Cuántas tiene en total; 0 si no se ha podido leer, por ejemplo con contraseña.</returns>
    public static int Pages(string path, int width, int most, Action<byte[]> give, CancellationToken stop)
    {
        const int longest = 8000;
        const string document = "Windows.Data.Pdf.PdfDocument", options = "Windows.Data.Pdf.PdfPageRenderOptions";
        nint factory = 0, file = 0, pdf = 0, plain = 0, wide = 0;
        try
        {
            if (WindowsCreateString(document, document.Length, out var type) < 0) return 0;
            var failed = RoGetActivationFactory(type, in PdfStatics, out factory);
            WindowsDeleteString(type);
            if (failed < 0 || CreateRandomAccessStreamOnFile(path, 0, in RandomStream, out file) < 0) return 0;
            pdf = Result(Give(factory, LoadFromStream, file), longest);
            var count = Number(pdf, PageCount);
            if (count == 0 || WindowsCreateString(options, options.Length, out var kind) < 0) return 0;
            failed = RoActivateInstance(kind, out plain);
            WindowsDeleteString(kind);
            if (failed < 0 || Marshal.QueryInterface(plain, in PageOptions, out wide) < 0) return 0;
            ((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(wide, SetWidth))(wide, (uint)width);
            for (var i = 0; i < Math.Min(count, most) && !stop.IsCancellationRequested; i++)
            {
                nint page = 0, memory = 0, into = 0, drawing = 0;
                try
                {
                    if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(pdf, GetPage))(pdf, (uint)i, &page) < 0) break;
                    memory = SHCreateMemStream(0, 0);
                    if (memory == 0 || CreateRandomAccessStreamOverStream(memory, 0, in RandomStream, out into) < 0) break;
                    if (((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(page, RenderWithOptions))(page, into, wide, &drawing) < 0 || !Wait(drawing, longest)) break;
                    var stream = (IStream)Marshal.GetObjectForIUnknown(memory);
                    stream.Seek(0, 0, 0);
                    if (ReadAll(stream, 64 << 20) is not { } png) break;
                    give(png);
                }
                finally { Free(drawing); Free(into); Free(memory); Free(page); }
            }
            return count;
        }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException) { return 0; }
        finally { Free(wide); Free(plain); Free(pdf); Free(file); Free(factory); }
    }

    private static nint Give(nint on, int place, nint what)
    {
        nint found = 0;
        return ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(on, place))(on, what, &found) >= 0 ? found : 0;
    }
}
