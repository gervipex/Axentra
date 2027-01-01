using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Axentra.Core;

/// <param name="Icon">Imagen PNG que guarda Windows, si la tiene.</param>
/// <param name="IsPromoted">La persona la tiene a la vista, no dentro de los iconos ocultos.</param>
/// <param name="Number">Con qué lo distingue Windows, junto con la ventana que lo puso.</param>
/// <param name="Guid">Con qué lo distingue Windows cuando no es por número.</param>
public sealed record TrayApp(string Path, string Name, byte[]? Icon, bool IsPromoted, uint? Number = null, Guid? Guid = null);

/// <summary>Programas abiertos que tienen icono junto al reloj. Windows 11 guarda la lista; en Windows 10 no se puede saber.</summary>
public static partial class TrayApps
{
    // Los controladores llevan además una clave de letras y números: «nv_dispi.inf_amd64_0a1b…».
    [GeneratedRegex(@"(?<=_(amd64|arm64|x86)_)[0-9a-f]+|\d+(\.\d+)*", RegexOptions.IgnoreCase)] private static partial Regex Version();

    /// <summary>Con qué se recuerda un programa oculto. Muchos cambian de carpeta en cada versión: los números no cuentan.</summary>
    public static string IdOf(string path) => PackageFamily.Of(path) ?? Version().Replace(path, "#").ToLowerInvariant();

    private const string Key = @"Control Panel\NotifyIconSettings";
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, nint user, out nint path);

    /// <summary>Los que Windows tiene ahora junto al reloj.</summary>
    public static IReadOnlyList<TrayApp> Now(IRegistryStore registry, Func<string, string> nameOf)
    {
        var running = Running();
        var windows = WindowsTray.Windows();
        return WithAxentra(List(registry, running.Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase), nameOf, app => AreaOf(app, running, windows) is not null), Environment.ProcessPath!);
    }

    public static bool IsAxentra(TrayApp app) => app.Path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>La lista la pide Axentra, así que está funcionando: sale la primera siempre, aunque Windows todavía no haya apuntado su icono.</summary>
    public static IReadOnlyList<TrayApp> WithAxentra(IReadOnlyList<TrayApp> apps, string own)
    {
        bool IsIt(TrayApp app) => app.Path.Equals(own, StringComparison.OrdinalIgnoreCase);
        return [apps.FirstOrDefault(IsIt) ?? new(own, "Axentra", null, false), .. apps.Where(a => !IsIt(a))];
    }

    private static ScreenRect? AreaOf(TrayApp app, ILookup<string, int> running, ILookup<int, nint> windows) =>
        WindowsTray.AreaOf(running[app.Path].SelectMany(id => windows[id]), app.Number, app.Guid);

    /// <param name="isThere">Windows guarda también los de programas que ya no tienen icono, aunque sigan abiertos.</param>
    public static IReadOnlyList<TrayApp> List(IRegistryStore registry, IReadOnlySet<string> running, Func<string, string> nameOf, Func<TrayApp, bool> isThere)
    {
        var found = new List<TrayApp>();
        var byId = running.DistinctBy(IdOf).ToDictionary(IdOf);
        foreach (var id in registry.SubKeys(Hive.User, Key))
        {
            var key = $@"{Key}\{id}";
            if (registry.Get(Hive.User, key, "ExecutablePath") is not string stored) continue;
            var path = Expand(stored);
            var guid = Guid.TryParse(registry.Get(Hive.User, key, "IconGuid") as string, out var known) ? known : (Guid?)null;
            // Al actualizarse, muchos programas cambian de carpeta y Windows conserva la vieja.
            if (!running.Contains(path) && !byId.TryGetValue(IdOf(path), out path!) || IsOwn(path) && guid != SafeRemoval) continue;
            var app = new TrayApp(path, guid == SafeRemoval ? "Quitar hardware con seguridad" : nameOf(path), registry.Get(Hive.User, key, "IconSnapshot") as byte[], registry.Get(Hive.User, key, "IsPromoted") is 1,
                registry.Get(Hive.User, key, "UID") is int number ? (uint)number : null, guid);
            if (isThere(app)) found.Add(app);
        }
        return Single(Single(found, a => a.Path), a => a.Name).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // Un programa puede tener varios iconos, o varios procesos con el mismo nombre: sale una vez. Si se llaman distinto son cosas distintas.
    private static IEnumerable<TrayApp> Single(IEnumerable<TrayApp> apps, Func<TrayApp, string> by) =>
        apps.GroupBy(by, StringComparer.CurrentCultureIgnoreCase).Select(g => g.FirstOrDefault(a => a.IsPromoted) ?? g.First());

    // El de sacar un USB es del Explorador, pero no tiene otro botón.
    private static readonly Guid SafeRemoval = new("7820AE78-23E3-4229-82C1-E41CB67D5B9C");

    // Los de Windows (red, sonido, batería) ya tienen su propio botón.
    private static bool IsOwn(string path) => path.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows escribe «{identificador}\App\app.exe» para no poner la carpeta entera.</summary>
    public static string Expand(string path)
    {
        var end = path.IndexOf('}');
        if (end < 0 || !Guid.TryParse(path[..(end + 1)], out var folder) || !OperatingSystem.IsWindows()) return path;
        var failed = SHGetKnownFolderPath(folder, 0, 0, out var text) != 0;
        try { return failed ? path : Marshal.PtrToStringUni(text) + path[(end + 1)..]; }
        finally { Marshal.FreeCoTaskMem(text); }
    }

    // Los procesos de cada programa.
    private static ILookup<string, int> Running() => ProcessService.Paths().ToLookup(p => p.Path, p => p.Id, StringComparer.OrdinalIgnoreCase);

    // El icono de NVIDIA lo pone un servicio suyo, que se llama «NVIDIA Container» y no enseña nada si se abre.
    private static bool IsNvidia(string path) => path.EndsWith(@"\NVDisplay.Container.exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(@"\nvcontainer.exe", StringComparison.OrdinalIgnoreCase);

    public static string NameOf(string path)
    {
        if (IsNvidia(path)) return "NVIDIA";
        var name = File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileDescription : null;
        return string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileNameWithoutExtension(path) : WindowsNames.Translate(name, path);
    }

    /// <summary>Pulsa su icono oculto de Windows. Devuelve false si no se ha podido.</summary>
    public static bool Press(TrayApp app, bool isRight, ClickCounter clicks, Action pressed)
    {
        var (running, windows) = (Running(), WindowsTray.Windows());
        return WindowsTray.Press(() => AreaOf(app, running, windows), isRight, clicks, pressed);
    }

    /// <summary>
    /// Pulsa su icono de Windows, que hace lo que el programa quiera. Si no se puede, pone delante su ventana si la tiene. Si no, lo abre otra vez, que es como casi todos la enseñan, y si aun así no sale, saca la que tenga escondida.
    /// Puede tardar unos segundos.
    /// </summary>
    public static void Open(TrayApp app)
    {
        if (app.Guid == SafeRemoval) { Process.Start(new ProcessStartInfo("control.exe", "hotplug.dll"))?.Dispose(); return; }
        if (app.Path.EndsWith("SecurityHealthSystray.exe", StringComparison.OrdinalIgnoreCase)) { Process.Start(new ProcessStartInfo("explorer.exe", "windowsdefender:"))?.Dispose(); return; }
        if (app.IsPromoted && WindowsTray.Click(() => AreaOf(app, Running(), WindowsTray.Windows()))) return;
        // Las de la tienda no se pueden abrir por su archivo.
        var store = PackageFamily.Of(app.Path) is { } family ? StoreApps.List().FirstOrDefault(i => PackageFamily.Of(i.Path) == family) : null;
        var id = IdOf(app.Path);
        bool IsSame(string path) => IdOf(path) == id;
        OpenWindow? Find() => OpenWindows.List().FirstOrDefault(w => IsSame(w.Path));
        if (Find() is { } open) { OpenWindows.Activate(open.Handle); return; }
        if (IsNvidia(app.Path))
        {
            if (Launcher.StartMenu().Concat(StoreApps.List()).FirstOrDefault(i => i.Name.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase)) is { } panel) Launcher.Open(panel);
            return;
        }
        // El acceso del menú Inicio lleva las opciones con las que se abre; el archivo suelto, no.
        var shortcut = store is null ? Launcher.StartMenu().FirstOrDefault(i => i.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && Apps.TargetOf(i.Path).Equals(app.Path, StringComparison.OrdinalIgnoreCase) && !Apps.IsExtra(i)) : null;
        Launcher.Open(store ?? shortcut ?? new(app.Name, app.Path));
        for (var i = 0; i < 8; i++)
        {
            Thread.Sleep(250);
            if (Find() is not { } shown) continue;
            OpenWindows.Activate(shown.Handle);
            return;
        }
        OpenWindows.ShowHidden(IsSame);
    }
}

public static class Bluetooth
{
    [StructLayout(LayoutKind.Sequential)] private struct RadioSearch { public uint Size; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceSearch { public uint Size; public int Authenticated, Remembered, Unknown, Connected, Inquiry; public byte Timeout; public nint Radio; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Device
    {
        public uint Size; public ulong Address; public uint Class; public int Connected, Remembered, Authenticated;
        public ulong Seen1, Seen2, Used1, Used2; // dos fechas de 16 bytes
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
    }
    [DllImport("bthprops.cpl")] private static extern nint BluetoothFindFirstRadio(ref RadioSearch search, out nint radio);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindRadioClose(nint find);
    [DllImport("bthprops.cpl")] private static extern nint BluetoothFindFirstDevice(ref DeviceSearch search, ref Device device);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindNextDevice(nint find, ref Device device);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindDeviceClose(nint find);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);

    /// <summary>Tiene Bluetooth y está encendido.</summary>
    public static bool IsOn => WithRadio(_ => true);

    internal static bool WithRadio(Func<nint, bool> work)
    {
        try
        {
            var search = new RadioSearch { Size = 4 };
            var find = BluetoothFindFirstRadio(ref search, out var radio);
            if (find == 0) return false;
            try { return work(radio); }
            finally { CloseHandle(radio); BluetoothFindRadioClose(find); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    public static IReadOnlyList<string> Connected() => Find(onlyConnected: true).Select(d => d.Name).ToList();

    /// <summary>Los conectados y, detrás, los de sonido que se pueden conectar desde aquí.</summary>
    public static IReadOnlyList<BluetoothDevice> Devices() => List(Find(onlyConnected: false), BluetoothLink.WithSound());

    public static IReadOnlyList<BluetoothDevice> List(IEnumerable<BluetoothDevice> found, IReadOnlyList<string> withSound) =>
        found.Select(d => d with { CanConnect = withSound.Any(s => s.Contains(BluetoothLink.TextOf(d.Address), StringComparison.Ordinal)) })
            .Where(d => d.IsConnected || d.CanConnect).OrderByDescending(d => d.IsConnected).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    private static List<BluetoothDevice> Find(bool onlyConnected)
    {
        var devices = new List<BluetoothDevice>();
        try
        {
            var search = new DeviceSearch { Size = (uint)Marshal.SizeOf<DeviceSearch>(), Connected = 1, Remembered = onlyConnected ? 0 : 1, Authenticated = onlyConnected ? 0 : 1 };
            var device = new Device { Size = (uint)Marshal.SizeOf<Device>() };
            var find = BluetoothFindFirstDevice(ref search, ref device);
            if (find == 0) return devices;
            do { if (device.Name.Length > 0) devices.Add(new(device.Address, device.Name, device.Connected != 0, false)); } while (BluetoothFindNextDevice(find, ref device));
            BluetoothFindDeviceClose(find);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return devices;
    }

    // La antena solo se enciende y se apaga con una función de Windows que .NET no trae: se llama desde PowerShell.
    private const string FindRadio = """
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
        function Wait-For($operation, $type) { $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation)); [void]$task.Wait(8000); $task.Result }
        [void][Windows.Devices.Radios.Radio, Windows.System.Devices, ContentType = WindowsRuntime]
        $radio = Wait-For ([Windows.Devices.Radios.Radio]::GetRadiosAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]]) | Where-Object { $_.Kind -eq 'Bluetooth' } | Select-Object -First 1

        """;

    /// <summary>null si el PC no tiene Bluetooth.</summary>
    public static async Task<bool?> ReadAsync()
    {
        if (IsOn) return true;
        var result = await Shell.PowerShellAsync(FindRadio + "if ($radio) { \"$($radio.State)\" } else { 'None' }", 20);
        return result.ExitCode == 0 ? result.Output.Trim() switch { "On" => true, "Off" => false, _ => null } : null;
    }

    public static async Task<bool> TurnAsync(bool on)
    {
        var state = on ? "On" : "Off";
        var result = await Shell.PowerShellAsync(FindRadio + $$"""
            [void](Wait-For ([Windows.Devices.Radios.Radio]::RequestAccessAsync()) ([Windows.Devices.Radios.RadioAccessStatus]))
            "$(Wait-For ($radio.SetStateAsync('{{state}}')) ([Windows.Devices.Radios.RadioAccessStatus]))"
            """, 30);
        return result.ExitCode == 0 && result.Output.Contains("Allowed");
    }
}

public sealed record InputLanguage(nint Layout, string Short, string Name);

/// <summary>Idiomas del teclado, los que se cambian con Windows + Espacio.</summary>
public static class InputLanguages
{
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, [Out] nint[]? layouts);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int id);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint w, nint l);

    public static IReadOnlyList<InputLanguage> All()
    {
        var layouts = new nint[GetKeyboardLayoutList(0, null)];
        GetKeyboardLayoutList(layouts.Length, layouts);
        return layouts.Select(Describe).ToList();
    }

    public static InputLanguage Current(nint window) => Describe(GetKeyboardLayout(GetWindowThreadProcessId(window, out _)));

    public static InputLanguage Describe(nint layout)
    {
        try
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo((int)((long)layout & 0xFFFF));
            var name = culture.NativeName;
            return new(layout, culture.TwoLetterISOLanguageName.ToUpperInvariant(), char.ToUpper(name[0], culture) + name[1..]);
        }
        catch (System.Globalization.CultureNotFoundException) { return new(layout, "?", "Otro teclado"); }
    }

    public static void Use(InputLanguage language, nint window) => PostMessageW(window, 0x50, 0, language.Layout);
}
