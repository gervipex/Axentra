using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Uso y temperatura de la tarjeta gráfica, con lo mismo que lee el Administrador de tareas.</summary>
public sealed class GraphicsMeter : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? source, nint user, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(nint query, string path, nint user, out nint counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, nint items);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(nint query);

    [StructLayout(LayoutKind.Sequential)] private struct Item { public nint Name; public uint Status; private readonly uint _; public double Value; }

    [StructLayout(LayoutKind.Sequential)] private struct Adapter { public uint Handle, LuidLow; public int LuidHigh; public uint Sources; public int Precise; }
    [StructLayout(LayoutKind.Sequential)] private struct AdapterList { public uint Count; public nint Adapters; }
    [StructLayout(LayoutKind.Sequential)] private struct AdapterQuery { public uint Handle; public int Kind; public nint Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterState { public uint Physical; public ulong Memory, MaxMemory, MaxMemoryOver, MemoryBytes, BusBytes; public uint Fan, Power, Temperature; public byte Override; }
    [DllImport("gdi32.dll")] private static extern int D3DKMTEnumAdapters2(ref AdapterList list);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref AdapterQuery query);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(in uint adapter);

    private readonly nint _query, _counter, _memory;
    private uint _size;
    private nint _buffer;

    public GraphicsMeter()
    {
        if (PdhOpenQueryW(null, 0, out _query) != 0) return;
        if (PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _counter) != 0) _counter = 0;
        if (PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", 0, out _memory) != 0) _memory = 0;
        PdhCollectQueryData(_query);
    }

    /// <summary>Uso en tanto por ciento; null si Windows no lo da.</summary>
    public int? Percent()
    {
        if (_query == 0 || PdhCollectQueryData(_query) != 0) return null;
        return Read(_counter) is { } engines ? Busiest(engines) : null;
    }

    /// <summary>Memoria propia de la tarjeta que se está usando, medida en la última lectura del uso. 0 si no tiene memoria propia.</summary>
    public long MemoryBytes() => (long)(Read(_memory)?.Select(m => m.Value).DefaultIfEmpty(0).Max() ?? 0);

    private List<(string Name, double Value)>? Read(nint counter)
    {
        const uint asDouble = 0x200, moreData = 0x800007D2;
        if (counter == 0) return null;
        var size = _size;
        var result = PdhGetFormattedCounterArrayW(counter, asDouble, ref size, out var count, _buffer);
        if (result == moreData)
        {
            Marshal.FreeHGlobal(_buffer);
            _size = size += size / 4; // aparecen y desaparecen programas
            _buffer = Marshal.AllocHGlobal((int)size);
            result = PdhGetFormattedCounterArrayW(counter, asDouble, ref size, out count, _buffer);
        }
        if (result != 0) return null;
        var found = new List<(string Name, double Value)>();
        for (var i = 0; i < count; i++)
        {
            var item = Marshal.PtrToStructure<Item>(_buffer + i * Marshal.SizeOf<Item>());
            if (item.Status <= 1 && item.Value > 0) found.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value));
        }
        return found;
    }

    /// <summary>Cada programa sale por separado en cada parte de la tarjeta: se suman, y manda la parte más ocupada.</summary>
    public static int Busiest(IEnumerable<(string Name, double Value)> engines) =>
        (int)Math.Round(Math.Min(100, engines.GroupBy(e => e.Name[Math.Max(0, e.Name.IndexOf("luid", StringComparison.Ordinal))..]).Select(g => g.Sum(e => e.Value)).DefaultIfEmpty(0).Max()));

    /// <summary>Grados de la tarjeta más caliente; null si el controlador no los da.</summary>
    public static int? Temperature()
    {
        const int most = 16, state = 62;
        var size = Marshal.SizeOf<Adapter>();
        var (memory, data) = (Marshal.AllocHGlobal(most * size), Marshal.AllocHGlobal(Marshal.SizeOf<AdapterState>()));
        try
        {
            var list = new AdapterList { Count = most, Adapters = memory };
            if (D3DKMTEnumAdapters2(ref list) != 0) return null;
            uint hottest = 0;
            for (var i = 0; i < list.Count; i++)
            {
                var adapter = Marshal.PtrToStructure<Adapter>(memory + i * size);
                Marshal.StructureToPtr(new AdapterState(), data, false);
                var query = new AdapterQuery { Handle = adapter.Handle, Kind = state, Data = data, Size = (uint)Marshal.SizeOf<AdapterState>() };
                if (D3DKMTQueryAdapterInfo(ref query) == 0) hottest = Math.Max(hottest, Marshal.PtrToStructure<AdapterState>(data).Temperature);
                D3DKMTCloseAdapter(adapter.Handle);
            }
            return hottest is > 0 and < 1500 ? (int)Math.Round(hottest / 10.0) : null; // llega en décimas
        }
        catch (EntryPointNotFoundException) { return null; }
        finally
        {
            Marshal.FreeHGlobal(memory);
            Marshal.FreeHGlobal(data);
        }
    }

    public void Dispose()
    {
        if (_query != 0) PdhCloseQuery(_query);
        Marshal.FreeHGlobal(_buffer);
    }
}
