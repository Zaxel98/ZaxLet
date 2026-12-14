using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ZaxLet;

/// <summary>Colors, icons and small drawn illustrations of the Tools window.</summary>
static class ToolboxArt
{
    public static readonly Brush Ink = UI.B("#FF17181B"), Paper = UI.B("#FFEDEBE6"), Sun = UI.B("#FFE8C968");

    public static readonly Dictionary<string, (string Hex, string About)> Look = new()
    {
        ["Gambar"] = ("8B9CE0", "Ubah, potong, gabung, dan kompres gambar."),
        ["PDF"] = ("E5988C", "Gabung, pisah, susun, dan kunci PDF."),
        ["Data & Dev"] = ("B5CF7A", "JSON, CSV, XML, YAML, encode, hash, regex, warna."),
        ["Teks"] = ("E8C968", "Hitung, ubah huruf, bandingkan, dan bersihkan teks."),
        ["File"] = ("84CBA4", "Duplikat, ZIP, ganti nama, dan hash."),
        ["Utilitas"] = ("D9A772", "OCR, pipet warna, QR, kata sandi, dan tanggal."),
        ["Media"] = ("D49AD0", "Potong, kompres, dan ubah video serta audio."),
    };

    static readonly Dictionary<(string Cat, byte Alpha), Brush> TintCache = new();

    public static Brush Tint(string category, byte alpha = 255)
    {
        var key = (category, alpha);
        if (!TintCache.TryGetValue(key, out var br))
            TintCache[key] = br = UI.B($"#{alpha:X2}{Look[category].Hex}");
        return br;
    }

    /// <summary>Three highlighted tools per category, each with the drawing shown on its card.</summary>
    public static readonly Dictionary<string, (string Id, string Art)[]> Featured = new()
    {
        ["Gambar"] = new[] { ("img-studio", "photo") },
        ["PDF"] = new[] { ("pdf-studio", "pages") },
        ["Data & Dev"] = new[] { ("dev-studio", "code") },
        ["Teks"] = new[] { ("text-studio", "lines") },
        ["File"] = new[] { ("file-studio", "folder") },
        ["Utilitas"] = new[] { ("ocr", "lines"), ("colorpick", "swatch"), ("qr", "qr") },
        ["Media"] = new[] { ("media-studio", "player") },
    };

    static readonly Dictionary<string, string> Glyphs = new()
    {
        ["img-studio"] = "\uE91B", ["pdf-studio"] = "\uE8C8", ["dev-studio"] = "\uE943", ["text-studio"] = "\uE8D2",
        ["file-studio"] = "\uE8B7", ["media-studio"] = "\uE714",
        ["ocr"] = "\uE8E6", ["colorpick"] = "\uEF3C", ["qr"] = "\uED14",
        ["password"] = "\uE8D7", ["date"] = "\uE787", ["calc"] = "\uE8EF", ["percent-calc"] = "\uE94C",
        ["compress"] = "\uE740", ["img-convert"] = "\uE8AB", ["img-crop"] = "\uE7A8", ["img-rotate"] = "\uE7AD",
        ["img-combine"] = "\uE8A9", ["img-split"] = "\uF0E2", ["img-watermark"] = "\uE8E9", ["img-clean"] = "\uEA99",
        ["img-ico"] = "\uEB9F", ["img-info"] = "\uE946", ["img-redact"] = "\uE72E", ["img-compare"] = "\uE8A1",
        ["img-frame"] = "\uE790", ["img-whitebg"] = "\uE793", ["img-aibg"] = "\uE945",
        ["json"] = "\uE943", ["csv-json"] = "\uE8FD", ["json-csv"] = "\uF0E2", ["xml"] = "\uE8A5",
        ["yaml-json"] = "\uE8F1", ["stats"] = "\uE9D2", ["base64"] = "\uE8AC", ["url"] = "\uE71B",
        ["hash"] = "\uE8D7", ["uuid"] = "\uE8C9", ["timestamp"] = "\uE823", ["jwt"] = "\uE8D7",
        ["regex"] = "\uE721", ["base-number"] = "\uE8EF", ["px-rem"] = "\uECC6", ["color"] = "\uE790",
        ["count"] = "\uE8F1", ["case"] = "\uE8D2", ["replace"] = "\uE8AB", ["diff"] = "\uE8A1",
        ["clean"] = "\uEA99", ["sort"] = "\uE8CB", ["unique"] = "\uE71C", ["extract"] = "\uE71B",
        ["slug"] = "\uE71B", ["lorem"] = "\uE8A5",
        ["zip"] = "\uF012", ["unzip"] = "\uE8B7", ["file-hash"] = "\uE8D7", ["rename"] = "\uE8AC",
        ["file-info"] = "\uE946", ["duplicates"] = "\uE8C8", ["disk-analyzer"] = "\uEDA2", ["port-lock"] = "\uE8D7",
        ["audio-extract"] = "\uE8D6", ["video-compress"] = "\uE740", ["video-mp4"] = "\uE714", ["video-trim"] = "\uE8C6",
        ["video-gif"] = "\uE91B", ["audio-convert"] = "\uEC4F",
    };

    public static string Glyph(ToolDef tool) => Glyphs.TryGetValue(tool.Id, out var g) ? g : ToolCatalog.Categories.First(c => c.Name == tool.Cat).Glyph;

    /// <summary>Filled rounded square with a dark icon, the category color.</summary>
    public static Border Badge(string category, string glyph, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 4), Background = Tint(category),
        Child = UI.Icon(glyph, size * 0.52, Ink), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
    };

    /// <summary>Small flat illustration on a 220 x 110 canvas, drawn in code so there are no image assets.</summary>
    public static FrameworkElement Draw(string kind, Brush color)
    {
        var c = new Canvas { Width = 220, Height = 110 };
        void Put(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        void Box(double x, double y, double w, double h, Brush fill, double radius = 4) =>
            Put(new Rectangle { Width = w, Height = h, Fill = fill, RadiusX = radius, RadiusY = radius }, x, y);
        void Dot(double x, double y, double d, Brush fill) => Put(new Ellipse { Width = d, Height = d, Fill = fill }, x, y);
        void Shape(Brush fill, params double[] xy)
        {
            var p = new Polygon { Fill = fill };
            for (int i = 0; i + 1 < xy.Length; i += 2) p.Points.Add(new Point(xy[i], xy[i + 1]));
            c.Children.Add(p);
        }
        switch (kind)
        {
            case "photo":
                Box(40, 10, 100, 90, color); Dot(104, 22, 18, Sun); Shape(Ink, 40, 100, 78, 52, 100, 78, 112, 66, 140, 100);
                for (int i = 0; i < 3; i++) { Box(156, 34 + i * 18, 34, 5, Ink); Box(162 + i * 8, 31 + i * 18, 11, 11, color, 3); }
                break;
            case "crop":
                Box(55, 15, 110, 80, color); Box(78, 27, 64, 56, Paper); Dot(114, 35, 14, Sun); Shape(Ink, 78, 83, 100, 56, 114, 70, 124, 62, 142, 83);
                break;
            case "shrink":
                Box(30, 16, 66, 78, Ink); Box(40, 30, 46, 6, color); Box(40, 44, 34, 6, color);
                Box(108, 52, 20, 5, Paper); Shape(Paper, 126, 45, 140, 54.5, 126, 64);
                Box(152, 36, 38, 44, color); Box(159, 46, 24, 5, Ink); Box(159, 56, 16, 5, Ink);
                break;
            case "pages":
                Box(52, 24, 56, 72, Paper); Box(66, 16, 56, 72, color); Box(100, 8, 62, 82, Ink);
                for (int i = 0; i < 4; i++) Box(110, 22 + i * 14, i == 3 ? 24 : 40, 5, color);
                break;
            case "lock":
                Put(new Rectangle { Width = 36, Height = 46, Stroke = Paper, StrokeThickness = 8, RadiusX = 18, RadiusY = 18 }, 92, 10);
                Box(75, 40, 70, 56, color, 8); Dot(103, 56, 14, Ink); Box(107, 66, 6, 16, Ink, 2);
                break;
            case "code":
                Box(40, 12, 140, 88, color, 8); Box(48, 20, 124, 72, Ink, 4);
                for (int i = 0; i < 3; i++) Dot(55 + i * 10, 26, 5, Paper);
                Box(58, 42, 40, 5, color); Box(70, 54, 66, 5, Paper); Box(70, 66, 48, 5, Paper); Box(58, 78, 20, 5, color);
                break;
            case "table":
                for (int r = 0; r < 4; r++) for (int k = 0; k < 3; k++) Box(46 + k * 44, 16 + r * 22, 40, 18, r == 0 ? color : Ink, 3);
                break;
            case "bars":
                for (int i = 0; i < 5; i++) { double h = new[] { 34, 58, 46, 78, 62 }[i]; Box(52 + i * 26, 96 - h, 18, h, i == 3 ? color : Ink, 3); }
                break;
            case "lines":
                Box(42, 12, 136, 88, Ink, 8);
                Box(54, 24, 80, 6, Paper); Box(54, 40, 112, 12, color, 3); Box(54, 60, 66, 6, Paper); Box(54, 74, 96, 6, Paper); Box(126, 58, 30, 10, Sun, 3);
                break;
            case "letters":
                Box(40, 26, 58, 58, Ink, 8); Put(new TextBlock { Text = "Aa", FontSize = 28, FontWeight = FontWeights.Bold, Foreground = Paper }, 50, 35);
                Box(108, 52, 14, 5, Paper); Shape(Paper, 120, 45, 134, 54.5, 120, 64);
                Box(144, 26, 58, 58, color, 8); Put(new TextBlock { Text = "AA", FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Ink }, 154, 36);
                break;
            case "swatch":
                var hues = new[] { color, Sun, UI.B("#FF2DD4BF"), UI.B("#FFE5988C") };
                for (int i = 0; i < 4; i++) Box(38 + i * 37, 30, 32, 52, hues[i], 6);
                break;
            case "folder":
                Box(52, 24, 50, 14, color); Box(52, 32, 116, 66, color, 8); Box(66, 18, 88, 46, Paper); Box(52, 46, 116, 52, color, 8); Box(96, 64, 28, 8, Ink);
                break;
            case "qr":
                Box(65, 8, 94, 94, Paper, 6);
                bool[] on = { true, true, false, true, true, true, false, true, false, true, false, true, true, false, false, true, false, true, true, false, true, true, false, true, true };
                for (int i = 0; i < 25; i++) if (on[i]) Box(72 + i % 5 * 16, 15 + i / 5 * 16, 14, 14, i is 0 or 4 or 20 ? color : Ink, 2);
                break;
            case "player":
                Box(46, 12, 128, 74, Ink, 8); Shape(color, 98, 32, 132, 49, 98, 66); Box(46, 94, 128, 6, Ink, 3); Box(46, 94, 52, 6, color, 3);
                break;
            default:   // wave
                for (int i = 0; i < 17; i++) { double h = 16 + (i * 37 % 61); Box(38 + i * 8.6, 55 - h / 2, 5, h, i % 3 == 0 ? Paper : color, 2); }
                break;
        }
        return new Viewbox { Child = c, Stretch = Stretch.Uniform, MaxHeight = 118 };
    }
}
