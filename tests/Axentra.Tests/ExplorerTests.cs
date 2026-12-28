using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

/// <summary>Con el Explorador de verdad: lo que enseña la barra espaciadora.</summary>
public sealed class ExplorerTests(ITestOutputHelper output)
{
    [StructLayout(LayoutKind.Sequential)] private struct Focus { public int Size, Flags; public nint Active, Focused, Capture, Menu, Move, Caret; public ScreenRect Area; }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref Focus info);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, nint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string type, string? title);

    private static string ClassOf(nint window)
    {
        var text = new StringBuilder(80);
        GetClassNameW(window, text, 80);
        return text.ToString();
    }

    [Fact]
    public async Task The_marked_file_is_known()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        // En la carpeta temporal no vale: su nombre puede venir acortado (RUNNER~1) y entonces el Explorador no marca nada.
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "axentra-ver");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "marcado.txt");
        File.WriteAllText(file, "hola");
        File.WriteAllText(Path.Combine(folder, "otro.txt"), "hola");
        Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose();
        nint window = 0;
        string? found = null;
        for (var i = 0; i < 40 && found is null; i++)
        {
            await Task.Delay(500, TestContext.Current.CancellationToken);
            window = FindWindowW("CabinetWClass", null);
            if (window != 0 && i % 6 == 5) Mark("marcado.txt"); // en los equipos de prueba, a veces abre la carpeta sin marcar nada
            if (window != 0) found = await OnShell(() => ExplorerPick.Selected(window));
        }
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        var info = new Focus { Size = Marshal.SizeOf<Focus>() };
        GetGUIThreadInfo(GetWindowThreadProcessId(window, 0), ref info);
        output.WriteLine($"delante {ClassOf(OpenWindows.Foreground)}, ventana {ClassOf(window)}, foco {ClassOf(info.Focused)}, marcado {found}, en la lista {ExplorerPick.IsInList(window)}");
        OpenWindows.Close(window);
        Assert.Equal(file, found, ignoreCase: true);
    }

    [Fact]
    public async Task A_photo_and_a_document_are_drawn()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo en Windows");
        var file = Path.Combine(Directory.CreateTempSubdirectory("axentra-pdf").FullName, "hoja.pdf");
        string[] parts = ["<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R 4 0 R]/Count 2>>", "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 300]/Resources<<>>>>", "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 300]/Resources<<>>>>"];
        var (text, places) = (new StringBuilder("%PDF-1.4\n"), new List<int>());
        for (var i = 0; i < parts.Length; i++)
        {
            places.Add(text.Length);
            text.Append($"{i + 1} 0 obj\n{parts[i]}\nendobj\n");
        }
        var table = text.Length;
        text.Append($"xref\n0 {parts.Length + 1}\n0000000000 65535 f \n");
        foreach (var place in places) text.Append($"{place:D10} 00000 n \n");
        text.Append($"trailer\n<</Size {parts.Length + 1}/Root 1 0 R>>\nstartxref\n{table}\n%%EOF\n");
        File.WriteAllText(file, text.ToString(), Encoding.ASCII);
        var pages = new List<int>();
        var count = await Task.Run(() => FilePreview.Pages(file, 400, 5, png => pages.Add(png.Length), default));
        output.WriteLine($"páginas {count}, dibujadas {string.Join(", ", pages)}");
        // Uno de verdad, hecho por el navegador, si lo hay.
        const string chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
        if (File.Exists(chrome))
        {
            var (page, real) = (Path.ChangeExtension(file, ".html"), Path.Combine(Path.GetDirectoryName(file)!, "real.pdf"));
            File.WriteAllText(page, "<body style='margin:0;background:#0a8a3c;height:3000px'>hoja</body>");
            using (var made = Process.Start(chrome, ["--headless", "--no-pdf-header-footer", $"--print-to-pdf={real}", page])) await made.WaitForExitAsync(TestContext.Current.CancellationToken);
            var sizes = new List<int>();
            var all = await Task.Run(() => FilePreview.Pages(real, 716, 5, png => sizes.Add(png.Length), default, output.WriteLine));
            output.WriteLine($"páginas del navegador {all}, dibujadas {string.Join(", ", sizes)}");
            Assert.Equal(all, sizes.Count);
            Assert.NotEqual(0, all);
        }
        var photo = Directory.EnumerateFiles(@"C:\Windows\Web\Wallpaper", "*.jpg", SearchOption.AllDirectories).FirstOrDefault();
        var thumb = photo is null ? null : await OnShell(() => FilePreview.Thumbnail(photo, 800));
        output.WriteLine($"foto {photo}: {thumb?.Width} x {thumb?.Height}");
        Assert.Equal((2, 2), (count, pages.Count));
        if (photo is not null) Assert.True(thumb?.Width >= 400);
    }

    /// <summary>Marca un archivo como si se hubiera pulsado, en la última ventana del Explorador.</summary>
    private static void Mark(string name)
    {
        const int onlyThisAndFocused = 1 | 4 | 8 | 16;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var view = shell.Windows().Item(shell.Windows().Count - 1)?.Document;
        var item = view?.Folder.ParseName(name);
        if (item is not null) view!.SelectItem(item, onlyThisAndFocused);
    }

    private static Task<T> OnShell<T>(Func<T> read)
    {
        var done = new TaskCompletionSource<T>();
        var thread = new Thread(() => { try { done.SetResult(read()); } catch (Exception e) { done.SetException(e); } });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}
