using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Axentra.Dock;

/// <summary>Dibujos propios: iconos del dock y fondos de pantalla.</summary>
public static class Artwork
{
    private static RenderTargetBitmap Draw(int width, int height, Action<DrawingContext> draw)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        using (var context = bitmap.CreateDrawingContext()) draw(context);
        return bitmap;
    }

    private static LinearGradientBrush Gradient(string from, string to, bool vertical = false) => new()
    {
        StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(vertical ? 0 : 1, 1, RelativeUnit.Relative),
        GradientStops = { new(Color.Parse(from), 0), new(Color.Parse(to), 1) },
    };

    private static void Tile(DrawingContext context, IBrush fill) => context.DrawGeometry(fill, null, LazyIcon.Shadow(context, LazyIcon.TileBox(256)));

    public static Bitmap Launchpad() => Draw(256, 256, context =>
    {
        Tile(context, Gradient("#EEF2F7", "#C9D3E0"));
        string[] colors = ["#3DB8A5", "#6E8FE8", "#F2B658", "#F48BA8", "#A992FA", "#55C7B3", "#7FA8FA", "#E8734A", "#5B6B80"];
        for (var i = 0; i < 9; i++)
            context.DrawRectangle(Brush.Parse(colors[i]), null, new Rect(54 + i % 3 * 52, 54 + i / 3 * 52, 42, 42), 12, 12);
    });

    /// <summary>Una lupa sobre cristal.</summary>
    public static Bitmap Spotlight() => Draw(256, 256, context =>
    {
        Tile(context, Gradient("#5C6BC8", "#2E3A86", vertical: true));
        var glass = new RadialGradientBrush { Center = new(0.4, 0.35, RelativeUnit.Relative), GradientStops = { new(Color.Parse("#E6FFFFFF"), 0), new(Color.Parse("#59BFD4FF"), 1) } };
        context.DrawLine(new Pen(Brushes.White, 20, lineCap: PenLineCap.Round), new(151, 151), new(184, 184));
        context.DrawEllipse(glass, new Pen(Brushes.White, 13), new Point(116, 116), 45, 45);
    });

    /// <summary>Varias ventanas repartidas.</summary>
    public static Bitmap Mission() => Draw(256, 256, context =>
    {
        Tile(context, Gradient("#2C3646", "#151B26", vertical: true));
        foreach (var (x, y, w, h, color) in new[] { (56, 62, 82, 58, "#7FB3FF"), (150, 62, 50, 58, "#F2C66D"), (56, 134, 50, 60, "#F48BA8"), (118, 134, 82, 60, "#66D1B6") })
        {
            context.DrawRectangle(Brush.Parse(color), null, new Rect(x, y, w, h), 9, 9);
            context.DrawRectangle(Brush.Parse("#73FFFFFF"), null, new Rect(x + 8, y + 8, w - 16, 7), 3, 3);
        }
    });

    /// <summary>Lo que ocupa de alto la foto de una ventana minimizada, en partes de su icono.</summary>
    public const double MiniTall = 0.66;

    /// <summary>Una ventana minimizada: su foto con el icono del programa en la esquina. Sin foto, una ventana en blanco.</summary>
    public static Bitmap Mini(Bitmap? photo, Bitmap? app) => Draw(192, 192, context =>
    {
        const double round = 14;
        var room = new Rect(10, 192 * (1 - MiniTall) / 2, 172, 192 * MiniTall);
        var box = room;
        if (photo is not null)
        {
            var scale = Math.Min(room.Width / photo.Size.Width, room.Height / photo.Size.Height);
            box = room.CenterRect(new Rect(photo.Size * scale));
        }
        context.DrawRectangle(Brush.Parse("#F3F6FA"), null, new RoundedRect(box, round), new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 9, Color = Color.Parse("#66000000") }));
        using (context.PushClip(new RoundedRect(box, round)))
        {
            if (photo is not null) context.DrawImage(photo, box);
            else
            {
                context.FillRectangle(Brush.Parse("#D5DEE8"), new Rect(box.X, box.Y, box.Width, 24));
                context.DrawRectangle(Brush.Parse("#C3CEDB"), null, new Rect(box.X + 16, box.Y + 42, 90, 11), 5, 5);
                context.DrawRectangle(Brush.Parse("#C3CEDB"), null, new Rect(box.X + 16, box.Y + 64, 60, 11), 5, 5);
            }
        }
        context.DrawRectangle(null, new Pen(Brush.Parse("#80FFFFFF"), 2), new RoundedRect(box.Deflate(1), round - 1));
        if (app is not null) context.DrawImage(app, new Rect(110, 104, 76, 76));
    });

    public static Bitmap Letter(string name) => Draw(256, 256, context =>
    {
        Tile(context, Gradient("#3DB8A5", "#6E8FE8"));
        var text = new FormattedText(name.Length == 0 ? "?" : name[..1].ToUpperInvariant(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), 130, Brushes.White);
        context.DrawText(text, new Point(128 - text.Width / 2, 128 - text.Height / 2));
    });

    public sealed record Scene(string Id, string Name, string Sky, string Horizon, string[] Hills);

    public static IReadOnlyList<Scene> Scenes { get; } =
    [
        new("amanecer", "Amanecer", "#3B2A6B", "#FFB48A", ["#C9688A", "#8E4A86", "#5A3678", "#2C1F52"]),
        new("costa", "Costa", "#0E5C8C", "#C7F0E4", ["#5CC9B8", "#2F9DA6", "#1B6E8A", "#0D3F5C"]),
        new("noche", "Noche", "#070B1C", "#2B3F78", ["#26386E", "#1A2752", "#111A3A", "#080D20"]),
    ];

    /// <summary>Colinas suaves en capas, dibujadas al tamaño de la pantalla.</summary>
    public static Bitmap Wallpaper(Scene scene, int width, int height) => Draw(width, height, context =>
    {
        context.FillRectangle(Gradient(scene.Sky, scene.Horizon, vertical: true), new Rect(0, 0, width, height));
        for (var layer = 0; layer < scene.Hills.Length; layer++)
        {
            var (level, wave) = (height * (0.52 + layer * 0.12), height * (0.10 - layer * 0.012));
            var hill = new StreamGeometry();
            using (var draw = hill.Open())
            {
                draw.BeginFigure(new Point(0, height), true);
                for (var i = 0; i <= 200; i++)
                {
                    var x = i / 200.0;
                    var y = Math.Sin(x * (3.1 + layer) + layer * 1.9) * 0.65 + Math.Sin(x * (6.4 + layer * 1.3) + layer * 4.2) * 0.35;
                    draw.LineTo(new Point(x * width, level + y * wave));
                }
                draw.LineTo(new Point(width, height));
                draw.EndFigure(true);
            }
            context.DrawGeometry(Brush.Parse(scene.Hills[layer]), null, hill);
        }
    });
}
