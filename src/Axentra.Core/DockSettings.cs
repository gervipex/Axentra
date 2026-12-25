using System.Text.Json;

namespace Axentra.Core;

/// <summary>Estilo Mac. Lo comparten la ventana de Axentra y el dock, que es otro proceso.</summary>
public sealed class DockSettings
{
    public bool Enabled { get; set; }
    public bool TopBar { get; set; } = true;
    public bool HideTaskbar { get; set; } = true;
    public bool Zoom { get; set; } = true;
    public int IconSize { get; set; } = 48;
    /// <summary>null hasta que se abre por primera vez y se elige qué poner.</summary>
    public List<string>? Pinned { get; set; }
    /// <summary>Cómo estaba la barra de Windows antes; null si Axentra no la ha tocado.</summary>
    public bool? TaskbarWasHidden { get; set; }
    /// <summary>Fondo anterior; null si Axentra no lo ha cambiado.</summary>
    public string? OriginalWallpaper { get; set; }

    public static DockSettings Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<DockSettings>(File.ReadAllText(file)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>Lee, cambia y guarda de una vez, para no pisar lo que haya escrito el otro proceso.</summary>
    public static DockSettings Change(string file, Action<DockSettings> change)
    {
        using var turn = new Mutex(false, "Axentra.Dock.Ajustes");
        try { turn.WaitOne(3000); } catch (AbandonedMutexException) { }
        try
        {
            var settings = Load(file);
            change(settings);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(file + ".tmp", file, overwrite: true);
            return settings;
        }
        finally { turn.ReleaseMutex(); }
    }
}

/// <summary>Tamaño y sitio de los iconos del dock, sin dibujar nada.</summary>
public static class DockLayout
{
    /// <param name="pointer">Posición del ratón medida desde el centro del dock.</param>
    /// <param name="amount">0 en reposo y 1 con el aumento completo.</param>
    /// <returns>Centro, desde el centro del dock, y tamaño de cada icono.</returns>
    public static (double Center, double Size)[] Place(IReadOnlyList<double> widths, double gap, double zoom, double pointer, double amount)
    {
        var rest = widths.Sum() + gap * Math.Max(0, widths.Count - 1);
        var sizes = new double[widths.Count];
        for (var i = 0; i < widths.Count; i++)
        {
            var center = -rest / 2 + widths.Take(i).Sum() + gap * i + widths[i] / 2;
            var near = Math.Exp(-Math.Pow((pointer - center) / 90, 2));
            sizes[i] = widths[i] * (1 + (zoom - 1) * near * amount);
        }
        var x = -(sizes.Sum() + gap * Math.Max(0, sizes.Length - 1)) / 2;
        var placed = new (double, double)[sizes.Length];
        for (var i = 0; i < sizes.Length; i++)
        {
            placed[i] = (x + sizes[i] / 2, sizes[i]);
            x += sizes[i] + gap;
        }
        return placed;
    }
}
