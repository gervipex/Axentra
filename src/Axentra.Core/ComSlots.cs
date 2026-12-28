using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Axentra.Core;

/// <summary>Llamar a objetos de Windows por el sitio que ocupa cada función en su interfaz, sin declararlas enteras.</summary>
internal static unsafe class ComSlots
{
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private const int AsyncStatus = 7, AsyncResults = 8;

    public static void* Slot(nint on, int place) => (*(void***)on)[place];

    public static void Free(nint thing) { if (thing != 0) Marshal.Release(thing); }

    /// <summary>Llama a una función que devuelve un objeto. 0 si no lo hay.</summary>
    public static nint Get(nint on, int place)
    {
        nint found = 0;
        return on != 0 && ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(on, place))(on, &found) >= 0 ? found : 0;
    }

    public static int Number(nint on, int place)
    {
        var value = 0;
        return on != 0 && ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(on, place))(on, &value) >= 0 ? value : 0;
    }

    /// <summary>Espera a que termine lo que se ha pedido, y lo suelta.</summary>
    public static bool Wait(nint operation, int longest = 2000)
    {
        const int pause = 10, done = 1;
        if (operation == 0 || Marshal.QueryInterface(operation, in AsyncInfo, out var info) < 0) return false;
        try
        {
            for (var start = Environment.TickCount64; Number(info, AsyncStatus) == 0; Thread.Sleep(pause))
                if (Environment.TickCount64 - start > longest) return false;
            return Number(info, AsyncStatus) == done;
        }
        finally { Free(info); }
    }

    public static nint Result(nint operation, int longest = 2000)
    {
        try { return Wait(operation, longest) ? Get(operation, AsyncResults) : 0; }
        finally { Free(operation); }
    }

    public static byte[]? ReadAll(IStream stream, int most = 4 << 20)
    {
        using var all = new MemoryStream();
        var part = new byte[32768];
        var read = 0;
        do
        {
            stream.Read(part, part.Length, (nint)(&read));
            all.Write(part, 0, read);
        }
        while (read > 0 && all.Length < most);
        Marshal.ReleaseComObject(stream);
        return all.Length > 0 && all.Length < most ? all.ToArray() : null;
    }
}
