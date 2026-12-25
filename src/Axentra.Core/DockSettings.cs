namespace Axentra.Core;

/// <summary>Estilo Mac. Lo comparten la ventana de Axentra y el dock, que es otro proceso.</summary>
public sealed class DockSettings
{
    public bool Enabled { get; set; }
    public bool TopBar { get; set; } = true;
    /// <summary>En cada pantalla, no solo en la principal.</summary>
    public bool AllScreens { get; set; } = true;
    /// <summary>Con una ventana maximizada el dock y la barra se apartan, y vuelven al llevar el ratón a su borde.</summary>
    public bool HidesForWindows { get; set; } = true;
    /// <summary>Ciudad del tiempo de la barra; null si no se ha elegido.</summary>
    public City? City { get; set; }
    public bool HideTaskbar { get; set; } = true;
    public bool Zoom { get; set; } = true;
    /// <summary>Todos los iconos del dock y del lanzador con la misma forma redondeada.</summary>
    public bool MacIcons { get; set; } = true;
    /// <summary>Con el estilo Mac, la tecla Windows abre el lanzador en vez del menú Inicio.</summary>
    public bool WindowsKey { get; set; } = true;
    public const int SmallestIcon = 20, LargestIcon = 96;
    public int IconSize { get; set; } = 48;
    /// <summary>null hasta que se abre por primera vez y se elige qué poner.</summary>
    public List<string>? Pinned { get; set; }
    /// <summary>Ya se han copiado las apps ancladas en la barra de Windows.</summary>
    public bool HasTaskbarPins { get; set; }
    /// <summary>Cómo estaba la barra de Windows antes; null si Axentra no la ha tocado.</summary>
    public bool? TaskbarWasHidden { get; set; }
    /// <summary>Fondo anterior; null si Axentra no lo ha cambiado.</summary>
    public string? OriginalWallpaper { get; set; }

    /// <summary>Aparece al entrar en Windows, si está activado.</summary>
    public bool AtLogin { get; set; } = true;

    public static DockSettings Load(string file) => SharedFile.Load<DockSettings>(file);
    public static DockSettings Change(string file, Action<DockSettings> change) => SharedFile.Change(file, change);
}

/// <summary>Tamaño y sitio de los iconos del dock, sin dibujar nada.</summary>
public static class DockLayout
{
    /// <param name="pointer">Posición del ratón medida desde el centro del dock.</param>
    /// <param name="amount">0 en reposo y 1 con el aumento completo.</param>
    /// <param name="reach">Hasta dónde llega el aumento a cada lado del ratón.</param>
    /// <returns>Centro, desde el centro del dock, y tamaño de cada icono.</returns>
    public static (double Center, double Size)[] Place(IReadOnlyList<double> widths, double gap, double zoom, double pointer, double amount, double reach = 90)
    {
        var rest = widths.Sum() + gap * Math.Max(0, widths.Count - 1);
        var sizes = new double[widths.Count];
        for (var i = 0; i < widths.Count; i++)
        {
            var center = -rest / 2 + widths.Take(i).Sum() + gap * i + widths[i] / 2;
            var near = Math.Exp(-Math.Pow((pointer - center) / reach, 2));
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
