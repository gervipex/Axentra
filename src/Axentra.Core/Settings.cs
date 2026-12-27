using System.Text.Json;
using System.Text.Json.Serialization;

namespace Axentra.Core;

public sealed class AppSettings
{
    public string Theme { get; set; } = "sistema";
    public bool CheckUpdatesOnStart { get; set; } = true;
    /// <summary>Fondo translúcido en las ventanas de Axentra.</summary>
    public bool Glass { get; set; } = true;
    /// <summary>La letra parecida a la de los Mac, en vez de la de Windows. La de Apple no se puede repartir con un programa de Windows.</summary>
    public bool MacFont { get; set; } = true;
    /// <summary>El color de Axentra.</summary>
    public string Accent { get; set; } = "verde";
    public List<string> Pinned { get; set; } = [];

    /// <summary>Había opciones guardadas, pero no se han podido leer: guardar estas las borraría.</summary>
    [JsonIgnore] public bool IsUnread { get; private set; }

    /// <summary>Si el archivo no existe o está dañado se usan los valores normales.</summary>
    public static AppSettings Load(string file)
    {
        try { return SharedFile.Read<AppSettings>(file) ?? new(); }
        catch (JsonException) { return new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new() { IsUnread = true }; }
    }

    public void Save(string file)
    {
        if (IsUnread) throw new IOException("Otro programa tenía ocupados tus ajustes. Cierra Axentra y vuelve a abrirla.");
        SharedFile.Write(file, Json.Write(this));
    }
}
