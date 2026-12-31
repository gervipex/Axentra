namespace Axentra.Core;

/// <summary>Dónde queda una ventana, y el hueco que le toca: su nombre puede ocuparlo entero.</summary>
public readonly record struct MissionSpot(double X, double Y, double Width, double Height, double CellX, double CellWidth);

/// <summary>Reparte las ventanas para que se vean todas a la vez, lo más grandes posible y sin cruzarse de sitio.</summary>
public static class MissionLayout
{
    /// <param name="windows">Dónde está cada una, en las mismas medidas que la zona.</param>
    /// <param name="gap">Lo que se deja entre una y otra.</param>
    /// <param name="label">Lo que ocupa debajo el nombre.</param>
    public static IReadOnlyList<MissionSpot> Place(IReadOnlyList<ScreenRect> windows, double x, double y, double width, double height, double gap, double label)
    {
        if (windows.Count == 0) return [];
        var count = windows.Count;
        double Shrink(ScreenRect w, double cellWidth, double cellHeight) =>
            Math.Max(0.01, Math.Min(1, Math.Min((cellWidth - gap) / Math.Max(1, w.Width), (cellHeight - gap - label) / Math.Max(1, w.Height))));
        int RowsFor(int columns) => (count + columns - 1) / columns;
        // Gana el reparto en el que se ve más ventana.
        var columns = Enumerable.Range(1, count).MaxBy(c => windows.Sum(w => Shrink(w, width / c, height / RowsFor(c)) is var k ? k * k * w.Width * w.Height : 0));
        var rows = RowsFor(columns);
        var (cellWidth, cellHeight) = (width / columns, height / rows);
        // Las de arriba van arriba y las de la izquierda, a la izquierda: cada una se mueve poco.
        var ordered = Enumerable.Range(0, count).OrderBy(i => windows[i].Top + windows[i].Bottom).ToList();
        var spots = new MissionSpot[count];
        for (var row = 0; row < rows; row++)
        {
            var line = ordered.Skip(row * columns).Take(columns).OrderBy(i => windows[i].Left + windows[i].Right).ToList();
            var start = x + (width - line.Count * cellWidth) / 2;
            for (var i = 0; i < line.Count; i++)
            {
                var window = windows[line[i]];
                var k = Shrink(window, cellWidth, cellHeight);
                var (w, h, cell) = (Math.Max(1, window.Width) * k, Math.Max(1, window.Height) * k, start + i * cellWidth);
                spots[line[i]] = new(cell + (cellWidth - w) / 2, y + row * cellHeight + (cellHeight - label - h) / 2, w, h, cell, cellWidth);
            }
        }
        return spots;
    }

    /// <summary>La que está en esa dirección; la misma si no hay ninguna.</summary>
    public static int Next(IReadOnlyList<MissionSpot> spots, int from, int right, int down)
    {
        if (from < 0 || from >= spots.Count) return spots.Count > 0 ? 0 : -1;
        const double aside = 2.5;
        static (double X, double Y) Center(MissionSpot s) => (s.X + s.Width / 2, s.Y + s.Height / 2);
        var here = Center(spots[from]);
        var best = Enumerable.Range(0, spots.Count).Where(i => i != from).Select(i => (Index: i, At: Center(spots[i])))
            .Select(o => (o.Index, Ahead: (o.At.X - here.X) * right + (o.At.Y - here.Y) * down, Off: Math.Abs((o.At.X - here.X) * down) + Math.Abs((o.At.Y - here.Y) * right)))
            .Where(o => o.Ahead > 4).OrderBy(o => o.Ahead + aside * o.Off).Select(o => (int?)o.Index).FirstOrDefault();
        return best ?? from;
    }
}
