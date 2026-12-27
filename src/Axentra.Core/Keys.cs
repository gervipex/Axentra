using System.Runtime.InteropServices;
using System.Text;

namespace Axentra.Core;

/// <summary>Lo que hace una tecla reasignada. Path solo se usa para abrir una app.</summary>
public sealed record KeyAction(string Id, string? Path = null)
{
    public const string Original = "original", None = "nada", OpenApp = "app", Launcher = "lanzador", LockWindowsKey = "bloquear-windows";
    public static KeyAction Keep { get; } = new(Original);
}

/// <param name="Keys">Teclas que se pulsan juntas; vacío si la acción no es una combinación.</param>
public sealed record ActionInfo(string Id, string Name, bool Repeats, params byte[] Keys);

public static class KeyActions
{
    private const byte Win = 0x5B, Ctrl = 0x11, Shift = 0x10;

    public static IReadOnlyList<ActionInfo> All { get; } =
    [
        new(KeyAction.Original, "Tecla original", true), new(KeyAction.None, "No hacer nada", false),
        new("silenciar", "Silenciar", false, 0xAD), new("bajar-volumen", "Bajar volumen", true, 0xAE), new("subir-volumen", "Subir volumen", true, 0xAF),
        new("reproducir", "Reproducir / pausa", false, 0xB3), new("anterior", "Canción anterior", false, 0xB1), new("siguiente", "Canción siguiente", false, 0xB0),
        new("microfono", "Silenciar el micrófono", false), new("camara", "Permiso de la cámara", false), new("myasus", "MyASUS", false),
        new("bajar-brillo", "Bajar brillo", true), new("subir-brillo", "Subir brillo", true),
        new("proyectar", "Proyectar pantalla", false, Win, (byte)'P'),
        new("captura", "Impr Pant", false, 0x2C), new("recortar", "Recortar la pantalla", false, Win, Shift, (byte)'S'),
        new("bloquear", "Bloquear el PC", false), new(KeyAction.LockWindowsKey, "Bloquear tecla Windows", false),
        new("panel-tactil", "Panel táctil sí o no", false, Win, Ctrl, 0x87),
        new("escritorio", "Mostrar el escritorio", false, Win, (byte)'D'), new("ventanas", "Ver todas las ventanas", false, Win, 0x09),
        new("buscar", "Buscar en Windows", false, Win, (byte)'S'), new("explorador", "Explorador de archivos", false, Win, (byte)'E'),
        new("configuracion", "Configuración de Windows", false, Win, (byte)'I'), new("dictado", "Dictar por voz", false, Win, (byte)'H'),
        new("emojis", "Emojis", false, Win, 0xBE), new("tareas", "Administrador de tareas", false, Ctrl, Shift, 0x1B),
        new("calculadora", "Calculadora", false, 0xB7), new("equipo", "Este equipo", false, 0xB6), new("correo", "Correo", false, 0xB4), new("navegador", "Navegador de internet", false, 0xAC), new(KeyAction.Launcher, "Lanzador de Axentra", false), new(KeyAction.OpenApp, "Abrir una app…", false),
    ];

    public static ActionInfo Find(string id) => All.FirstOrDefault(a => a.Id == id) ?? All[0];

    /// <summary>La acción que corresponde a una tecla pulsada junto con Ctrl, Mayús, Alt o Windows; null si no es ninguna.</summary>
    public static string? Identify(int key, IReadOnlySet<int> with)
    {
        if (key == 'L' && with.SetEquals([Win])) return "bloquear";
        return All.FirstOrDefault(a => a.Keys.Length > 0 && a.Keys[^1] == key && with.SetEquals(a.Keys[..^1].Select(k => (int)k)))?.Id;
    }

    /// <summary>Hace lo que no depende de la interfaz.</summary>
    public static void Run(KeyAction action)
    {
        var info = Find(action.Id);
        if (info.Keys.Length > 0) KeySender.Press(info.Keys);
        else if (action.Id == "bajar-brillo") Brightness.Step(-10);
        else if (action.Id == "subir-brillo") Brightness.Step(10);
        else if (action.Id == "microfono") Volume.ToggleMicrophone();
        else if (action.Id == "camara") Launcher.OpenSettings("privacy-webcam");
        else if (action.Id == "myasus") Launcher.Open(StoreApps.List().FirstOrDefault(a => a.Path.Contains("ASUSPCAssistant", StringComparison.OrdinalIgnoreCase)) ?? throw new FileNotFoundException("MyASUS no está instalada."));
        else if (action.Id == "bloquear") Desktop.Lock();
        else if (action is { Id: KeyAction.OpenApp, Path: { } path }) Launcher.Open(Launcher.FromPath(path));
    }
}

public sealed class KeySettings
{
    public const int F1 = 0x70, F12 = 0x7B;

    public bool Enabled { get; set; }
    /// <summary>true: F1 a F12 hacen su acción. false: son teclas F normales.</summary>
    public bool ActionsFirst { get; set; } = true;
    /// <summary>Código de la tecla en Windows y lo que hace.</summary>
    public Dictionary<int, KeyAction> Functions { get; set; } = Defaults();
    public Dictionary<int, KeyAction> Others { get; set; } = [];
    public Dictionary<int, string> Names { get; set; } = [];
    /// <summary>El dibujo elegido para cada teclado.</summary>
    public Dictionary<string, string> Shapes { get; set; } = [];
    /// <summary>Lo que ha dicho la persona de cada aparato: si es un teclado o no. Manda sobre lo que parece.</summary>
    public Dictionary<string, bool> IsKeyboard { get; set; } = [];
    public bool Counts(ConnectedKeyboard keyboard) => IsKeyboard.TryGetValue(keyboard.Id, out var said) ? said : !keyboard.IsMouse;
    /// <summary>El último teclado que se vio en su pantalla; null si ninguno.</summary>
    public string? Keyboard { get; set; }

    /// <summary>El dibujo de un teclado: el elegido, el que dice su nombre o el que trae de serie.</summary>
    public string ShapeOf(ConnectedKeyboard keyboard, ComputerInfo computer) =>
        keyboard.Id.Length > 0 || !computer.IsLaptop ? Shapes.GetValueOrDefault(keyboard.Id) ?? Board.Guess(keyboard.Name) ?? Board.Compact : Board.IdFor(computer);

    public KeyAction ActionOf(int key) => (IsFunction(key) ? Functions : Others).GetValueOrDefault(key) ?? KeyAction.Keep;

    public void Set(int key, KeyAction action, string name)
    {
        if (IsFunction(key)) Functions[key] = action;
        else if (action == KeyAction.Keep) { Others.Remove(key); Names.Remove(key); }
        else (Others[key], Names[key]) = (action, name);
    }

    public void Use(KeyTemplate template)
    {
        for (var i = 0; i < template.Icons.Length; i++) Functions[F1 + i] = new(template.Icons[i]);
        ActionsFirst = true;
    }

    /// <summary>
    /// Las teclas F que siguen tal cual con los dibujos de otro equipo pasan a los de este. En un portátil ASUS también las que no se han tocado
    /// y las que se pusieron con la lista de antes de la 0.8.2, que tenía mal F9, F10 y F12. Devuelve true si ha cambiado algo.
    /// </summary>
    public bool Fit(ComputerInfo computer)
    {
        if (KeyTemplates.For(computer) is not { } own) return false;
        var wrong = KeyTemplates.All.Where(t => t != own).Select(t => t.Icons).ToList();
        if (computer.IsAsusLaptop)
        {
            wrong.Add([.. Defaults().OrderBy(d => d.Key).Select(d => d.Value.Id)]);
            wrong.Add(["silenciar", "bajar-volumen", "subir-volumen", "bajar-brillo", "subir-brillo", "panel-tactil", KeyAction.Original, "proyectar", "bloquear", KeyAction.Original, "recortar", KeyAction.Original]);
        }
        var now = Enumerable.Range(F1, 12).Select(k => ActionOf(k)).ToList();
        if (!wrong.Any(icons => now.SequenceEqual(icons.Select(id => new KeyAction(id))))) return false;
        var mode = ActionsFirst;
        Use(own);
        ActionsFirst = mode;
        return true;
    }

    public static bool IsFunction(int key) => key is >= F1 and <= F12;
    public static bool CanChange(int key) => IsFunction(key) || CanAdd(key);

    public static Dictionary<int, KeyAction> Defaults() => new[]
        { "proyectar", "bajar-brillo", "subir-brillo", KeyAction.Original, "silenciar", "bajar-volumen", "subir-volumen", "reproducir",
          "captura", KeyAction.LockWindowsKey, "panel-tactil", "calculadora" }
        .Select((id, i) => (Key: F1 + i, Action: new KeyAction(id))).ToDictionary(p => p.Key, p => p.Action);

    /// <summary>Teclas sin las que no se podría escribir o moverse con normalidad.</summary>
    public static bool CanAdd(int key) => key is > 7 and < 0xFF and not (>= 0x30 and <= 0x5A) and not (>= F1 and <= F12)
        and not (0x08 or 0x09 or 0x0D or 0x10 or 0x11 or 0x12 or 0x1B or 0x20 or 0x2E or 0x5B or 0x5C) and not (>= 0x25 and <= 0x28)
        and not (>= 0xA0 and <= 0xA5) and not (>= 0xBA and <= 0xC0) and not (>= 0xDB and <= 0xE2);
}

public enum KeyOutcome { Pass, Block, Run, OpenLauncher, SwitchMode }

/// <summary>Decide qué hacer con cada pulsación, sin tocar Windows.</summary>
public sealed class KeyRouter
{
    private const int LeftWin = 0x5B, RightWin = 0x5C, Escape = 0x1B;
    private readonly HashSet<int> _blocked = [];
    private bool _windowsAlone;

    public KeySettings Keys { get; set; } = new();
    public bool WindowsKeyOpensLauncher { get; set; }
    public bool WindowsKeyLocked { get; set; }

    /// <param name="modifier">Ctrl, Alt, Mayús o Windows están pulsadas.</param>
    public (KeyOutcome Outcome, KeyAction? Action) Handle(int key, bool down, bool modifier, bool ctrlAlt)
    {
        if (!down)
        {
            // Si no se dejó pasar la pulsación, tampoco se deja pasar que se suelta.
            if (_blocked.Remove(key)) return (KeyOutcome.Block, null);
            var alone = key is LeftWin or RightWin && _windowsAlone;
            if (alone) _windowsAlone = false;
            return (alone && WindowsKeyOpensLauncher ? KeyOutcome.OpenLauncher : KeyOutcome.Pass, null);
        }
        if (key is LeftWin or RightWin)
        {
            if (WindowsKeyLocked) { _blocked.Add(key); return (KeyOutcome.Block, null); }
            _windowsAlone = !modifier || _windowsAlone; // mantenerla pulsada repite la pulsación
            return (KeyOutcome.Pass, null);
        }
        _windowsAlone = false;
        if (!Keys.Enabled) return (KeyOutcome.Pass, null);
        if (key == Escape && ctrlAlt)
            return (_blocked.Add(key) ? KeyOutcome.SwitchMode : KeyOutcome.Block, null);
        var function = KeySettings.IsFunction(key);
        if (modifier || function && !Keys.ActionsFirst) return (KeyOutcome.Pass, null);
        if (!(function ? Keys.Functions : Keys.Others).TryGetValue(key, out var action) || action.Id == KeyAction.Original) return (KeyOutcome.Pass, null);
        var first = _blocked.Add(key);
        if (action.Id == KeyAction.None || !first && !KeyActions.Find(action.Id).Repeats) return (KeyOutcome.Block, null);
        return (KeyOutcome.Run, action);
    }
}

public static class KeySender
{
    /// <summary>Marca de las pulsaciones de Axentra, para no volver a tratarlas.</summary>
    public const nint Mark = 0x4158454E;

    [StructLayout(LayoutKind.Sequential)] private struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public nint Extra; }
    // La parte de ratón es la más grande de las que admite Windows y fija el tamaño.
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct Input { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KeyInput Key; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);

    private static Input Make(byte key, bool up)
    {
        const uint extended = 1, release = 2;
        var isExtended = key is 0x5B or 0x5C or 0x2C || key is >= 0xA6 and <= 0xB7 or >= 0x25 and <= 0x28; // sin eso las flechas serían las del teclado numérico
        return new() { Type = 1, Key = new() { Key = key, Flags = (up ? release : 0) | (isExtended ? extended : 0), Extra = Mark } };
    }

    /// <summary>Pulsa las teclas en orden y las suelta al revés.</summary>
    public static void Press(params byte[] keys)
    {
        Input[] all = [.. keys.Select(k => Make(k, false)), .. keys.Reverse().Select(k => Make(k, true))];
        SendInput((uint)all.Length, all, Marshal.SizeOf<Input>());
    }

    private const byte Nothing = 0xE8; // Windows no le da ningún uso

    /// <summary>
    /// Con la tecla Windows pulsada, basta otra pulsación para que no abra el menú Inicio al soltarla. Se hace al empezar:
    /// si el PC va cargado, Windows no espera a Axentra al soltarla y abriría los dos.
    /// </summary>
    public static void MuteWindowsKey() => Press(Nothing);

    /// <summary>El menú Inicio o su buscador están delante.</summary>
    public static bool IsStartOpen => IsStart(OpenWindows.Foreground);
    public static bool IsStart(nint window) => ProcessService.PathOf(OpenWindows.ProcessOf(window)) is { } path &&
        Path.GetFileNameWithoutExtension(path) is "StartMenuExperienceHost" or "SearchHost" or "SearchApp";
    public static void CloseStart() => Press(0x1B);

    /// <summary>Suelta la tecla Windows sin que se abra el menú Inicio: antes pulsa una tecla que no existe.</summary>
    public static void ReleaseWindowsKey(byte key)
    {
        const byte control = 0xA2; // por si una versión de Windows no cuenta la que no tiene uso
        Input[] all = [Make(Nothing, false), Make(Nothing, true), Make(control, false), Make(control, true), Make(key, true)];
        SendInput((uint)all.Length, all, Marshal.SizeOf<Input>());
    }
}

/// <summary>Escucha el teclado mientras existe, menos cuando hay un juego. No guarda ni envía nada de lo que se escribe.</summary>
public sealed class KeyHook : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct HookData { public int Key, Scan, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; public uint Private; }
    private delegate nint Callback(int code, nint message, ref HookData data);

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int kind, Callback callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, ref HookData data);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint message, nint w, nint l);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetKeyNameTextW(int data, StringBuilder text, int size);

    private readonly Func<int, bool, string, bool> _handle;
    private readonly Callback _callback; // mientras Windows lo use no puede recogerse
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;

    /// <param name="handle">Tecla, si se pulsa, y su nombre. Devuelve true para que Windows no la reciba. Tiene que ser rápido.</param>
    public KeyHook(Func<int, bool, string, bool> handle)
    {
        (_handle, _callback) = (handle, OnKey);
        // Un hilo propio: si la interfaz se retrasa, escribir no se retrasa.
        _thread = new Thread(Listen) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Teclado" };
        _thread.Start();
        _ready.Wait();
        if (!IsActive) throw new InvalidOperationException("Windows no ha dejado usar las teclas.");
    }

    public bool IsActive { get; private set; }
    /// <summary>Hay un juego y no se escucha nada.</summary>
    public bool IsPaused { get; private set; }
    /// <summary>Última tecla recibida, en <see cref="Environment.TickCount64"/>.</summary>
    public long LastKey { get; private set; }

    private void Listen()
    {
        const uint timer = 0x113, everySecond = 1000;
        _threadId = GetCurrentThreadId();
        Check();
        IsActive = _hook != 0 || IsPaused;
        _ready.Set();
        if (!IsActive) return;
        // Al pasar delante se sabe en el momento; el segundo es para el que se agranda después.
        using var front = new OpenWindows.FrontWatch(_ => Check());
        SetTimer(0, 0, everySecond, 0);
        while (GetMessageW(out var message, 0, 0, 0) > 0)
            if (message.Id == timer) Check();
        Unhook();
    }

    [DllImport("user32.dll")] private static extern nint SetTimer(nint window, nint id, uint milliseconds, nint callback);

    private readonly Games.Watch _games = new();
    private nint _hook;

    private void Check()
    {
        const int lowLevelKeyboard = 13;
        var isPlaying = _games.IsPlaying();
        // Con Alt + Tab a medias se espera: si no, no se oiría que se suelta.
        if (isPlaying && _hook != 0 && AnyModifier) return;
        if (isPlaying) Unhook();
        else if (_hook == 0) _hook = SetWindowsHookExW(lowLevelKeyboard, _callback, GetModuleHandleW(null), 0);
        IsPaused = isPlaying;
    }

    private void Unhook()
    {
        if (_hook != 0) UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    private nint OnKey(int code, nint message, ref HookData data)
    {
        const int keyDown = 0x100, systemKeyDown = 0x104, extended = 1;
        if (code == 0 && data.Extra != KeySender.Mark)
        {
            LastKey = Environment.TickCount64;
            var name = new StringBuilder(64);
            GetKeyNameTextW(data.Scan << 16 | ((data.Flags & extended) != 0 ? 1 << 24 : 0), name, name.Capacity);
            if (_handle(data.Key, message is keyDown or systemKeyDown, name.ToString())) return 1;
        }
        return CallNextHookEx(0, code, message, ref data);
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);

    /// <summary>La ventana en la que se está escribiendo es de este programa.</summary>
    public static bool OwnWindowIsActive => GetWindowThreadProcessId(GetForegroundWindow(), out var process) != 0 && process == Environment.ProcessId;

    public static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    /// <summary>También si se ha pulsado y soltado desde la última vez que se preguntó.</summary>
    public static bool WasPressed(int key) => GetAsyncKeyState(key) != 0;
    public static bool AnyModifier => IsDown(0x10) || IsDown(0x11) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C);
    public static bool CtrlAlt => IsDown(0x11) && IsDown(0x12);

    public void Dispose()
    {
        const uint quit = 0x12;
        PostThreadMessageW(_threadId, quit, 0, 0);
        _thread.Join(1000);
        _ready.Dispose();
    }
}

/// <summary>Brillo de la pantalla de un portátil. Los monitores externos no lo admiten.</summary>
public static class Brightness
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize, out int returned, nint overlapped);

    private const uint Query = 0x230498;

    private static Microsoft.Win32.SafeHandles.SafeFileHandle Open() => CreateFileW(@"\\.\LCD", 0xC0000000, 3, 0, 3, 0, 0);

    /// <summary>De 0 a 100; null si la pantalla no lo permite.</summary>
    public static int? Read()
    {
        using var screen = Open();
        return screen.IsInvalid ? null : Read(screen);
    }

    private static int? Read(Microsoft.Win32.SafeHandles.SafeFileHandle screen)
    {
        var now = new byte[3]; // con batería o enchufado, nivel con batería y nivel enchufado
        return DeviceIoControl(screen, Query, null, 0, now, now.Length, out _, 0) ? now[0] == 1 ? now[2] : now[1] : null;
    }

    public static void Step(int change)
    {
        if (Read() is { } now) Set(now + change);
    }

    /// <summary>Pone el nivel más parecido de los que admite la pantalla.</summary>
    public static void Set(int percent)
    {
        const uint supported = 0x230494, set = 0x23049C;
        using var screen = Open();
        var levels = new byte[256];
        if (screen.IsInvalid || !DeviceIoControl(screen, supported, null, 0, levels, levels.Length, out var count, 0) || count == 0) return;
        var level = levels.Take(count).MinBy(l => Math.Abs(l - percent));
        DeviceIoControl(screen, set, [3, level, level], 3, null, 0, out _, 0);
    }
}
