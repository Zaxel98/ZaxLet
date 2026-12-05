using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using WinPdf = Windows.Data.Pdf;

namespace ZaxLet;

public static partial class ToolFiles
{
    // ---------- images ----------

    /// <summary>Load as a detached 32-bit bitmap with the EXIF rotation applied; metadata is not carried over.</summary>
    static Bitmap Load(string path)
    {
        if (Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            using var fs = File.OpenRead(path);
            var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(fs, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
            using var ms = new MemoryStream();
            enc.Save(ms);
            using var png = new Bitmap(ms);
            return new Bitmap(png);
        }
        using var img = Image.FromFile(path);
        if (img.PropertyIdList.Contains(0x0112))
        {
            var o = img.GetPropertyItem(0x0112).Value[0];
            var turn = o switch
            {
                2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.RotateNoneFlipY,
                5 => RotateFlipType.Rotate90FlipX, 6 => RotateFlipType.Rotate90FlipNone, 7 => RotateFlipType.Rotate270FlipX,
                8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone
            };
            img.RotateFlip(turn);
        }
        return new Bitmap(img);
    }

    static void Save(Bitmap bmp, string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".jpg" or ".jpeg")
        {
            using var flat = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(flat))
            {
                g.Clear(Color.White);
                g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
            }
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var p = new EncoderParameters(1);
            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
            flat.Save(path, codec, p);
            return;
        }
        bmp.Save(path, ext switch { ".bmp" => ImageFormat.Bmp, ".tif" or ".tiff" => ImageFormat.Tiff, ".gif" => ImageFormat.Gif, _ => ImageFormat.Png });
    }

    /// <summary>Output keeps the source format; formats that cannot be written (webp) become png.</summary>
    static string SameFormat(string src) => Path.GetExtension(src).ToLowerInvariant() is var e && e is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff" ? e : ".png";

    static string Each(string[] files, string suffix, string ext, Func<Bitmap, Bitmap> change)
    {
        string last = null;
        foreach (var f in files)
        {
            using var src = Load(f);
            var made = change(src);
            try
            {
                last = Beside(f, suffix, ext ?? SameFormat(f));
                Save(made, last);
            }
            finally { if (!ReferenceEquals(made, src)) made.Dispose(); }
        }
        return last;
    }

    public static string ConvertImages(string[] files, string format) => Each(files, "", "." + format.ToLowerInvariant(), b => b);

    public static string StripImageMetadata(string[] files) => Each(files, "_bersih", null, b => b);

    public static string Rotate(string[] files, string mode) => Each(files, "_putar", null, b =>
    {
        b.RotateFlip(mode switch
        {
            "Kiri 90" => RotateFlipType.Rotate270FlipNone,
            "180" => RotateFlipType.Rotate180FlipNone,
            "Cermin" => RotateFlipType.RotateNoneFlipX,
            "Balik vertikal" => RotateFlipType.RotateNoneFlipY,
            _ => RotateFlipType.Rotate90FlipNone
        });
        return b;
    });

    public static string CropRatio(string[] files, string ratio)
    {
        var p = ratio.Split(':');
        double want = double.Parse(p[0]) / double.Parse(p[1]);
        return Each(files, "_potong", null, b =>
        {
            int w = b.Width, h = b.Height;
            if ((double)w / h > want) w = Math.Max(1, (int)Math.Round(h * want));
            else h = Math.Max(1, (int)Math.Round(w / want));
            return b.Clone(new Rectangle((b.Width - w) / 2, (b.Height - h) / 2, w, h), PixelFormat.Format32bppArgb);
        });
    }

    public static string Combine(string[] files, bool vertical)
    {
        if (files.Length < 2) throw Bad("Pilih minimal dua gambar");
        var all = new List<Bitmap>();
        try
        {
            foreach (var f in files) all.Add(Load(f));
            long w = vertical ? all.Max(b => b.Width) : all.Sum(b => (long)b.Width);
            long h = vertical ? all.Sum(b => (long)b.Height) : all.Max(b => b.Height);
            if (w * h > 120_000_000) throw Bad("Hasil gabungan terlalu besar");
            using var o = new Bitmap((int)w, (int)h);
            using (var g = Graphics.FromImage(o))
            {
                int at = 0;
                foreach (var b in all)
                {
                    g.DrawImage(b, vertical ? (o.Width - b.Width) / 2 : at, vertical ? at : (o.Height - b.Height) / 2, b.Width, b.Height);
                    at += vertical ? b.Height : b.Width;
                }
            }
            var path = Beside(files[0], "_gabung", ".png");
            Save(o, path);
            return path;
        }
        finally { all.ForEach(b => b.Dispose()); }
    }

    public static string SplitGrid(string file, int cols, int rows)
    {
        using var b = Load(file);
        if (b.Width < cols || b.Height < rows) throw Bad("Gambar terlalu kecil untuk dibagi segitu");
        var dir = Free(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileNameWithoutExtension(file) + "_bagian", "");
        Directory.CreateDirectory(dir);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                var area = Rectangle.FromLTRB(c * b.Width / cols, r * b.Height / rows, (c + 1) * b.Width / cols, (r + 1) * b.Height / rows);
                using var part = b.Clone(area, PixelFormat.Format32bppArgb);
                Save(part, Path.Combine(dir, $"{r + 1}-{c + 1}{SameFormat(file)}"));
            }
        return dir;
    }

    public static string Watermark(string[] files, string text, string position)
    {
        if (string.IsNullOrWhiteSpace(text)) throw Bad("Isi teks watermark");
        return Each(files, "_wm", null, b =>
        {
            var o = new Bitmap(b);
            using var g = Graphics.FromImage(o);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float size = Math.Max(12, Math.Min(o.Width, o.Height) / 22f);
            using var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
            var m = g.MeasureString(text, font);
            float x = position.Contains("kiri") ? size : position == "Tengah" ? (o.Width - m.Width) / 2 : o.Width - m.Width - size;
            float y = position.StartsWith("Atas") ? size : position == "Tengah" ? (o.Height - m.Height) / 2 : o.Height - m.Height - size;
            using var shadow = new SolidBrush(Color.FromArgb(140, 0, 0, 0));
            using var white = new SolidBrush(Color.FromArgb(220, 255, 255, 255));
            g.DrawString(text, font, shadow, x + 2, y + 2);
            g.DrawString(text, font, white, x, y);
            return o;
        });
    }

    /// <summary>Square ICO with PNG entries (16, 32, 48, 256); a non-square source is centered on transparency.</summary>
    public static string ToIco(string file)
    {
        using var src = Load(file);
        var sizes = new[] { 16, 32, 48, 256 };
        var pngs = sizes.Select(s =>
        {
            using var canvas = new Bitmap(s, s);
            using (var g = Graphics.FromImage(canvas))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                double k = (double)s / Math.Max(src.Width, src.Height);
                int w = Math.Max(1, (int)(src.Width * k)), h = Math.Max(1, (int)(src.Height * k));
                g.DrawImage(src, (s - w) / 2, (s - h) / 2, w, h);
            }
            using var ms = new MemoryStream();
            canvas.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }).ToList();
        var path = Beside(file, "", ".ico");
        using var o = new BinaryWriter(File.Create(path));
        o.Write((short)0); o.Write((short)1); o.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            o.Write((byte)(sizes[i] % 256)); o.Write((byte)(sizes[i] % 256)); o.Write((byte)0); o.Write((byte)0);
            o.Write((short)1); o.Write((short)32); o.Write(pngs[i].Length); o.Write(offset);
            offset += pngs[i].Length;
        }
        pngs.ForEach(o.Write);
        return path;
    }

    public static string ImageInfo(string[] files)
    {
        var o = new StringBuilder();
        foreach (var f in files)
        {
            using var img = Image.FromFile(f);
            o.AppendLine(Path.GetFileName(f));
            o.AppendLine($"  {img.Width} x {img.Height} px, {img.HorizontalResolution:0} DPI, {FileCompress.FmtSize(new FileInfo(f).Length)}");
            if (img.PropertyIdList.Contains(0x8825)) o.AppendLine("  " + L.T("Berisi data lokasi (GPS)"));
        }
        return o.ToString();
    }
}
