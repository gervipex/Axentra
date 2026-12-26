using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>
/// Cuenta los clics que da la persona mientras está abierto el panel de iconos ocultos. Al pulsar uno, el foco pasa a la barra de Windows
/// y el segundo clic de un doble no llega a ninguna ventana de Axentra: por eso se escucha el ratón, y solo ese rato.
/// </summary>
public sealed class ClickCounter : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct HookData { public int X, Y, Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; public uint Private; }
    private delegate nint Callback(int code, nint message, ref HookData data);

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int kind, Callback callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, ref HookData data);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);

    private readonly Callback _callback; // mientras Windows lo use no puede recogerse
    private readonly ManualResetEventSlim _ready = new();
    private uint _thread;
    private int _last, _count;
    private volatile bool _isHeld;

    public ClickCounter()
    {
        _callback = OnMouse;
        new Thread(Listen) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Doble clic" }.Start();
    }

    /// <summary>Clics seguidos hasta ahora, con los descansos de un doble clic. Como poco 1.</summary>
    public int Count => Math.Max(1, Volatile.Read(ref _count));

    /// <summary>Tiene el botón apretado: mientras tanto Windows no hace caso de otra pulsación.</summary>
    public bool IsHeld => _isHeld;

    private void Listen()
    {
        const int lowLevelMouse = 14;
        _thread = GetCurrentThreadId();
        var hook = SetWindowsHookExW(lowLevelMouse, _callback, GetModuleHandleW(null), 0);
        _ready.Set();
        if (hook == 0) return;
        while (GetMessageW(out _, 0, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
    }

    private nint OnMouse(int code, nint message, ref HookData data)
    {
        const int leftDown = 0x201, leftUp = 0x202, rightDown = 0x204, rightUp = 0x205; // los dos, por si están cambiados para zurdos
        var isOwn = code != 0 || data.Extra == KeySender.Mark;
        if (!isOwn && message is leftUp or rightUp) _isHeld = false;
        if (!isOwn && message is leftDown or rightDown)
        {
            _isHeld = true;
            _count = data.Time - _last <= GetDoubleClickTime() ? _count + 1 : 1;
            _last = data.Time;
        }
        return CallNextHookEx(0, code, message, ref data);
    }

    public void Dispose()
    {
        const uint quit = 0x12;
        _ready.Wait();
        PostThreadMessageW(_thread, quit, 0, 0);
    }
}
