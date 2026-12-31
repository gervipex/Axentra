using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Pregunta al índice que Windows ya tiene hecho. No crea ninguno. Si está apagado, se recorren las carpetas.</summary>
public static class WindowsIndex
{
    private static bool _isOff;

    /// <summary>La consulta, con lo escrito tratado siempre como texto.</summary>
    public static string QueryFor(string search, IReadOnlyList<string> folders, int most)
    {
        static string Safe(string text) => text.Replace("'", "''");
        static string Like(string word) => Safe(word.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]"));
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => $"System.FileName LIKE '%{Like(w)}%'");
        var scopes = folders.Select(f => $"SCOPE='file:{Safe(f.Replace('\\', '/'))}'");
        return $"SELECT TOP {most} System.ItemUrl, System.DateModified, System.ItemType FROM SystemIndex WHERE {string.Join(" AND ", words)} AND ({string.Join(" OR ", scopes)}) ORDER BY System.DateModified DESC";
    }

    /// <summary>Null si el índice no está disponible.</summary>
    public static IReadOnlyList<FoundFile>? Find(string search, IReadOnlyList<string> folders, int most, CancellationToken stop)
    {
        if (_isOff || search.Trim().Length < 3 || folders.Count == 0) return _isOff ? null : [];
        IReadOnlyList<FoundFile>? found = null;
        // Lo que responde por Windows solo se deja abrir desde un hilo de los suyos.
        var asking = new Thread(() => found = Ask(search, folders, most, stop)) { IsBackground = true, Name = "Índice de Windows" };
        if (OperatingSystem.IsWindows()) asking.SetApartmentState(ApartmentState.STA);
        asking.Start();
        asking.Join();
        return found;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Es un objeto de Windows, no una clase de Axentra")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Es un objeto de Windows, no una clase de Axentra")]
    private static object? Call(object target, string name, System.Reflection.BindingFlags how, params object[] values) => target.GetType().InvokeMember(name, how, null, target, values, System.Globalization.CultureInfo.InvariantCulture);

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Es un objeto de Windows, no una clase de Axentra")]
    private static List<FoundFile>? Ask(string search, IReadOnlyList<string> folders, int most, CancellationToken stop)
    {
        const System.Reflection.BindingFlags method = System.Reflection.BindingFlags.InvokeMethod, set = System.Reflection.BindingFlags.SetProperty, get = System.Reflection.BindingFlags.GetProperty;
        const int seconds = 3;
        object? index = null;
        try
        {
            // El acceso a datos que trae Windows.
            if (!OperatingSystem.IsWindows() || Type.GetTypeFromProgID("ADODB.Connection") is not { } kind) throw new NotSupportedException("falta ADODB");
            index = Activator.CreateInstance(kind)!;
            Call(index, "ConnectionTimeout", set, seconds);
            Call(index, "CommandTimeout", set, seconds);
            Call(index, "Open", method, "Provider=Search.CollatorDSO;Extended Properties='Application=Windows'");
            var found = new List<FoundFile>();
            if (Call(index, "Execute", method, QueryFor(search, folders, most)) is not { } rows || Call(rows, "EOF", get) is true || stop.IsCancellationRequested) return found;
            if (Call(rows, "GetRows", method, most) is not object?[,] all) return found;
            for (var i = 0; i < all.GetLength(1); i++)
                if (all[0, i] is string address && PathOf(address) is { } path)
                    found.Add(new(path, all[2, i] is "Directory", all[1, i] is DateTime changed ? changed : default));
            return found;
        }
        catch (Exception e) when ((e is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : e) is COMException or InvalidOperationException or NotSupportedException or InvalidCastException or MissingMethodException or ArgumentException or System.IO.FileNotFoundException)
        {
            Trouble = (e.InnerException ?? e).Message.ReplaceLineEndings(" ");
            _isOff = true;
            return null;
        }
        finally { if (index is not null && OperatingSystem.IsWindows()) Marshal.FinalReleaseComObject(index); }
    }

    /// <summary>Por qué no se usa; null si va bien.</summary>
    public static string? Trouble { get; private set; }

    /// <summary>Vuelve a probar: el servicio de Windows puede haberse encendido.</summary>
    public static void Retry() => _isOff = false;

    public static string? PathOf(string address) => address.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && address.Length > 8 ? address[5..].TrimStart('/').Replace('/', '\\') : null;
}
