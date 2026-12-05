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
}
