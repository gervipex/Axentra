using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>
/// Escucha los avisos que Windows da cada vez que un programa enseña un fotograma, como hace PresentMon.
/// No entra en el juego ni lo modifica. Hace falta ser administrador o estar en «Usuarios del registro de rendimiento».
/// </summary>
public sealed class FrameTrace : IDisposable
{
    // Con el primero basta. Los otros son por si queda una escucha anterior que Windows no deja cerrar.
    private static readonly string[] Names = ["Axentra FPS", "Axentra FPS 2", "Axentra FPS 3"];
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), Direct3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9"), Kernel = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    private const ushort DxgiPresent = 42, DxgiPresentLayers = 55, D3D9Present = 1, KernelPresent = 184;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint StartTraceW(out ulong session, string name, nint properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint ControlTraceW(ulong session, string? name, nint properties, uint code);
    [DllImport("advapi32.dll")] private static extern uint EnableTraceEx2(ulong session, in Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, nint parameters);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ulong OpenTraceW(nint log);
    [DllImport("advapi32.dll")] private static extern uint ProcessTrace(in ulong trace, uint count, nint start, nint end);
    [DllImport("advapi32.dll")] private static extern uint CloseTrace(ulong trace);
    private delegate void EventCallback(nint record);

    [StructLayout(LayoutKind.Sequential)] private struct FilterDescriptor { public ulong Data; public uint Size, Type; }
    [StructLayout(LayoutKind.Sequential)] private struct EnableParameters { public uint Version, Property, Control; public Guid Source; public nint Filter; public uint FilterCount; }

    private readonly EventCallback _callback; // Windows lo llama mientras dura: no puede recogerlo el recolector
    private readonly FrameMeter _direct = new(), _kernel = new();
    private readonly ulong _session, _trace;
    private readonly string _name = Names[0];
    private volatile int _process;

    /// <exception cref="Win32Exception">Windows no da permiso.</exception>
    public FrameTrace()
    {
        _callback = OnEvent;
        const uint alreadyExists = 183;
        var error = alreadyExists;
        foreach (var name in Names)
        {
            _name = name;
            error = Start(name, out _session);
            // Quedó de un cierre brusco, o la de hace un momento se está cerrando todavía.
            for (var i = 0; error == alreadyExists && i < 3; i++)
            {
                Stop(name, 0);
                Thread.Sleep(100 * i);
                error = Start(name, out _session);
            }
            if (error != alreadyExists) break;
        }
        if (error != 0) throw new Win32Exception((int)error);
        const ulong kernelPresent = 0x8000001;
        Listen(Dxgi, ulong.MaxValue >> 16, DxgiPresent, DxgiPresentLayers);
        Listen(Direct3D9, ulong.MaxValue >> 16, D3D9Present);
        Listen(Kernel, kernelPresent, KernelPresent);
        _trace = Open();
        if (_trace == ulong.MaxValue)
        {
            var failure = Marshal.GetLastWin32Error();
            Stop(_name, _session);
            throw new Win32Exception(failure);
        }
        var trace = _trace;
        new Thread(() => ProcessTrace(trace, 1, 0, 0)) { IsBackground = true, Name = "Fotogramas", Priority = ThreadPriority.BelowNormal }.Start();
    }

    /// <summary>Programa que se cuenta.</summary>
    public int Process
    {
        get => _process;
        set
        {
            if (value == _process) return;
            _process = value;
            _direct.Clear();
            _kernel.Clear();
        }
    }

    /// <summary>null si el programa lleva un rato sin dibujar.</summary>
    public FrameReading? Read()
    {
        // Vulkan y OpenGL no avisan por DirectX, pero sí al llegar a la tarjeta gráfica.
        var reading = _direct.Read() is { } direct && IsRecent(direct) ? direct : _kernel.Read();
        return reading is not null && IsRecent(reading) ? reading : null;
    }

    private static bool IsRecent(FrameReading reading) => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency - reading.Last < 3000;

    private void OnEvent(nint record)
    {
        const int processAt = 12, timeAt = 16, providerAt = 24, idAt = 40;
        if (Marshal.ReadInt32(record, processAt) != _process) return;
        var time = Marshal.ReadInt64(record, timeAt) * 1000.0 / Stopwatch.Frequency;
        var id = (ushort)Marshal.ReadInt16(record, idAt);
        var provider = Marshal.PtrToStructure<Guid>(record + providerAt);
        if (provider == Kernel) { if (id == KernelPresent) _kernel.Add(time); }
        else if (id is DxgiPresent or DxgiPresentLayers or D3D9Present) _direct.Add(time);
    }

    // EVENT_TRACE_PROPERTIES seguida del nombre de la sesión.
    private const int PropertiesSize = 120, NameRoom = 256;

    private static T WithProperties<T>(Func<nint, T> use)
    {
        const int total = PropertiesSize + NameRoom;
        const int traced = 0x20000, realTime = 0x100, oneBufferForAll = 0x10000000, preciseClock = 1;
        var memory = Marshal.AllocHGlobal(total);
        try
        {
            Marshal.Copy(new byte[total], 0, memory, total);
            Marshal.WriteInt32(memory, 0, total);
            Marshal.WriteInt32(memory, 40, preciseClock);
            Marshal.WriteInt32(memory, 44, traced);
            Marshal.WriteInt32(memory, 48, 16); // KB por bloque
            Marshal.WriteInt32(memory, 52, 4);
            Marshal.WriteInt32(memory, 56, 16);
            Marshal.WriteInt32(memory, 64, realTime | oneBufferForAll); // con uno por procesador, unos llegan antes que otros y faltarían fotogramas
            Marshal.WriteInt32(memory, 68, 1); // entrega cada segundo
            Marshal.WriteInt32(memory, 116, PropertiesSize);
            return use(memory);
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private static uint Start(string name, out ulong session)
    {
        ulong started = 0;
        var error = WithProperties(p => StartTraceW(out started, name, p));
        session = started;
        return error;
    }

    private static void Stop(string name, ulong session) => WithProperties(p => ControlTraceW(session, session == 0 ? name : null, p, 1));

    // Solo los avisos que hacen falta: Windows descarta los demás antes de enviarlos.
    private void Listen(Guid provider, ulong keywords, params ushort[] ids)
    {
        const uint eventIds = 0x80000200;
        const byte information = 4;
        var list = new byte[4 + 2 * ids.Length];
        (list[0], list[2]) = (1, (byte)ids.Length);
        Buffer.BlockCopy(ids, 0, list, 4, 2 * ids.Length);
        var (data, filter, parameters) = (Marshal.AllocHGlobal(list.Length), Marshal.AllocHGlobal(16), Marshal.AllocHGlobal(Marshal.SizeOf<EnableParameters>()));
        try
        {
            Marshal.Copy(list, 0, data, list.Length);
            Marshal.StructureToPtr(new FilterDescriptor { Data = (ulong)data, Size = (uint)list.Length, Type = eventIds }, filter, false);
            Marshal.StructureToPtr(new EnableParameters { Version = 2, Filter = filter, FilterCount = 1 }, parameters, false);
            EnableTraceEx2(_session, provider, 1, information, keywords, 0, 0, parameters);
        }
        finally
        {
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(filter);
            Marshal.FreeHGlobal(parameters);
        }
    }

    private ulong Open()
    {
        // EVENT_TRACE_LOGFILEW en 64 bits.
        const int size = 448, nameAt = 8, modeAt = 28, callbackAt = 424;
        const int mode = 0x100 | 0x10000000 | 0x1000; // al momento, con el formato nuevo y la hora sin convertir
        var (log, session) = (Marshal.AllocHGlobal(size), Marshal.StringToHGlobalUni(_name));
        try
        {
            Marshal.Copy(new byte[size], 0, log, size);
            Marshal.WriteIntPtr(log, nameAt, session);
            Marshal.WriteInt32(log, modeAt, mode);
            Marshal.WriteIntPtr(log, callbackAt, Marshal.GetFunctionPointerForDelegate(_callback));
            return OpenTraceW(log);
        }
        finally
        {
            Marshal.FreeHGlobal(log);
            Marshal.FreeHGlobal(session);
        }
    }

    public void Dispose()
    {
        Stop(_name, _session);
        CloseTrace(_trace);
        GC.KeepAlive(_callback);
    }
}

/// <summary>El permiso de Windows para leer los FPS sin ser administrador.</summary>
public static class FramePermission
{
    private const string Group = "S-1-5-32-559"; // Usuarios del registro de rendimiento

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ConvertStringSidToSidW(string text, out nint sid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool CheckTokenMembership(nint token, nint sid, out bool isMember);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);

    /// <summary>Los números pueden leerlos. Los pone la parte de Axentra que no es administrador, así que no basta con que lo sea esta ventana.</summary>
    public static bool IsReady
    {
        get
        {
            if (Shell.IsAdmin && !Shell.WasGranted) return true; // aquí no hay avisos: todo se abre como administrador
            if (!ConvertStringSidToSidW(Group, out var sid)) return false;
            try { return CheckTokenMembership(0, sid, out var member) && member; }
            finally { LocalFree(sid); }
        }
    }

    /// <summary>Mete al usuario en el grupo, o lo saca. Windows pide permiso y vale desde la siguiente entrada.</summary>
    public static async Task<bool> SetAsync(bool allowed)
    {
        var user = $@"{Environment.UserDomainName}\{Environment.UserName}".Replace("'", "''");
        var command = allowed ? $"try {{ Add-LocalGroupMember -SID {Group} -Member '{user}' -ErrorAction Stop }} catch {{ if ($_.FullyQualifiedErrorId -notlike 'MemberExists*') {{ exit 1 }} }}; exit 0"
            : $"Remove-LocalGroupMember -SID {Group} -Member '{user}' -ErrorAction SilentlyContinue";
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command));
        try
        {
            using var process = System.Diagnostics.Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            if (process is null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Win32Exception) { return false; } // se ha cancelado el aviso
    }
}
