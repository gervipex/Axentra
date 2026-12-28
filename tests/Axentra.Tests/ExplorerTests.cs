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
        var folder = Directory.CreateTempSubdirectory("axentra-ver").FullName;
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
        File.WriteAllText(file, "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R 3 0 R]/Count 2>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 300]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF", Encoding.ASCII);
        var pages = new List<int>();
        var count = await Task.Run(() => FilePreview.Pages(file, 400, 5, png => pages.Add(png.Length), default));
        output.WriteLine($"páginas {count}, dibujadas {string.Join(", ", pages)}");
        var photo = Directory.EnumerateFiles(@"C:\Windows\Web\Wallpaper", "*.jpg", SearchOption.AllDirectories).FirstOrDefault();
        var thumb = photo is null ? null : await OnShell(() => FilePreview.Thumbnail(photo, 800));
        output.WriteLine($"foto {photo}: {thumb?.Width} x {thumb?.Height}");
        Assert.Equal((2, 2), (count, pages.Count));
        if (photo is not null) Assert.True(thumb?.Width >= 400);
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
