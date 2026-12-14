using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace ZaxLet;

/// <summary>
/// Island body backgrounds: the same black-to-colour gradient as the album cover one, with a small scene per tab drawn in code.
/// Each scene is built once, frozen and reused. No image files.
/// </summary>
static class TabScenes
{
    const double W = 530, H = 204;   // canvas, about the size of the open island body in DIPs
    static readonly Dictionary<string, Brush> Cache = new();

    public static Brush Get(string key)
    {
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var c = UI.TabIcon(key) is SolidColorBrush s ? s.Color : Colors.Gray;
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var sky = new LinearGradientBrush(Colors.Black, Shade(c, .36), 90);
            sky.GradientStops[0].Offset = .2;
            dc.DrawRectangle(sky, null, new Rect(0, 0, W, H));
            Scene(dc, key, c);
        }
        // bottom-aligned so the landscape stays visible whatever the island's shape
        var brush = new DrawingBrush(drawing)
        {
            Viewbox = new Rect(0, 0, W, H), ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Bottom,
        };
        brush.Freeze();
        return Cache[key] = brush;
    }

    // Far layers stay below .36 of the hue so dim text on top keeps at least 4.5:1.
    static void Scene(DrawingContext dc, string key, Color c)
    {
        Color far = Shade(c, .30), near = Shade(c, .14);
        switch (key)
        {
            case "monitor" or "toolbox":
                Land(dc, far, 0, 160, 80, 128, 140, 158, 230, 112, 320, 160, 400, 130, 530, 170);
                Snow(dc, 230, 112, 30); Snow(dc, 80, 128, 20);
                Land(dc, near, 0, 185, 70, 168, 160, 190, 270, 160, 370, 188, 460, 166, 530, 182);
                break;
            case "tools":
                Dots(dc, 70, H, .9, 34);
                Land(dc, far, 0, 175, 120, 150, 210, 170, 350, 108, 450, 165, 530, 150);
                Snow(dc, 350, 108, 36);
                Land(dc, near, 0, 172, 90, 188, 200, 170, 300, 192, 420, 176, 530, 190);
                break;
            case "prayer":
                Dots(dc, 34, 110, .6, 40);
                Moon(dc, 455, 122, 17);
                Land(dc, far, 0, 172, 100, 140, 190, 170, 290, 135, 400, 168, 470, 150, 530, 165);
                Land(dc, near, 0, 188, 130, 172, 240, 190, 380, 170, 530, 186);
                break;
            case "usage":
                Dots(dc, 90, 150, .6, 48);
                Land(dc, far, 0, 182, 90, 166, 170, 178, 260, 156, 350, 180, 450, 160, 530, 176);
                Waves(dc, near, 190, 4, 55, 1);
                break;
            case "calendar":
                Disc(dc, c, 80, 430, 150, 30);
                Waves(dc, far, 162, 14, 75, 0);
                Waves(dc, near, 184, 9, 55, 2.5);
                break;
            case "apps":
                Waves(dc, far, 166, 8, 90, 1);
                for (int i = 0; i < 27; i++) Pine(dc, far, 8 + i * 20, 172, 22 + i * 7 % 16);
                for (int i = 0; i < 20; i++) Pine(dc, near, 4 + i * 28, H, 30 + i * 11 % 22);
                break;
            case "ctrl":
                for (int i = 0, x = 0; x < W; i++, x += 28 + i * 13 % 17)
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(28, c.R, c.G, c.B)), null, new Rect(x, 182 - i * 23 % 34, 20, H));
                for (int i = 0, x = 12; x < W; i++, x += 40 + i * 7 % 19)
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(18, c.R, c.G, c.B)), null, new Rect(x, 192 - i * 13 % 18, 28, H));
                break;
            case "shelf":
                Disc(dc, c, 70, 110, 142, 24);
                Waves(dc, far, 165, 17, 95, 2);
                Waves(dc, near, 186, 10, 120, 4.5);
                break;
            case "timer":
                Disc(dc, c, 85, 265, 166, 40);
                Waves(dc, far, 168, 2.5, 18, 0);
                Waves(dc, near, 186, 3, 24, 2);
                break;
            default:   // music, water and anything new: sea
                if (key == "water") Dots(dc, 24, H, 2.6, 35);
                Waves(dc, far, 160, 11, 48, 0);
                Waves(dc, Shade(c, .22), 175, 9, 36, 2);
                Waves(dc, near, 188, 7, 52, 4);
                break;
        }
    }

    static Color Shade(Color c, double f) => Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
    static SolidColorBrush Solid(Color c) => new(c);

    // closed shape from a ridge line (x, y pairs) down to the bottom edge
    static void Land(DrawingContext dc, Color fill, params double[] ridge)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(0, H), true, true);
            for (int i = 0; i < ridge.Length; i += 2) g.LineTo(new Point(ridge[i], ridge[i + 1]), true, false);
            g.LineTo(new Point(W, H), true, false);
        }
        dc.DrawGeometry(Solid(fill), null, geo);
    }

    static void Waves(DrawingContext dc, Color fill, double y, double height, double length, double phase)
    {
        var ridge = new List<double>();
        for (double x = 0; x <= W + 6; x += 6) { ridge.Add(x); ridge.Add(y + height * Math.Sin(x / length + phase)); }
        Land(dc, fill, ridge.ToArray());
    }

    static void Triangle(DrawingContext dc, Brush fill, Point a, Point b, Point c)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(a, true, true);
            g.LineTo(b, true, false);
            g.LineTo(c, true, false);
        }
        dc.DrawGeometry(fill, null, geo);
    }

    static void Snow(DrawingContext dc, double x, double y, double width) =>
        Triangle(dc, new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)), new Point(x, y), new Point(x - width * .7, y + width * .4), new Point(x + width * .7, y + width * .42));

    static void Pine(DrawingContext dc, Color fill, double x, double foot, double height) =>
        Triangle(dc, Solid(fill), new Point(x, foot - height), new Point(x - height * .32, foot), new Point(x + height * .32, foot));

    // stars or snowflakes; the fixed seed gives the same picture every time
    static void Dots(DrawingContext dc, int count, double maxY, double radius, byte alpha)
    {
        var rnd = new Random(count);
        var fill = new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255));
        for (int i = 0; i < count; i++)
        {
            double r = radius * (.5 + rnd.NextDouble());
            dc.DrawEllipse(fill, null, new Point(rnd.NextDouble() * W, rnd.NextDouble() * maxY), r, r);
        }
    }

    static void Disc(DrawingContext dc, Color c, byte alpha, double x, double y, double r) =>
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), null, new Point(x, y), r, r);

    static void Moon(DrawingContext dc, double x, double y, double r) =>
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(110, 255, 244, 214)), null,
            Geometry.Combine(new EllipseGeometry(new Point(x, y), r, r), new EllipseGeometry(new Point(x + r * .55, y - r * .3), r, r), GeometryCombineMode.Exclude, null));
}
