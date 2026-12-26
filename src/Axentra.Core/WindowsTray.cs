using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>
/// Los iconos que Windows tiene junto al reloj. Axentra los enseña con su diseño, y pulsar uno es pulsar el de Windows, que no se ve. Todo por las vías de accesibilidad de Windows, sin tocar el Explorador.
/// </summary>
public static class WindowsTray
{
    [StructLayout(LayoutKind.Sequential)] private struct IconId { public int Size; public nint Window; public uint Id; public Guid Guid; }
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(in IconId icon, out ScreenRect area);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string type, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string? type, string? title);
    private delegate bool Visit(nint window, nint param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit, nint param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct Place { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Place place);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Place place);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint which);
    [DllImport("user32.dll")] private static extern void mouse_event(uint what, int x, int y, int data, nint extra);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid type, nint outer, uint context, in Guid wanted, [MarshalAs(UnmanagedType.Interface)] out IAutomation? automation);

    // Solo se nombra lo que se usa: lo demás guarda el sitio de cada función.
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAutomation
    {
        void Skip3(); void Skip4(); void Skip5();
        [PreserveSig] int ElementFromHandle(nint window, [MarshalAs(UnmanagedType.Interface)] out IElement? element);
        void Skip7(); void Skip8(); void Skip9(); void Skip10(); void Skip11(); void Skip12(); void Skip13(); void Skip14(); void Skip15(); void Skip16(); void Skip17(); void Skip18(); void Skip19(); void Skip20();
        [PreserveSig] int CreateTrueCondition(out nint condition);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void Skip3(); void Skip4(); void Skip5();
        [PreserveSig] int FindAll(int scope, nint condition, [MarshalAs(UnmanagedType.Interface)] out IElements? found);
        void Skip7(); void Skip8(); void Skip9(); void Skip10(); void Skip11(); void Skip12(); void Skip13(); void Skip14(); void Skip15();
        [PreserveSig] int GetCurrentPattern(int pattern, [MarshalAs(UnmanagedType.Interface)] out IInvoke? found);
        void Skip17(); void Skip18(); void Skip19(); void Skip20(); void Skip21(); void Skip22();
        [PreserveSig] int CurrentName([MarshalAs(UnmanagedType.BStr)] out string? name);
        void Skip24(); void Skip25(); void Skip26(); void Skip27(); void Skip28();
        [PreserveSig] int CurrentAutomationId([MarshalAs(UnmanagedType.BStr)] out string? id);
        [PreserveSig] int CurrentClassName([MarshalAs(UnmanagedType.BStr)] out string? name);
        void Skip31(); void Skip32(); void Skip33(); void Skip34(); void Skip35(); void Skip36(); void Skip37(); void Skip38(); void Skip39(); void Skip40(); void Skip41(); void Skip42();
        [PreserveSig] int CurrentBoundingRectangle(out ScreenRect area);
    }

    [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElements
    {
        [PreserveSig] int Length(out int count);
        [PreserveSig] int GetElement(int index, [MarshalAs(UnmanagedType.Interface)] out IElement? element);
    }

    [ComImport, Guid("FB377FBE-8EA6-46D5-9C73-6499642D3059"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInvoke { [PreserveSig] int Invoke(); }

    private sealed record Item(IElement Element, string Name, string Id, ScreenRect Area);

    private static nint Bar => FindWindowW("Shell_TrayWnd", null);
    private static nint HiddenIcons => FindWindowW("TopLevelWindowForOverflowXamlIsland", null);

    /// <summary>La ventana de iconos ocultos de Windows está a la vista.</summary>
    public static bool IsOpen => HiddenIcons is not 0 and var window && IsWindowVisible(window);

    /// <summary>Se está usando la barra de Windows, que sigue transparente: mientras tanto no hay que esconderla del todo.</summary>
    public static bool IsBusy => Volatile.Read(ref _busy) > 0;
    private static int _busy;
    /// <summary>Por qué no se ha podido la última vez, para el registro.</summary>
    public static string Problem { get; private set; } = "";

    /// <summary>Dónde pone Windows el icono, o null si ahora no lo tiene: el programa se ha cerrado o lo ha quitado.</summary>
    /// <param name="windows">Las del programa: Windows lo busca por la ventana que lo puso.</param>
    public static ScreenRect? AreaOf(IEnumerable<nint> windows, uint? number, Guid? guid)
    {
        ScreenRect? At(IconId id) => Shell_NotifyIconGetRect(id with { Size = Marshal.SizeOf<IconId>() }, out var area) == 0 ? area : null;
        if (guid is { } known) return At(new() { Guid = known });
        return number is { } n ? windows.Select(w => At(new() { Window = w, Id = n })).FirstOrDefault(a => a is not null) : null;
    }

    /// <summary>Todas las ventanas de cada proceso, también las que no se ven, que son las que suelen poner el icono.</summary>
    public static ILookup<int, nint> Windows()
    {
        const nint messagesOnly = -3;
        var found = new List<nint>();
        EnumWindows((window, _) => { found.Add(window); return true; }, 0);
        const int most = 5000; // si una se cierra a mitad de camino, Windows vuelve a empezar
        for (nint window = 0, count = 0; count < most && (window = FindWindowExW(messagesOnly, window, null, null)) != 0; count++) found.Add(window);
        return found.Distinct().ToLookup(OpenWindows.ProcessOf);
    }

    /// <summary>
    /// Pulsa un icono oculto como si se pulsara en Windows: abre su ventana de iconos sin que se vea, con el icono justo debajo del ratón, y pulsa de verdad.
    /// Así el programa hace lo mismo que siempre y su menú sale donde está el ratón. Devuelve false si no se ha podido.
    /// </summary>
    /// <param name="area">Dónde lo tiene Windows en cada momento.</param>
    /// <param name="clicks">Cuántos clics se han dado ya: abrir la ventana tarda un poco y mientras puede llegar el segundo.</param>
    /// <param name="pressed">Se llama en cuanto se ha pulsado.</param>
    public static bool Press(Func<ScreenRect?> area, bool isRight, Func<int> clicks, Action pressed) => Borrow(items =>
    {
        const uint noSize = 1, noActivate = 0x10, showNow = 0x40;
        const nint topmost = -1;
        const int hide = 0;
        // Con varios idiomas hay más botones iguales. La flecha se llama «Mostrar iconos ocultos», y siempre es el primero.
        var buttons = items.Where(i => i.Id == "SystemTrayIcon").ToList();
        var arrow = buttons.FirstOrDefault(i => i.Name.Contains("ocult", StringComparison.OrdinalIgnoreCase) || i.Name.Contains("hidden", StringComparison.OrdinalIgnoreCase)) ?? buttons.MinBy(i => i.Area.Left);
        if (HiddenIcons is not 0 and var known) Taskbar.Veil(known, true); // antes de que salga, para que no se vea ni un instante
        try
        {
            // Si se cerró sin que Windows se enterara, la primera pulsación solo la da por cerrada.
            if (arrow is null || !IsOpen && (!Invoke(arrow.Element) || !Wait(() => IsOpen, 1000) && !(Invoke(arrow.Element) && Wait(() => IsOpen, 1500))))
            {
                Problem = $"la flecha no responde: {string.Join(" / ", buttons.Select(b => b.Name))}";
                return false;
            }
            var window = HiddenIcons;
            Taskbar.Veil(window, true);
            GetCursorPos(out var mouse);
            // Windows la recoloca mientras sale: se vuelve a poner hasta que el icono se queda debajo del ratón.
            var still = 0;
            bool IsUnder()
            {
                if (area() is not { } at || OpenWindows.AreaOf(window) is not { } box || at.Left < box.Left || at.Right > box.Right || at.Width <= 0) return false;
                var (x, y) = (mouse.X - (at.Left + at.Width / 2), mouse.Y - (at.Top + at.Height / 2));
                if (Math.Abs(x) <= 2 && Math.Abs(y) <= 2) return ++still >= 2;
                still = 0;
                SetWindowPos(window, topmost, box.Left + x, box.Top + y, 0, 0, noSize | noActivate | showNow);
                return false;
            }
            if (!Wait(IsUnder, 1200) || GetAncestor(WindowFromPoint(mouse), 2) != window)
            {
                Problem = $"el icono no queda debajo del ratón: {area() is not null}, {OpenWindows.AreaOf(window)?.Left},{OpenWindows.AreaOf(window)?.Top}, ratón {mouse.X},{mouse.Y}";
                return false;
            }
            var before = OpenWindows.Foreground;
            var count = isRight ? 1 : Math.Clamp(clicks(), 1, 2);
            const int between = 90; // más seguidos, Windows no los junta en un doble clic
            for (var i = 0; i < count; i++)
            {
                if (i > 0) Thread.Sleep(between);
                Click(isRight);
            }
            pressed();
            // Si llega ahora el segundo clic, cae en el icono de Windows.
            Wait(() => OpenWindows.Foreground is var front && front != before && IsProgram(front), isRight ? 250 : (int)GetDoubleClickTime());
            return true;
        }
        finally
        {
            ShowWindowAsync(HiddenIcons, hide);
            Wait(() => !IsOpen, 300);
            Restore();
        }
    });

    /// <summary>Deja la ventana de iconos ocultos de Windows a la vista, como estaba.</summary>
    public static void Restore() { if (HiddenIcons is not 0 and var window) Taskbar.Veil(window, false); }

    /// <summary>
    /// Va contando los clics desde el que se acaba de dar, mientras valga como doble clic. Se mira el propio botón:
    /// en ese momento el foco está pasando a la barra de Windows y el segundo clic no llega a ninguna ventana.
    /// </summary>
    public static Func<int> CountClicks()
    {
        const int swapped = 23, pause = 5;
        var key = GetSystemMetrics(swapped) != 0 ? 2 : 1;
        var (clicks, wasDown) = (1, false);
        GetAsyncKeyState(key); // olvida el que ya se ha dado
        var until = Environment.TickCount64 + GetDoubleClickTime();
        new Thread(() =>
        {
            for (; Environment.TickCount64 < until; Thread.Sleep(pause))
            {
                var state = GetAsyncKeyState(key);
                var isDown = state < 0;
                if (isDown && !wasDown || !isDown && !wasDown && (state & 1) != 0) Interlocked.Increment(ref clicks);
                wasDown = isDown;
            }
        }) { IsBackground = true, Name = "Doble clic" }.Start();
        return () => Volatile.Read(ref clicks);
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    // Los menús de los iconos también toman el foco, pero desde una ventana que no se ve.
    private static bool IsProgram(nint window)
    {
        const int smallest = 100;
        if (window == 0 || window == HiddenIcons || !IsWindowVisible(window) || OpenWindows.AreaOf(window) is not { } area || area.Width < smallest || area.Height < smallest) return false;
        return OpenWindows.ProcessOf(window) != OpenWindows.ProcessOf(Bar);
    }

    // Un pasito de ratón antes: Windows no enciende un icono que ha aparecido debajo hasta que se mueve.
    private static void Click(bool isRight)
    {
        const uint move = 1, leftDown = 2, leftUp = 4, rightDown = 8, rightUp = 16;
        const int swapped = 23; // para zurdos, los botones físicos van al revés
        var right = isRight != (GetSystemMetrics(swapped) != 0);
        mouse_event(move, 1, 0, 0, 0);
        mouse_event(move, -1, 0, 0, 0);
        Thread.Sleep(20);
        mouse_event(right ? rightDown : leftDown, 0, 0, 0, 0);
        Thread.Sleep(20);
        mouse_event(right ? rightUp : leftUp, 0, 0, 0, 0);
    }

    /// <summary>Pulsa uno de los iconos que Windows tiene a la vista junto al reloj, como si se pulsara allí.</summary>
    public static bool Click(Func<ScreenRect?> area) => Borrow(items =>
        area() is { } wanted && items.FirstOrDefault(i => i.Id == "NotifyItemIcon" && Math.Abs(i.Area.Left - wanted.Left) <= 3 && Math.Abs(i.Area.Right - wanted.Right) <= 3) is { } item && Invoke(item.Element));

    // La barra de Windows solo tiene sus botones cuando está sacada: se saca transparente, y al acabar se vuelve a esconder.
    private static bool Borrow(Func<List<Item>, bool> use)
    {
        const int showWithoutFocus = 8;
        Interlocked.Increment(ref _busy);
        try
        {
            var bar = Bar;
            if (bar == 0) return false;
            if (!IsWindowVisible(bar)) ShowWindowAsync(bar, showWithoutFocus);
            Wait(() => IsWindowVisible(bar), 500);
            List<Item> items = [];
            bool IsReady() => (items = Items(bar)).Any(i => i.Id == "SystemTrayIcon");
            // Si se oculta sola, sale al recibir el foco. Si ya lo tenía de antes no se entera: se le quita y se le da otra vez.
            const int tries = 7;
            for (var i = 0; ; i++)
            {
                if (i > 0) SetForegroundWindow(GetShellWindow());
                if (i % 2 == 0) SetForegroundWindow(bar);
                else KeySender.Press(0x5B, (byte)'B'); // Windows no siempre deja dar el foco a otra ventana; así la saca él
                if (Wait(IsReady, 250)) break;
                if (i + 1 < tries) continue;
                Problem = $"la barra no sale: {Taskbar.Describe()}";
                return false;
            }
            return use(items);
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { Problem = e.Message; return false; }
        finally { Interlocked.Decrement(ref _busy); }
    }

    private static bool Wait(Func<bool> isReady, int most)
    {
        var start = Environment.TickCount64;
        while (!isReady())
        {
            if (Environment.TickCount64 - start > most) return false;
            Thread.Sleep(10);
        }
        return true;
    }

    private static bool Invoke(IElement element)
    {
        const int invoke = 10000;
        return element.GetCurrentPattern(invoke, out var pattern) == 0 && pattern is not null && pattern.Invoke() == 0;
    }

    private static List<Item> Items(nint window)
    {
        const int descendants = 4;
        const uint inProcess = 1;
        var found = new List<Item>();
        if (CoCreateInstance(new("FF48DBA4-60EF-4201-AA87-54103EEF594E"), 0, inProcess, typeof(IAutomation).GUID, out var automation) != 0 || automation is null) return found;
        if (automation.ElementFromHandle(window, out var root) != 0 || root is null || automation.CreateTrueCondition(out var everything) != 0) return found;
        try
        {
            if (root.FindAll(descendants, everything, out var all) != 0 || all is null || all.Length(out var count) != 0) return found;
            for (var i = 0; i < count; i++)
                if (all.GetElement(i, out var element) == 0 && element is not null && element.CurrentAutomationId(out var id) == 0 && id is "SystemTrayIcon" or "NotifyItemIcon" &&
                    element.CurrentBoundingRectangle(out var area) == 0 && element.CurrentName(out var name) == 0) found.Add(new(element, name ?? "", id, area));
        }
        finally { Marshal.Release(everything); }
        return found;
    }
}
