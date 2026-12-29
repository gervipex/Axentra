using System.Data.OleDb;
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
        try
        {
            using var index = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows'");
            index.Open();
            using var command = new OleDbCommand(QueryFor(search, folders, most), index) { CommandTimeout = 3 };
            using var rows = command.ExecuteReader();
            var found = new List<FoundFile>();
            while (!stop.IsCancellationRequested && rows.Read())
                if (rows.GetValue(0) is string address && PathOf(address) is { } path)
                    found.Add(new(path, rows.GetValue(2) is "Directory", rows.GetValue(1) is DateTime changed ? changed : default));
            return found;
        }
        catch (Exception e) when (e is OleDbException or InvalidOperationException or COMException or PlatformNotSupportedException or NotSupportedException or InvalidCastException or TypeInitializationException or DllNotFoundException)
        {
            Trouble = e.Message;
            _isOff = true;
            return null;
        }
    }

    /// <summary>Por qué no se usa; null si va bien.</summary>
    public static string? Trouble { get; private set; }

    /// <summary>Vuelve a probar: el servicio de Windows puede haberse encendido.</summary>
    public static void Retry() => _isOff = false;

    public static string? PathOf(string address) => address.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && address.Length > 8 ? address[5..].TrimStart('/').Replace('/', '\\') : null;
}
