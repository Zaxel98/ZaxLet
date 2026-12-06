using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace ZaxLet;

public sealed record ToolInput(string Text, string Second, string[] Files, string[] Opts);

/// <summary>Text to show, and/or a file or folder that was written.</summary>
public sealed record ToolResult(string Text, string Path = null);

public sealed class ToolDef
{
    public string Cat, Id, Name, Hint;
    public bool Text;                 // has a text input box
    public string Second;             // label of a second text box
    public string Filter;             // file input: dialog filter; null = no files
    public bool Many;                 // more than one file
    public bool Folders;              // dropped or picked folders are accepted
    public (string Label, string Value)[] Opts = Array.Empty<(string, string)>();   // a value with "|" is a list of choices, first = default
    public Func<ToolInput, ToolResult> Run;
    public Action Launch;             // existing feature: runs on click, no page
    public bool CloseFirst;           // screen tools: the Tools window must not be in the picture
}

/// <summary>The tools shown in the Tools window, a hand-picked set rather than everything that could exist.</summary>
public static class ToolCatalog
{
    public static readonly (string Name, string Glyph)[] Categories =
    {
        ("Gambar", "\uE91B"), ("PDF", "\uEA90"), ("Data", "\uE9D2"), ("Developer", "\uE943"),
        ("Teks", "\uE8D2"), ("File", "\uE8B7"), ("Utilitas", "\uE90F"), ("Media", "\uE714"),
    };

    const string Images = "Gambar|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp";
    const string Pdfs = "PDF|*.pdf";
    const string Any = "Semua file|*.*";
    const string Videos = "Video|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v";
    const string Sounds = "Audio|*.mp3;*.wav;*.m4a;*.ogg;*.flac;*.aac;*.opus";

    static (string, string)[] O(params string[] pairs) => Enumerable.Range(0, pairs.Length / 2).Select(i => (pairs[i * 2], pairs[i * 2 + 1])).ToArray();

    static ToolDef T(string cat, string id, string name, string hint, Func<ToolInput, string> run, params string[] opts) =>
        new() { Cat = cat, Id = id, Name = name, Hint = hint, Text = true, Opts = O(opts), Run = i => new ToolResult(run(i)) };

    /// <summary>No input box: only options.</summary>
    static ToolDef N(string cat, string id, string name, string hint, Func<ToolInput, string> run, params string[] opts) =>
        new() { Cat = cat, Id = id, Name = name, Hint = hint, Opts = O(opts), Run = i => new ToolResult(run(i)) };

    static ToolDef F(string cat, string id, string name, string hint, string filter, bool many, Func<ToolInput, ToolResult> run, params string[] opts) =>
        new() { Cat = cat, Id = id, Name = name, Hint = hint, Filter = filter, Many = many, Opts = O(opts), Run = run };

    static ToolDef Go(string cat, string id, string name, string hint, Action launch, bool closeFirst = false) =>
        new() { Cat = cat, Id = id, Name = name, Hint = hint, Launch = launch, CloseFirst = closeFirst };

    static ToolResult Wrote(string path) => new(null, path);

    static string PickFile(string filter)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T(filter.Split('|')[0]) + "|" + filter.Split('|')[1] };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    static void Compress()
    {
        if (PickFile("Gambar atau PDF|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.pdf") is { } f) CompressPopup.Show(f);
    }

    static void Duplicates()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Pilih folder untuk mencari file duplikat") };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName)) DupWindow.Show(dlg.FolderName);
    }

    static ToolResult Qr(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("Isi teks atau tautan");
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ZaxLet");
        Directory.CreateDirectory(dir);
        var path = ToolFiles.Free(dir, "qr", ".png");
        try
        {
            using var gen = new QRCoder.QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
            using var ms = new MemoryStream(new QRCoder.BitmapByteQRCode(data).GetGraphic(8));
            using var bmp = new System.Drawing.Bitmap(ms);
            bmp.Save(path, ImageFormat.Png);
        }
        catch (QRCoder.Exceptions.DataTooLongException) { throw new FormatException("Teks terlalu panjang untuk QR"); }
        return Wrote(path);
    }

    /// <summary>Whether a file tool takes this file or folder.</summary>
    public static bool Fits(ToolDef tool, string path) => Directory.Exists(path) ? tool.Folders
        : tool.Filter.Split('|')[1].Split(';').Any(x => x == "*.*" || path.EndsWith(x.TrimStart('*'), StringComparison.OrdinalIgnoreCase));

    /// <summary>Tools that accept all of these paths, the ones made for the file type first.</summary>
    public static List<ToolDef> For(string[] paths) => All.Where(t => t.Id switch
        {
            "compress" => paths.Length == 1 && new[] { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".pdf" }.Contains(Path.GetExtension(paths[0]).ToLowerInvariant()),
            "duplicates" => paths.Length == 1 && Directory.Exists(paths[0]),
            _ => t.Filter != null && (t.Many || paths.Length == 1) && paths.All(p => Fits(t, p))
        })
        .OrderBy(t => t.Filter?.EndsWith("*.*") == true).ToList();

    public static readonly List<ToolDef> All = new()
    {
        // ---------- Gambar ----------
        Go("Gambar", "compress", "Kompres & ubah ukuran", "Gambar atau PDF ke ukuran file target", Compress),
        F("Gambar", "img-convert", "Ubah format", "JPG, PNG, WebP masuk; PNG, JPG, BMP, TIFF keluar", Images, true,
            i => Wrote(ToolFiles.ConvertImages(i.Files, i.Opts[0])), "Format hasil", "PNG|JPG|BMP|TIFF"),
        F("Gambar", "img-crop", "Potong ke rasio", "Potong dari tengah ke 1:1, 16:9, dan lainnya", Images, true,
            i => Wrote(ToolFiles.CropRatio(i.Files, i.Opts[0])), "Rasio", "1:1|4:3|3:2|16:9|9:16"),
        F("Gambar", "img-rotate", "Putar & balik", "Putar 90 atau 180 derajat, cermin", Images, true,
            i => Wrote(ToolFiles.Rotate(i.Files, i.Opts[0])), "Arah", "Kanan 90|Kiri 90|180|Cermin|Balik vertikal"),
        F("Gambar", "img-combine", "Gabung gambar", "Susun beberapa gambar jadi satu", Images, true,
            i => Wrote(ToolFiles.Combine(i.Files, i.Opts[0] == "Vertikal")), "Susunan", "Vertikal|Horizontal"),
        F("Gambar", "img-split", "Bagi jadi kotak", "Satu gambar dipotong jadi beberapa bagian", Images, false,
            i => Wrote(ToolFiles.SplitGrid(i.Files[0], ToolOps.Int(i.Opts[0], 1, 20), ToolOps.Int(i.Opts[1], 1, 20))), "Kolom", "3", "Baris", "1"),
        F("Gambar", "img-watermark", "Teks / watermark", "Tulis teks di sudut atau tengah", Images, true,
            i => Wrote(ToolFiles.Watermark(i.Files, i.Opts[0], i.Opts[1])), "Teks", "", "Posisi", "Bawah kanan|Bawah kiri|Atas kanan|Atas kiri|Tengah"),
        F("Gambar", "img-clean", "Hapus metadata", "Buang data kamera dan lokasi (JPG disimpan ulang)", Images, true,
            i => Wrote(ToolFiles.StripImageMetadata(i.Files))),
        F("Gambar", "img-ico", "Gambar ke ICO", "Ikon aplikasi 16, 32, 48, 256 px", Images, false,
            i => Wrote(ToolFiles.ToIco(i.Files[0]))),
        F("Gambar", "img-info", "Info gambar", "Dimensi, DPI, ukuran, data lokasi", Images, true,
            i => new ToolResult(ToolFiles.ImageInfo(i.Files))),

        // ---------- PDF ----------
        F("PDF", "pdf-merge", "Gabung PDF", "Urutan mengikuti daftar file", Pdfs, true, i => Wrote(ToolFiles.MergePdf(i.Files))),
        F("PDF", "pdf-split", "Pisah per halaman", "Satu file untuk tiap halaman", Pdfs, false, i => Wrote(ToolFiles.SplitPdf(i.Files[0]))),
        F("PDF", "pdf-take", "Ambil & susun halaman", "Contoh 3,1,5-7 (urutan sesuai tulisan)", Pdfs, false,
            i => Wrote(ToolFiles.TakePages(i.Files[0], i.Opts[0])), "Halaman", ""),
        F("PDF", "pdf-delete", "Hapus halaman", "Contoh 2,4-6", Pdfs, false,
            i => Wrote(ToolFiles.DeletePages(i.Files[0], i.Opts[0])), "Halaman", ""),
        F("PDF", "pdf-rotate", "Putar halaman", "Semua halaman", Pdfs, false,
            i => Wrote(ToolFiles.RotatePdf(i.Files[0], i.Opts[0])), "Arah", "Kanan 90|Kiri 90|180"),
        F("PDF", "pdf-number", "Nomor halaman", "Angka di bagian bawah", Pdfs, false,
            i => Wrote(ToolFiles.NumberPages(i.Files[0], i.Opts[0])), "Posisi", "Tengah|Kanan"),
        F("PDF", "pdf-watermark", "Watermark PDF", "Teks miring transparan di tiap halaman", Pdfs, false,
            i => Wrote(ToolFiles.WatermarkPdf(i.Files[0], i.Opts[0])), "Teks", "DRAFT"),
        F("PDF", "pdf-to-img", "PDF ke gambar", "Tiap halaman jadi PNG", Pdfs, false,
            i => Wrote(ToolFiles.PdfToImages(i.Files[0], i.Opts[0])), "DPI", "150"),
        F("PDF", "img-to-pdf", "Gambar ke PDF", "Satu gambar per halaman A4", Images, true, i => Wrote(ToolFiles.ImagesToPdf(i.Files))),
        F("PDF", "pdf-lock", "Kunci dengan sandi", "Enkripsi AES-256", Pdfs, false,
            i => Wrote(ToolFiles.LockPdf(i.Files[0], i.Opts[0])), "Sandi", ""),
        F("PDF", "pdf-unlock", "Buka kunci", "Hanya untuk PDF yang sandinya kamu tahu", Pdfs, false,
            i => Wrote(ToolFiles.UnlockPdf(i.Files[0], i.Opts[0])), "Sandi", ""),
        F("PDF", "pdf-clean", "Hapus metadata PDF", "Salin halaman saja; penanda buku ikut hilang", Pdfs, false,
            i => Wrote(ToolFiles.CleanPdf(i.Files[0]))),
        F("PDF", "pdf-info", "Info PDF", "Jumlah halaman dan ukuran", Pdfs, true, i => new ToolResult(ToolFiles.PdfInfo(i.Files))),

        // ---------- Data ----------
        T("Data", "json", "Format JSON", "Rapikan atau padatkan, sekaligus cek valid",
            i => ToolOps.Json(i.Text, i.Opts[0] == "Padatkan"), "Mode", "Rapikan|Padatkan"),
        T("Data", "csv-json", "CSV ke JSON", "Baris pertama jadi nama kolom", i => ToolOps.CsvToJson(i.Text)),
        T("Data", "json-csv", "JSON ke CSV", "Daftar objek jadi tabel", i => ToolOps.JsonToCsv(i.Text)),
        T("Data", "xml", "Format XML", "Rapikan dan cek valid", i => ToolOps.Xml(i.Text)),
        T("Data", "stats", "Statistik angka", "Rata-rata, median, simpangan baku",
            i => ToolOps.Stats(i.Text, i.Opts[0] == "Koma"), "Tanda desimal", "Titik|Koma"),

        // ---------- Developer ----------
        T("Developer", "base64", "Base64", "Encode atau decode teks",
            i => ToolOps.Base64(i.Text, i.Opts[0] == "Decode"), "Mode", "Encode|Decode"),
        T("Developer", "url", "URL encode", "Encode atau decode parameter URL",
            i => ToolOps.Url(i.Text, i.Opts[0] == "Decode"), "Mode", "Encode|Decode"),
        T("Developer", "hash", "Hash teks", "SHA-256, SHA-1, SHA-512, MD5",
            i => ToolOps.Hash(i.Text, i.Opts[0]), "Algoritma", "SHA-256|SHA-1|SHA-512|MD5"),
        N("Developer", "uuid", "UUID", "Buat UUID v4 acak", i => ToolOps.Uuids(i.Opts[0]), "Jumlah", "5"),
        T("Developer", "timestamp", "Timestamp", "Unix ke tanggal dan sebaliknya; kosong = sekarang", i => ToolOps.Timestamp(i.Text)),
        T("Developer", "jwt", "Baca JWT", "Isi header dan payload", i => ToolOps.Jwt(i.Text)),
        T("Developer", "regex", "Uji regex", "Daftar kecocokan dan grup", i => ToolOps.RegexTest(i.Text, i.Opts[0]), "Pola", ""),
        T("Developer", "base-number", "Basis angka", "Desimal, hex, biner, oktal",
            i => ToolOps.NumberBase(i.Text, i.Opts[0]), "Basis asal", "DEC|HEX|BIN|OCT"),
        T("Developer", "px-rem", "px ↔ rem", "Konversi ukuran CSS", i => ToolOps.PxRem(i.Text, i.Opts[0]), "Font dasar (px)", "16"),
        T("Developer", "color", "Warna & kontras", "HEX ke RGB/HSL, rasio WCAG",
            i => ToolOps.Color(i.Text, i.Opts[0]), "Bandingkan dengan (HEX)", "#000000"),

        // ---------- Teks ----------
        T("Teks", "count", "Hitung kata", "Kata, karakter, kalimat, waktu baca", i => ToolOps.Count(i.Text)),
        T("Teks", "case", "Ubah huruf", "UPPER, Title, camelCase, snake_case",
            i => ToolOps.ChangeCase(i.Text, i.Opts[0]), "Bentuk", "UPPER|lower|Title|Sentence|camel|Pascal|snake|kebab"),
        T("Teks", "replace", "Cari & ganti", "Teks biasa atau regex",
            i => ToolOps.Replace(i.Text, i.Opts[0], i.Opts[1], i.Opts[2] == "Regex"), "Cari", "", "Ganti dengan", "", "Mode", "Teks|Regex"),
        new() { Cat = "Teks", Id = "diff", Name = "Bandingkan teks", Hint = "Baris yang ditambah dan dihapus", Text = true, Second = "Teks pembanding",
            Run = i => new ToolResult(ToolOps.Diff(i.Text, i.Second)) },
        T("Teks", "clean", "Rapikan spasi", "Buang spasi dan baris kosong berlebih",
            i => i.Opts[0] == "Jadi satu baris" ? TextTransforms.SingleLine(i.Text) : TextTransforms.CleanSpaces(i.Text), "Mode", "Rapikan|Jadi satu baris"),
        T("Teks", "sort", "Urutkan baris", "A ke Z atau sebaliknya",
            i => ToolOps.SortLines(i.Text, i.Opts[0] == "Z-A"), "Urutan", "A-Z|Z-A"),
        T("Teks", "unique", "Hapus baris ganda", "Sisakan yang pertama", i => ToolOps.UniqueLines(i.Text)),
        T("Teks", "extract", "Ambil URL / email", "Daftar tautan atau alamat dari teks",
            i => ToolOps.Extract(i.Text, i.Opts[0] == "Email"), "Cari", "URL|Email"),
        T("Teks", "slug", "Slug", "Judul jadi nama-url", i => ToolOps.Slug(i.Text)),
        N("Teks", "lorem", "Lorem ipsum", "Paragraf contoh", i => ToolOps.Lorem(i.Opts[0]), "Paragraf", "3"),

        // ---------- File ----------
        Go("File", "duplicates", "Cari duplikat", "File kembar dalam satu folder", Duplicates),
        new() { Cat = "File", Id = "zip", Name = "Buat ZIP", Hint = "Kemas file atau folder", Filter = Any, Many = true, Folders = true,
            Run = i => Wrote(ToolFiles.Zip(i.Files)) },
        F("File", "unzip", "Ekstrak ZIP", "Ke folder baru di sebelahnya", "ZIP|*.zip", false, i => Wrote(ToolFiles.Unzip(i.Files[0]))),
        F("File", "file-hash", "Hash file", "Cek keaslian unduhan", Any, true,
            i => new ToolResult(ToolFiles.HashFiles(i.Files, i.Opts[0])), "Algoritma", "SHA-256|SHA-1|SHA-512|MD5"),
        F("File", "rename", "Ganti nama massal", "Cari-ganti nama, awalan, nomor {n}", Any, true,
            i => new ToolResult(ToolFiles.Rename(i.Files, i.Opts[0], i.Opts[1], i.Opts[2], i.Opts[3] == "Terapkan")),
            "Cari di nama", "", "Ganti dengan", "", "Awalan", "", "Mode", "Pratinjau|Terapkan"),
        F("File", "file-info", "Info file", "Ukuran dan tanggal", Any, true, i => new ToolResult(ToolFiles.FileInfoText(i.Files))),

        // ---------- Utilitas ----------
        Go("Utilitas", "ocr", "OCR area", "Salin teks dari layar", () => ScreenOcr.PickAndCopy(), closeFirst: true),
        Go("Utilitas", "colorpick", "Pipet warna", "Ambil kode warna dari layar", () => ColorPick.Pick(), closeFirst: true),
        new() { Cat = "Utilitas", Id = "qr", Name = "Buat QR", Hint = "Teks atau tautan jadi gambar PNG", Text = true, Run = i => Qr(i.Text) },
        N("Utilitas", "password", "Kata sandi acak", "5 pilihan, tanpa karakter mirip",
            i => ToolOps.Password(i.Opts[0], i.Opts[1] == "Ya"), "Panjang", "16", "Simbol", "Ya|Tidak"),
        N("Utilitas", "date", "Selisih tanggal", "Hari, minggu, hari kerja; akhir kosong = hari ini",
            i => ToolOps.DateSpan(i.Opts[0], i.Opts[1]), "Tanggal awal", "", "Tanggal akhir", ""),
        T("Utilitas", "calc", "Hitung & konversi", "12*5, 5 km mi, 100 c f",
            i => Calc.Run(i.Text.Trim().TrimStart('='))?.Text ?? throw new FormatException("Contoh: 12*5  ·  5 km mi  ·  100 c f")),

        // ---------- Media (ffmpeg) ----------
        F("Media", "audio-extract", "Ambil audio", "Video ke MP3", Videos, false, i => Wrote(ToolFiles.ExtractAudio(i.Files[0]))),
        F("Media", "video-compress", "Kompres video", "MP4 H.264 dengan ukuran lebih kecil", Videos, false,
            i => Wrote(ToolFiles.CompressVideo(i.Files[0], i.Opts[0])), "Kualitas", "Sedang|Tinggi|Kecil"),
        F("Media", "video-mp4", "Ubah ke MP4", "MKV, MOV, AVI, WebM ke MP4", Videos, false, i => Wrote(ToolFiles.ToMp4(i.Files[0]))),
        F("Media", "video-trim", "Potong video", "Tanpa encode ulang, potongan ikut keyframe", Videos, false,
            i => Wrote(ToolFiles.Trim(i.Files[0], i.Opts[0], i.Opts[1])), "Mulai (0:00)", "", "Selesai", ""),
        F("Media", "video-gif", "Video ke GIF", "10 fps; cocok untuk klip pendek", Videos, false,
            i => Wrote(ToolFiles.ToGif(i.Files[0], i.Opts[0])), "Lebar (px)", "480"),
        F("Media", "audio-convert", "Ubah format audio", "MP3, WAV, M4A, OGG, FLAC", Sounds, false,
            i => Wrote(ToolFiles.ConvertAudio(i.Files[0], i.Opts[0])), "Format hasil", "MP3|WAV|M4A|OGG|FLAC"),
    };
}
