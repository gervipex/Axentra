using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Axentra.Core;

/// <summary>Un programa que está usando el micrófono o la cámara.</summary>
/// <param name="Since">Desde cuándo.</param>
public sealed record CaptureUse(string Program, bool IsCamera, DateTime Since);

/// <summary>Quién usa ahora el micrófono y la cámara, que es lo que Windows enseña junto al reloj. Lo apunta él mismo en el registro.</summary>
public sealed class InUse(IRegistryStore registry, Func<string, bool> isRunning) : IDisposable
{
    public const string Place = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private const string Classic = "NonPackaged";

    [DllImport("advapi32.dll")] private static extern int RegNotifyChangeKeyValue(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, bool below, uint what, SafeHandle told, bool isAsync);

    private readonly AutoResetEvent _changed = new(false);
    private RegistryKey? _key;
    private IReadOnlyList<CaptureUse> _last = [];
    private bool _hasRead;

    /// <summary>Solo vuelve a leer si Windows avisa de que ha cambiado, o si alguien lo estaba usando.</summary>
    public IReadOnlyList<CaptureUse> Now()
    {
        if (!OperatingSystem.IsWindows()) return _last;
        if (_hasRead && _last.Count == 0 && _key is not null && !_changed.WaitOne(0)) return _last;
        const uint names = 1, values = 4, anyThread = 0x10000000;
        _key ??= Registry.CurrentUser.OpenSubKey(Place);
        // Primero se pide el aviso y luego se lee: lo que cambie entre medias no se pierde.
        if (_key is not null && RegNotifyChangeKeyValue(_key.Handle, true, names | values | anyThread, _changed.SafeWaitHandle, true) != 0) { _key.Dispose(); _key = null; }
        _hasRead = true;
        return _last = Read();
    }

    public IReadOnlyList<CaptureUse> Read()
    {
        var found = new List<CaptureUse>();
        foreach (var (kind, isCamera) in new[] { ("microphone", false), ("webcam", true) })
        {
            var place = $@"{Place}\{kind}";
            foreach (var app in registry.SubKeys(Hive.User, place))
                if (app != Classic && Since($@"{place}\{app}") is { } since) found.Add(new(NameOfPackage(app), isCamera, since));
            // Los programas de siempre van con su ruta, con # en vez de barras. Uno que se cerró de golpe se queda apuntado: por eso se mira si sigue abierto.
            foreach (var app in registry.SubKeys(Hive.User, $@"{place}\{Classic}"))
                if (Since($@"{place}\{Classic}\{app}") is { } since && app.Replace('#', '\\') is var path && isRunning(path)) found.Add(new(path, isCamera, since));
        }
        return found;
    }

    private DateTime? Since(string place)
    {
        if (registry.Get(Hive.User, place, "LastUsedTimeStop") is not 0L) return null; // sigue sin fecha de final
        var start = registry.Get(Hive.User, place, "LastUsedTimeStart") is long at ? at : 0;
        return start <= 0 ? null : DateTime.FromFileTimeUtc(start).ToLocalTime();
    }

    /// <summary>De «Microsoft.WindowsCamera_8wekyb3d8bbwe» queda «WindowsCamera».</summary>
    public static string NameOfPackage(string package) => package.Split('_')[0].Split('.')[^1];

    public void Dispose()
    {
        _key?.Dispose();
        _changed.Dispose();
    }
}
