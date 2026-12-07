using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Pdf.IO;
using WinPdf = Windows.Data.Pdf;

namespace ZaxLet;

/// <summary>One page of one opened PDF, with the extra turn (0, 90, 180, 270) the user gave it.</summary>
public readonly record struct PdfPageRef(PdfSource Src, int Index, int Rot = 0);

/// <summary>Things applied to the whole output when it is written; each is off when null or empty.</summary>
public sealed record PdfSaveOptions(string Number = null, string Watermark = null, string Password = null);

/// <summary>The PDF needs a password (none given, or a wrong one).</summary>
public sealed class PdfPasswordException : Exception { }

/// <summary>
/// An opened PDF or picture (a picture becomes a one-page PDF). The bytes are read once, so the file on disk
/// stays free and can be overwritten while open. PDFsharp copies pages out of it, Windows.Data.Pdf draws them.
/// </summary>
public sealed class PdfSource : IDisposable
{
    public const int ThumbWidth = 240;
    static readonly string[] ImageExt = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp" };

    public static bool IsPdf(string path) => path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    public static bool IsImage(string path) => ImageExt.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());
    public static bool Takes(string path) => IsPdf(path) || IsImage(path);

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public int Count { get; }
    public long Bytes { get; }

    readonly PdfSharp.Pdf.PdfDocument _doc;
    readonly WinPdf.PdfDocument _view;
    readonly MemoryStream _data;
    readonly Dictionary<int, BitmapSource> _thumbs = new();

    PdfSource(string path, byte[] bytes, string password)
    {
        Path = path;
        Bytes = bytes.Length;
        _data = new MemoryStream(bytes);
        try
        {
            _doc = string.IsNullOrEmpty(password)
                ? PdfReader.Open(_data, PdfDocumentOpenMode.Import)
                : PdfReader.Open(_data, password, PdfDocumentOpenMode.Import);
            if (_doc.PageCount == 0) throw new FormatException("PDF tidak punya halaman");
            _view = View(bytes);
            Count = _doc.PageCount;
        }
        catch (FormatException) { _data.Dispose(); throw; }
        catch (Exception ex)
        {
            _data.Dispose();
            if (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase)) throw new PdfPasswordException();
            App.Log(ex);
            throw new FormatException("PDF tidak bisa dibuka (rusak atau terkunci sandi)");
        }
    }

    static WinPdf.PdfDocument Load(byte[] bytes) =>
        WinPdf.PdfDocument.LoadFromStreamAsync(new MemoryStream(bytes).AsRandomAccessStream()).AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// The thumbnail renderer. Windows.Data.Pdf cannot open every encrypted PDF (AES-256 from PDFsharp, for one), so on failure it
    /// gets a plain copy of the pages that PDFsharp already decrypted.
    /// </summary>
    WinPdf.PdfDocument View(byte[] bytes)
    {
        try { return Load(bytes); }
        catch (Exception ex) when (ex is not FormatException)
        {
            using var o = new PdfSharp.Pdf.PdfDocument();
            foreach (PdfSharp.Pdf.PdfPage p in _doc.Pages) o.AddPage(p);
            using var ms = new MemoryStream();
            o.Save(ms, false);
            return Load(ms.ToArray());
        }
    }

    /// <summary>A PDF or a picture. Blocking (reads the file, parses it twice): call it off the UI thread.</summary>
    public static PdfSource Open(string path, string password = null)
    {
        if (!File.Exists(path)) throw new FormatException("File tidak ditemukan");
        if (new FileInfo(path).Length > FileCompress.MaxSourceBytes) throw new FormatException("Ukuran file melebihi batas 300 MB.");
        if (!IsImage(path)) return new PdfSource(path, File.ReadAllBytes(path), password);
        using var o = new PdfSharp.Pdf.PdfDocument();
        ToolFiles.ImagePage(o, path);
        using var ms = new MemoryStream();
        o.Save(ms, false);
        return new PdfSource(path, ms.ToArray(), null);
    }

    public IEnumerable<PdfPageRef> Pages() => Enumerable.Range(0, Count).Select(i => new PdfPageRef(this, i));

    public BitmapSource CachedThumb(int index) { lock (_thumbs) return _thumbs.GetValueOrDefault(index); }

    BitmapSource Render(int index, int width)
    {
        using var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        lock (_view)
        {
            using var page = _view.GetPage((uint)index);
            // page.Size is in 96-DPI units; cap the longer side so tall pages do not run out of memory
            double tall = Math.Max(1e-3, page.Size.Height / Math.Max(1, page.Size.Width));
            var opts = new WinPdf.PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Max(1, Math.Min(Math.Min(width, 8000), 8000 / tall)),
                BackgroundColor = new Windows.UI.Color { A = 255, R = 255, G = 255, B = 255 }
            };
            page.RenderToStreamAsync(ms, opts).AsTask().GetAwaiter().GetResult();
        }
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms.AsStreamForRead();
        img.EndInit();
        img.Freeze();
        return img;
    }

    /// <summary>Thumbnail on a white page, frozen so any thread can use it; null when the page cannot be drawn. Blocking.</summary>
    public BitmapSource Thumb(int index)
    {
        if (CachedThumb(index) is { } hit) return hit;
        try
        {
            var img = Render(index, ThumbWidth);
            lock (_thumbs) _thumbs[index] = img;
            return img;
        }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    /// <summary>The page as a PNG at this DPI (a PDF page is 96 DPI at 100%), turned by <paramref name="rot"/> degrees.</summary>
    public void SavePng(int index, int rot, int dpi, string path)
    {
        double w;
        lock (_view) { using var page = _view.GetPage((uint)index); w = page.Size.Width; }
        BitmapSource img = Render(index, (int)Math.Round(w * dpi / 96.0));
        if (rot != 0) { var t = new TransformedBitmap(img, new RotateTransform(rot)); t.Freeze(); img = t; }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(img));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>Writes these pages, in this order, as a new PDF. Goes through a temp file so overwriting a file that is also a source is safe.</summary>
    public static void Write(IEnumerable<PdfPageRef> pages, string path, PdfSaveOptions opt = null)
    {
        var list = pages.ToList();
        if (list.Count == 0) throw new FormatException("Tidak ada halaman yang tersisa");
        if (!string.IsNullOrEmpty(opt?.Password) && opt.Password.Length < 4) throw new FormatException("Sandi minimal 4 karakter");
        using var o = new PdfSharp.Pdf.PdfDocument();
        foreach (var p in list)
        {
            var np = o.AddPage(p.Src._doc.Pages[p.Index]);
            if (p.Rot != 0) np.Rotate = ((np.Rotate + p.Rot) % 360 + 360) % 360;
        }
        if (opt?.Number != null) ToolFiles.NumberOn(o, opt.Number);
        if (!string.IsNullOrWhiteSpace(opt?.Watermark)) ToolFiles.WatermarkOn(o, opt.Watermark.Trim());
        if (!string.IsNullOrEmpty(opt?.Password)) ToolFiles.LockOn(o, opt.Password);
        var tmp = path + ".zaxtmp";
        try { o.Save(tmp); File.Move(tmp, path, true); }
        catch { try { File.Delete(tmp); } catch { } throw; }
    }

    public void Dispose()
    {
        _doc.Dispose();
        _data.Dispose();
        lock (_thumbs) _thumbs.Clear();
    }
}

/// <summary>The working order of pages (from one or more PDFs) with undo. No UI: move, delete, insert, replace and turn are plain list edits.</summary>
public sealed class PageList
{
    public List<PdfPageRef> Items { get; } = new();
    readonly Stack<PdfPageRef[]> _undo = new();
    int _ver, _savedVer;

    public bool CanUndo => _undo.Count > 0;
    public bool Dirty => _ver != _savedVer;
    public void MarkSaved() => _savedVer = _ver;

    void Snap() { _undo.Push(Items.ToArray()); _ver++; }

    /// <summary>Moves page <paramref name="from"/> to the gap <paramref name="gap"/> (0..Count, counted before the move). False when nothing changes.</summary>
    public bool Move(int from, int gap)
    {
        if (from < 0 || from >= Items.Count || gap < 0 || gap > Items.Count) return false;
        int to = gap > from ? gap - 1 : gap;
        if (to == from) return false;
        Snap();
        var p = Items[from];
        Items.RemoveAt(from);
        Items.Insert(to, p);
        return true;
    }

    public void Delete(int index) { Snap(); Items.RemoveAt(index); }

    public void Insert(int gap, IEnumerable<PdfPageRef> pages) { Snap(); Items.InsertRange(Math.Clamp(gap, 0, Items.Count), pages); }

    public void Replace(int index, IEnumerable<PdfPageRef> pages) { Snap(); Items.RemoveAt(index); Items.InsertRange(index, pages); }

    /// <summary>Turns one page, or all of them when <paramref name="index"/> is -1.</summary>
    public void Rotate(int index, int degrees)
    {
        Snap();
        for (int i = 0; i < Items.Count; i++)
            if (index < 0 || i == index) Items[i] = Items[i] with { Rot = ((Items[i].Rot + degrees) % 360 + 360) % 360 };
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        Items.Clear();
        Items.AddRange(_undo.Pop());
        _ver++;
    }
}
