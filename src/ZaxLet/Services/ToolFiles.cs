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

/// <summary>
/// File operations for the Tools window. Every result is a new file next to the source (never overwrites).
/// Runs on a background thread; error messages are Indonesian keys for <see cref="L"/>.
/// </summary>
public static class ToolFiles
{
    static ToolFiles() => PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;

    static Exception Bad(string message) => new FormatException(message);

    /// <summary>First free "name.ext", "name (2).ext", ... in a folder.</summary>
    public static string Free(string dir, string stem, string ext)
    {
        var p = Path.Combine(dir, stem + ext);
        for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(dir, $"{stem} ({i}){ext}");
        return p;
    }

    static string Beside(string src, string suffix, string ext = null) =>
        Free(Path.GetDirectoryName(Path.GetFullPath(src)), Path.GetFileNameWithoutExtension(src) + suffix, ext ?? Path.GetExtension(src));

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

    // ---------- PDF ----------

    static PdfSharp.Pdf.PdfDocument Import(string path, string password = null)
    {
        try
        {
            return string.IsNullOrEmpty(password)
                ? PdfReader.Open(path, PdfDocumentOpenMode.Import)
                : PdfReader.Open(path, password, PdfDocumentOpenMode.Import);
        }
        catch (PdfReaderException) { throw Bad(string.IsNullOrEmpty(password) ? "PDF tidak bisa dibuka (rusak atau terkunci sandi)" : "Sandi salah atau PDF rusak"); }
    }

    static string SavePdf(PdfSharp.Pdf.PdfDocument doc, string path)
    {
        doc.Save(path);
        return path;
    }

    public static string MergePdf(string[] files)
    {
        if (files.Length < 2) throw Bad("Pilih minimal dua PDF");
        using var o = new PdfSharp.Pdf.PdfDocument();
        foreach (var f in files)
        {
            using var src = Import(f);
            foreach (var page in src.Pages) o.AddPage(page);
        }
        return SavePdf(o, Beside(files[0], "_gabung"));
    }

    public static string SplitPdf(string file)
    {
        using var src = Import(file);
        var dir = Free(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileNameWithoutExtension(file) + "_halaman", "");
        Directory.CreateDirectory(dir);
        for (int i = 0; i < src.PageCount; i++)
        {
            using var one = new PdfSharp.Pdf.PdfDocument();
            one.AddPage(src.Pages[i]);
            one.Save(Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(file)}_{i + 1:000}.pdf"));
        }
        return dir;
    }

    static string Pick(string file, string suffix, Func<int, IEnumerable<int>> pages)
    {
        using var src = Import(file);
        var keep = pages(src.PageCount).ToList();
        if (keep.Count == 0) throw Bad("Tidak ada halaman yang tersisa");
        using var o = new PdfSharp.Pdf.PdfDocument();
        foreach (var n in keep) o.AddPage(src.Pages[n - 1]);
        return SavePdf(o, Beside(file, suffix));
    }

    public static string TakePages(string file, string spec) => Pick(file, "_pilih", total => ToolOps.Pages(spec, total));

    public static string DeletePages(string file, string spec) => Pick(file, "_hapus", total =>
    {
        var gone = ToolOps.Pages(spec, total).ToHashSet();
        return Enumerable.Range(1, total).Where(n => !gone.Contains(n));
    });

    /// <summary>Copy of every page (drops document info, XMP and bookmarks).</summary>
    public static string CleanPdf(string file) => Pick(file, "_bersih", total => Enumerable.Range(1, total));

    static string Edit(string file, string suffix, Action<PdfSharp.Pdf.PdfDocument> change)
    {
        using var src = Import(file);
        using var o = new PdfSharp.Pdf.PdfDocument();
        foreach (var page in src.Pages) o.AddPage(page);
        change(o);
        return SavePdf(o, Beside(file, suffix));
    }

    public static string RotatePdf(string file, string degrees) => Edit(file, "_putar", doc =>
    {
        int add = degrees switch { "180" => 180, "Kiri 90" => 270, _ => 90 };
        foreach (var p in doc.Pages) p.Rotate = (p.Rotate + add) % 360;
    });

    public static string NumberPages(string file, string position) => Edit(file, "_nomor", doc =>
    {
        var font = new XFont("Arial", 10);
        for (int i = 0; i < doc.PageCount; i++)
        {
            using var g = XGraphics.FromPdfPage(doc.Pages[i], XGraphicsPdfPageOptions.Append);
            var area = new XRect(36, g.PageSize.Height - 36, g.PageSize.Width - 72, 20);
            var format = position == "Tengah" ? XStringFormats.Center : XStringFormats.CenterRight;
            g.DrawString((i + 1).ToString(), font, XBrushes.Black, area, format);
        }
    });

    public static string WatermarkPdf(string file, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw Bad("Isi teks watermark");
        return Edit(file, "_wm", doc =>
        {
            foreach (var page in doc.Pages)
            {
                using var g = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                double w = g.PageSize.Width, h = g.PageSize.Height;
                var font = new XFont("Arial", 60, XFontStyleEx.Bold);
                double fit = Math.Min(1, Math.Sqrt(w * w + h * h) * 0.7 / g.MeasureString(text, font).Width);
                if (fit < 1) font = new XFont("Arial", 60 * fit, XFontStyleEx.Bold);
                g.TranslateTransform(w / 2, h / 2);
                g.RotateTransform(-Math.Atan(h / w) * 180 / Math.PI);
                g.DrawString(text, font, new XSolidBrush(XColor.FromArgb(70, 128, 128, 128)), new XPoint(0, 0), XStringFormats.Center);
            }
        });
    }

    public static string LockPdf(string file, string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 4) throw Bad("Sandi minimal 4 karakter");
        return Edit(file, "_terkunci", doc =>
        {
            doc.SecuritySettings.UserPassword = password;
            doc.SecuritySettings.OwnerPassword = password;
            doc.SecurityHandler.SetEncryptionToV5();   // AES-256
        });
    }

    public static string UnlockPdf(string file, string password)
    {
        if (string.IsNullOrEmpty(password)) throw Bad("Isi sandi PDF");
        using var src = Import(file, password);
        using var o = new PdfSharp.Pdf.PdfDocument();
        foreach (var page in src.Pages) o.AddPage(page);
        return SavePdf(o, Beside(file, "_terbuka"));
    }

    public static string PdfInfo(string[] files)
    {
        var o = new StringBuilder();
        foreach (var f in files)
        {
            using var doc = Import(f);
            o.AppendLine(Path.GetFileName(f));
            o.AppendLine("  " + L.F("{0} halaman, {1}", doc.PageCount, FileCompress.FmtSize(new FileInfo(f).Length)));
            if (doc.PageCount > 0) o.AppendLine($"  {doc.Pages[0].Width.Millimeter:0} x {doc.Pages[0].Height.Millimeter:0} mm");
        }
        return o.ToString();
    }

    public static string PdfToImages(string file, string dpiText)
    {
        int dpi = ToolOps.Int(dpiText, 50, 600);
        var storage = Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(file)).AsTask().GetAwaiter().GetResult();
        WinPdf.PdfDocument doc;
        try { doc = WinPdf.PdfDocument.LoadFromFileAsync(storage).AsTask().GetAwaiter().GetResult(); }
        catch (Exception ex) { App.Log(ex); throw Bad("PDF tidak bisa dibuka (rusak atau terkunci sandi)"); }
        var dir = Free(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileNameWithoutExtension(file) + "_gambar", "");
        Directory.CreateDirectory(dir);
        for (uint i = 0; i < doc.PageCount; i++)
        {
            using var page = doc.GetPage(i);
            using var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            // page.Size is in 96-DPI units
            var opts = new WinPdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Min(8000, page.Size.Width * dpi / 96) };
            page.RenderToStreamAsync(ms, opts).AsTask().GetAwaiter().GetResult();
            using var fs = File.Create(Path.Combine(dir, $"{i + 1:000}.png"));
            ms.AsStreamForRead().CopyTo(fs);
        }
        return dir;
    }

    public static string ImagesToPdf(string[] files)
    {
        using var o = new PdfSharp.Pdf.PdfDocument();
        foreach (var f in files)
        {
            using var bmp = Load(f);
            using var ms = new MemoryStream();
            bmp.Save(ms, Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" ? ImageFormat.Jpeg : ImageFormat.Png);
            ms.Position = 0;
            using var img = XImage.FromStream(ms);
            // A4, orientation follows the picture, 10 mm margin, never upscaled past 72 DPI
            var page = o.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            if (img.PixelWidth > img.PixelHeight) page.Orientation = PdfSharp.PageOrientation.Landscape;
            using var g = XGraphics.FromPdfPage(page);
            double margin = XUnit.FromMillimeter(10).Point, w = g.PageSize.Width - 2 * margin, h = g.PageSize.Height - 2 * margin;
            double k = Math.Min(1, Math.Min(w / img.PixelWidth, h / img.PixelHeight));
            double iw = img.PixelWidth * k, ih = img.PixelHeight * k;
            g.DrawImage(img, (g.PageSize.Width - iw) / 2, (g.PageSize.Height - ih) / 2, iw, ih);
        }
        return SavePdf(o, Beside(files[0], "", ".pdf"));
    }

    // ---------- files ----------

    public static string Zip(string[] paths)
    {
        var first = Path.GetFullPath(paths[0]).TrimEnd('\\');
        var target = Free(Path.GetDirectoryName(first), Path.GetFileNameWithoutExtension(first), ".zip");
        using var zip = ZipFile.Open(target, ZipArchiveMode.Create);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string file, string name)
        {
            var n = name;
            for (int i = 2; !used.Add(n); i++) n = $"{i}_{name}";
            zip.CreateEntryFromFile(file, n);
        }
        foreach (var p in paths)
        {
            if (!Directory.Exists(p)) { Add(p, Path.GetFileName(p)); continue; }
            var root = Path.GetDirectoryName(Path.GetFullPath(p).TrimEnd('\\'));
            foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                if (!Path.GetFullPath(f).Equals(target, StringComparison.OrdinalIgnoreCase)) Add(f, Path.GetRelativePath(root, f).Replace('\\', '/'));
        }
        return target;
    }

    public static string Unzip(string file)
    {
        var dir = Free(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileNameWithoutExtension(file), "");
        try { ZipFile.ExtractToDirectory(file, dir); }   // .NET rejects entries that would land outside dir
        catch (InvalidDataException) { throw Bad("Arsip zip rusak atau bukan zip"); }
        return dir;
    }

    public static string HashFiles(string[] files, string algorithm)
    {
        var o = new StringBuilder();
        foreach (var f in files)
        {
            using var h = ToolOps.Hasher(algorithm);
            using var fs = File.OpenRead(f);
            o.AppendLine($"{ToolOps.Hex(h.ComputeHash(fs))}  {Path.GetFileName(f)}");
        }
        return o.ToString();
    }

    public static string FileInfoText(string[] files) => string.Join(Environment.NewLine, files.Select(f =>
    {
        var i = new FileInfo(f);
        return $"{i.Name}{Environment.NewLine}  {FileCompress.FmtSize(i.Length)} ({i.Length:N0} byte){Environment.NewLine}  {L.F("Dibuat {0}, diubah {1}", i.CreationTime.ToString("yyyy-MM-dd HH:mm"), i.LastWriteTime.ToString("yyyy-MM-dd HH:mm"))}";
    }));

    /// <summary>New name: find/replace in the name, then prefix; "{n}" in the prefix is a counter. Preview unless <paramref name="apply"/>; existing files are never overwritten.</summary>
    public static string Rename(string[] files, string find, string with, string prefix, bool apply)
    {
        var o = new StringBuilder(apply ? "" : L.T("Pratinjau, belum ada yang diubah:") + Environment.NewLine);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int n = 0;
        foreach (var f in files)
        {
            n++;
            var name = Path.GetFileNameWithoutExtension(f);
            if (!string.IsNullOrEmpty(find)) name = name.Replace(find, with ?? "");
            name = (prefix ?? "").Replace("{n}", n.ToString("000")) + name;
            var full = name + Path.GetExtension(f);
            if (name.Trim().Length == 0 || full.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw Bad("Nama hasil tidak valid");
            var target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f)), full);
            bool same = target.Equals(Path.GetFullPath(f), StringComparison.Ordinal);
            bool clash = !same && (!taken.Add(target) || File.Exists(target) && !target.Equals(Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase));
            o.AppendLine($"{Path.GetFileName(f)}  →  {full}{(clash ? "  " + L.T("(dilewati: nama sudah ada)") : "")}");
            if (apply && !same && !clash) File.Move(f, target);
        }
        return o.ToString();
    }

    // ---------- media (ffmpeg) ----------

    static string Ffmpeg(string src, string suffix, string ext, string[] before, params string[] after)
    {
        var exe = CaptureService.FindFfmpeg() ?? throw Bad("Butuh ffmpeg: pasang di Pengaturan, bagian Add-on");
        var target = Beside(src, suffix, ext);
        var psi = new ProcessStartInfo(exe) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in new[] { "-hide_banner", "-nostdin", "-n" }.Concat(before).Concat(new[] { "-i", src }).Concat(after).Append(target))
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        var log = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode == 0) return target;
        try { File.Delete(target); } catch (IOException) { }
        throw new FormatException(L.F("ffmpeg gagal: {0}", log.Trim().Split('\n').Last().Trim()));
    }

    static readonly string[] None = Array.Empty<string>();

    public static string ExtractAudio(string src) => Ffmpeg(src, "", ".mp3", None, "-vn", "-c:a", "libmp3lame", "-q:a", "2");

    public static string CompressVideo(string src, string level) => Ffmpeg(src, "_kecil", ".mp4", None,
        "-c:v", "libx264", "-crf", level switch { "Tinggi" => "23", "Kecil" => "32", _ => "28" }, "-preset", "medium", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k");

    public static string ToMp4(string src) => Ffmpeg(src, "", ".mp4", None, "-c:v", "libx264", "-crf", "21", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k");

    /// <summary>Cut without re-encoding, so it is fast but snaps to the nearest keyframe.</summary>
    public static string Trim(string src, string from, string to)
    {
        var before = new List<string>();
        if (!string.IsNullOrWhiteSpace(from)) before.AddRange(new[] { "-ss", from.Trim() });
        if (!string.IsNullOrWhiteSpace(to)) before.AddRange(new[] { "-to", to.Trim() });
        if (before.Count == 0) throw Bad("Isi waktu mulai atau selesai (contoh 0:15)");
        return Ffmpeg(src, "_potong", Path.GetExtension(src), before.ToArray(), "-c", "copy");
    }

    public static string ToGif(string src, string width) => Ffmpeg(src, "", ".gif", None,
        "-vf", $"fps=10,scale={ToolOps.Int(width, 100, 1920)}:-1:flags=lanczos");

    public static string ConvertAudio(string src, string format) => Ffmpeg(src, "", "." + format.ToLowerInvariant(), None, "-vn");
}
