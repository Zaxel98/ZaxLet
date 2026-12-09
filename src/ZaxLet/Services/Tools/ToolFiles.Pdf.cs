using System;
using System.Drawing.Imaging;
using System.IO;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace ZaxLet;

/// <summary>Page drawing used when <see cref="PdfSource.Write"/> saves from the PDF Studio (page numbers, watermark, password, pictures as pages).</summary>
public static partial class ToolFiles
{
    internal static (double w, double h) VisualPage(XGraphics g, PdfPage page)
    {
        double w = g.PageSize.Width, h = g.PageSize.Height;
        // a cropped page (or one from a PDF whose MediaBox does not start at 0,0) is not drawn from the PDF origin; y runs down here, up in the PDF
        var mb = page.MediaBox;
        if (mb.X1 != 0 || mb.Y1 != 0) g.TranslateTransform(mb.X1, -mb.Y1);
        int rot = ((page.Rotate % 360) + 360) % 360;
        switch (rot)
        {
            case 90:
                g.TranslateTransform(0, h);
                g.RotateTransform(-90);
                return (h, w);
            case 180:
                g.TranslateTransform(w, h);
                g.RotateTransform(180);
                return (w, h);
            case 270:
                g.TranslateTransform(w, 0);
                g.RotateTransform(90);
                return (h, w);
            default:
                return (w, h);
        }
    }

    internal static void NumberOn(PdfSharp.Pdf.PdfDocument doc, string position)
    {
        var font = new XFont("Arial", 10);
        for (int i = 0; i < doc.PageCount; i++)
        {
            using var g = XGraphics.FromPdfPage(doc.Pages[i], XGraphicsPdfPageOptions.Append);
            var (vw, vh) = VisualPage(g, doc.Pages[i]);
            double pad = Math.Min(36, vw * 0.1);
            var area = new XRect(pad, Math.Max(0, vh - 36), Math.Max(1, vw - 2 * pad), 20);
            var format = position == "Tengah" ? XStringFormats.Center : XStringFormats.CenterRight;
            g.DrawString((i + 1).ToString(), font, XBrushes.Black, area, format);
        }
    }

    internal static void WatermarkOn(PdfSharp.Pdf.PdfDocument doc, string text)
    {
        var baseFont = new XFont("Arial", 60, XFontStyleEx.Bold);
        var brush = new XSolidBrush(XColor.FromArgb(70, 128, 128, 128));
        foreach (var page in doc.Pages)
        {
            using var g = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var (w, h) = VisualPage(g, page);
            double tw = g.MeasureString(text, baseFont).Width;
            double fit = tw > 0 ? Math.Min(1, Math.Sqrt(w * w + h * h) * 0.7 / tw) : 1;
            var font = fit < 1 ? new XFont("Arial", Math.Max(1, 60 * fit), XFontStyleEx.Bold) : baseFont;
            g.TranslateTransform(w / 2, h / 2);
            g.RotateTransform(-Math.Atan(h / w) * 180 / Math.PI);
            g.DrawString(text, font, brush, new XPoint(0, 0), XStringFormats.Center);
        }
    }

    internal static void LockOn(PdfSharp.Pdf.PdfDocument doc, string password)
    {
        doc.SecuritySettings.UserPassword = password;
        doc.SecuritySettings.OwnerPassword = password;
        doc.SecurityHandler.SetEncryptionToV5();   // AES-256
    }

    /// <summary>One A4 page with the picture: orientation follows the picture, 10 mm margin, never upscaled past 72 DPI.</summary>
    internal static void ImagePage(PdfSharp.Pdf.PdfDocument o, string f)
    {
        using var bmp = Load(f);
        using var ms = new MemoryStream();
        bmp.Save(ms, Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" ? ImageFormat.Jpeg : ImageFormat.Png);
        ms.Position = 0;
        using var img = XImage.FromStream(ms);
        var page = o.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        if (img.PixelWidth > img.PixelHeight) page.Orientation = PdfSharp.PageOrientation.Landscape;
        using var g = XGraphics.FromPdfPage(page);
        double margin = XUnit.FromMillimeter(10).Point, w = g.PageSize.Width - 2 * margin, h = g.PageSize.Height - 2 * margin;
        double k = Math.Min(1, Math.Min(w / img.PixelWidth, h / img.PixelHeight));
        double iw = img.PixelWidth * k, ih = img.PixelHeight * k;
        g.DrawImage(img, (g.PageSize.Width - iw) / 2, (g.PageSize.Height - ih) / 2, iw, ih);
    }
}
