using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Axentra.Core;

namespace Axentra;

/// <summary>Dibujos propios para las apps que vienen con Windows, con la misma forma que los demás. Se dibujan en una base de 100 por 100.</summary>
public static class WindowsArt
{
    /// <summary>null si no es una app de Windows con dibujo propio.</summary>
    public static Bitmap? For(string path, int size) => Apps.WindowsAppOf(path) is { } app && Drawings.TryGetValue(app, out var draw) ? Paint(size, draw) : null;

    public static Bitmap Trash(bool full, int size) => Paint(size, canvas => Bin(canvas, full));

    public static Bitmap Downloads(int size) => Paint(size, canvas =>
    {
        PlaceFolder(canvas, "#3DD6B0", "#12917A");
        canvas.DrawGeometry(null, Line("#1B9E86", 6), Geometry.Parse("M50,46 V65 M41,57 L50,66 L59,57"));
    });

    public static Bitmap Documents(int size) => Paint(size, canvas =>
    {
        PlaceFolder(canvas, "#FFB55C", "#E9792A");
        for (var i = 0; i < 3; i++) Box(canvas, 34, 48 + i * 8, i == 2 ? 20 : 32, 3.6, 1.8, "#EE8A3A", "#E27A2C");
    });

    // Los tres botones de la barra de cristal.
    public static Bitmap Start(int size) => Paint(size, canvas =>
    {
        Base(canvas, "#5FD6C4", "#15877F");
        for (var i = 0; i < 4; i++) Box(canvas, 24 + i % 2 * 28, 24 + i / 2 * 28, 24, 24, 6, "#FFFFFF", "#EEF4F8");
    });

    public static Bitmap Search(int size) => Paint(size, canvas =>
    {
        Base(canvas, "#A3ADBB", "#596474");
        Dot(canvas, 45, 45, 19, "#59FFFFFF", "#59FFFFFF");
        Ring(canvas, 45, 45, 19, 8, "#FFFFFF");
        canvas.DrawGeometry(null, Line("#FFFFFF", 9), Geometry.Parse("M60,60 L75,75"));
    });

    public static Bitmap Mission(int size) => Paint(size, canvas =>
    {
        Base(canvas, "#8E8CF5", "#4B46C2");
        Box(canvas, 19, 24, 37, 25, 5, "#FFFFFF", "#F1F1FF");
        Box(canvas, 61, 24, 20, 25, 5, "#B3FFFFFF", "#99FFFFFF");
        Box(canvas, 19, 54, 20, 23, 5, "#B3FFFFFF", "#99FFFFFF");
        Box(canvas, 44, 54, 37, 23, 5, "#FFFFFF", "#F1F1FF");
    });

    // La carpeta del Explorador con otro color, para no confundirlas.
    private static void PlaceFolder(DrawingContext canvas, string top, string bottom)
    {
        Base(canvas, top, bottom);
        Shape(canvas, "M20,32 a5,5 0 0 1 5,-5 h16 l7,7 h27 a5,5 0 0 1 5,5 v30 h-60 Z", "#D9FFFFFF", "#A6FFFFFF");
        Box(canvas, 20, 40, 60, 35, 6, "#FFFFFF", "#F1F4F8");
    }

    private static Bitmap Paint(int size, Action<DrawingContext> draw)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
        using var canvas = bitmap.CreateDrawingContext();
        var box = LazyIcon.TileBox(size);
        var outline = LazyIcon.Shadow(canvas, box);
        using (canvas.PushGeometryClip(outline))
        using (canvas.PushTransform(Matrix.CreateScale(box.Width / 100, box.Height / 100) * Matrix.CreateTranslation(box.X, box.Y)))
            draw(canvas);
        LazyIcon.Finish(canvas, outline, size);
        return bitmap;
    }

    private static readonly Dictionary<SystemApp, Action<DrawingContext>> Drawings = new()
    {
        [SystemApp.Explorer] = canvas =>
        {
            Base(canvas, "#6CC4FF", "#1F7BE8");
            Shape(canvas, "M20,34 a5,5 0 0 1 5,-5 h16 l7,7 h27 a5,5 0 0 1 5,5 v30 h-60 Z", "#D9ECFF", "#B9DBFF");
            Box(canvas, 20, 42, 60, 33, 6, "#FFFFFF", "#DCEBFF");
            Box(canvas, 40, 62, 20, 4.5, 2.2, "#5AA9F5", "#3D8FE6");
        },
        [SystemApp.Settings] = canvas =>
        {
            Base(canvas, "#A7B0BD", "#5E6877");
            for (var i = 0; i < 8; i++)
                using (Turn(canvas, i * 45))
                    Box(canvas, 44.5, 17, 11, 16, 3.5, "#FFFFFF", "#F0F3F7");
            Ring(canvas, 50, 50, 21, 11, "#F7F9FB");
        },
        [SystemApp.Calculator] = canvas =>
        {
            Base(canvas, "#4C6FA8", "#27406F");
            Box(canvas, 20, 18, 60, 17, 5, "#1B2E55", "#24396A");
            for (var i = 0; i < 9; i++)
            {
                var last = i % 3 == 2;
                Dot(canvas, 29 + i % 3 * 21, 46.5 + i / 3 * 16, 6.4, last ? "#5BE3C4" : "#F4F7FB", last ? "#2FB99B" : "#CFD8E4");
            }
        },
        [SystemApp.Notepad] = canvas =>
        {
            Base(canvas, "#57C7E8", "#2583C9");
            Box(canvas, 24, 22, 52, 60, 6, "#FFFFFF", "#E6F1FA");
            for (var i = 0; i < 4; i++) Box(canvas, 32, 38 + i * 10, i == 3 ? 20 : 36, 3.6, 1.8, "#9DB6CC", "#9DB6CC");
            for (var i = 0; i < 5; i++) Box(canvas, 30.5 + i * 9, 16, 3.4, 13, 1.7, "#1B5C93", "#1B5C93");
        },
        [SystemApp.Photos] = canvas =>
        {
            Base(canvas, "#7FD0FF", "#3E8BF0");
            Dot(canvas, 70, 30, 10, "#FFE27A", "#FFC233");
            Shape(canvas, "M-5,84 L32,40 L58,72 L70,60 L108,96 V105 H-5 Z", "#FFFFFF", "#CFE4FF");
            Shape(canvas, "M-5,98 L24,68 L50,92 L66,78 L105,104 V105 H-5 Z", "#2F6FD6", "#1C4FA8");
        },
        [SystemApp.Store] = canvas =>
        {
            Base(canvas, "#3FB6FF", "#1465E0");
            canvas.DrawGeometry(null, Line("#FFFFFF", 5), Geometry.Parse("M38,38 v-5 a12,12 0 0 1 24,0 v5"));
            Box(canvas, 23, 37, 54, 41, 8, "#FFFFFF", "#E3EEFD");
            string[] colors = ["#F2603C", "#86BC25", "#26A3E8", "#FFB900"];
            for (var i = 0; i < 4; i++) Box(canvas, 39.5 + i % 2 * 11.5, 47 + i / 2 * 11.5, 9.5, 9.5, 1.6, colors[i], colors[i]);
        },
        [SystemApp.Terminal] = canvas =>
        {
            Base(canvas, "#3B4250", "#14171D");
            canvas.DrawGeometry(null, Line("#5BE3B4", 7), Geometry.Parse("M24,34 L41,50 L24,66"));
            canvas.DrawGeometry(null, Line("#F1F4F8", 7), Geometry.Parse("M50,67 H74"));
        },
        [SystemApp.Paint] = canvas =>
        {
            Base(canvas, "#FFFFFF", "#ECEFF4");
            Shape(canvas, "M50,19 C30,19 17,32 17,50 C17,68 31,81 48,81 C55,81 57,77 55,71 C53,64 57,60 64,60 H72 C79,60 83,55 83,48 C83,31 68,19 50,19 Z", "#F3C98F", "#DFA45E");
            string[] colors = ["#E8453C", "#FFB72B", "#37B679", "#2F86EB"];
            double[] at = [32, 49, 38, 33, 55, 29.5, 69, 39];
            for (var i = 0; i < 4; i++) Dot(canvas, at[i * 2], at[i * 2 + 1], 6.4, colors[i], colors[i]);
        },
        [SystemApp.Camera] = canvas =>
        {
            Base(canvas, "#E9EDF2", "#B9C1CC");
            Dot(canvas, 50, 50, 31, "#4A5260", "#22262E");
            Dot(canvas, 50, 50, 22, "#11151C", "#2B3340");
            Dot(canvas, 50, 50, 14, "#3D7BE0", "#1B2E63");
            Dot(canvas, 43.5, 43, 4.2, "#D9FFFFFF", "#80FFFFFF");
        },
        [SystemApp.Clock] = canvas =>
        {
            Base(canvas, "#8C7BFF", "#4A3BC4");
            Dot(canvas, 50, 50, 35, "#FFFFFF", "#EEF1F5");
            for (var i = 0; i < 12; i++)
                using (Turn(canvas, i * 30)) Box(canvas, 49, 18.5, 2, i % 3 == 0 ? 7 : 4, 1, "#3A404B", "#3A404B");
            canvas.DrawGeometry(null, Line("#22262E", 4.4), Geometry.Parse("M50,50 L38,38"));
            canvas.DrawGeometry(null, Line("#22262E", 3.4), Geometry.Parse("M50,50 L63,30"));
            canvas.DrawGeometry(null, Line("#F0508A", 1.8), Geometry.Parse("M46,43 L58,72"));
            Dot(canvas, 50, 50, 3.4, "#F0508A", "#F0508A");
        },
        [SystemApp.Snipping] = canvas =>
        {
            Base(canvas, "#B58CFF", "#6A3FD8");
            canvas.DrawGeometry(null, Line("#FFFFFF", 5.5), Geometry.Parse("M23,36 V28 A5,5 0 0 1 28,23 H36 M64,23 H72 A5,5 0 0 1 77,28 V36 M77,64 V72 A5,5 0 0 1 72,77 H64 M36,77 H28 A5,5 0 0 1 23,72 V64"));
            Dot(canvas, 50, 50, 14, "#FFFFFF", "#E9DEFF");
        },
        [SystemApp.TaskManager] = canvas =>
        {
            Base(canvas, "#2C3A4A", "#101820");
            for (var i = 1; i < 4; i++) Box(canvas, 0, i * 25 - 0.4, 100, 0.8, 0, "#1FFFFFFF", "#1FFFFFFF");
            canvas.DrawGeometry(null, Line("#52E0B0", 5.5), Geometry.Parse("M12,58 H29 L38,32 L51,74 L62,44 L68,58 H88"));
        },
    };

    private static void Bin(DrawingContext canvas, bool full)
    {
        Base(canvas, "#F7F9FC", "#C9D1DC");
        if (full) Shape(canvas, "M31,34 L36,17 L47,24 L55,13 L63,23 L70,34 Z", "#8CC4FF", "#5C9BE8");
        Shape(canvas, "M28,34 H72 L68,77 A6,6 0 0 1 62,82 H38 A6,6 0 0 1 32,77 Z", "#8E9BAD", "#647084");
        for (var i = 0; i < 3; i++) canvas.DrawGeometry(null, Line("#B3FFFFFF", 3), Geometry.Parse(FormattableString.Invariant($"M{41 + i * 9},43 L{42 + i * 8},72")));
        Box(canvas, 23, 30, 54, 7, 3.5, "#A9B4C3", "#7E8A9C");
    }

    private static void Base(DrawingContext canvas, string top, string bottom) => Box(canvas, 0, 0, 100, 100, 0, top, bottom);

    private static void Box(DrawingContext canvas, double x, double y, double width, double height, double corner, string top, string bottom) =>
        canvas.DrawRectangle(LazyIcon.Down(Color.Parse(top), Color.Parse(bottom)), null, new Rect(x, y, width, height), corner, corner);

    private static void Dot(DrawingContext canvas, double x, double y, double radius, string top, string bottom) =>
        canvas.DrawEllipse(LazyIcon.Down(Color.Parse(top), Color.Parse(bottom)), null, new Point(x, y), radius, radius);

    private static void Ring(DrawingContext canvas, double x, double y, double radius, double thickness, string color) =>
        canvas.DrawEllipse(null, Line(color, thickness), new Point(x, y), radius, radius);

    private static void Shape(DrawingContext canvas, string data, string top, string bottom) => canvas.DrawGeometry(LazyIcon.Down(Color.Parse(top), Color.Parse(bottom)), null, Geometry.Parse(data));

    private static ImmutablePen Line(string color, double thickness) => new(new ImmutableSolidColorBrush(Color.Parse(color)), thickness, null, PenLineCap.Round, PenLineJoin.Round);

    private static DrawingContext.PushedState Turn(DrawingContext canvas, double degrees) =>
        canvas.PushTransform(Matrix.CreateTranslation(-50, -50) * Matrix.CreateRotation(degrees * Math.PI / 180) * Matrix.CreateTranslation(50, 50));
}
