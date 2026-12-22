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
    public bool Studio;               // PDF Studio: a page of its own inside the Tools window
}

/// <summary>The tools shown in the Tools window, a hand-picked set rather than everything that could exist.</summary>
public static class ToolCatalog
{
    public static readonly (string Name, string Glyph)[] Categories =
    {
        ("Gambar", "\uE91B"), ("PDF", "\uEA90"), ("Data & Dev", "\uE943"),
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

    static void DiskSpace() => DiskAnalyzerWindow.Show();

    static ToolResult Qr(ToolInput i)
    {
        string text = i.Text;
        if (i.Opts.Length > 0 && i.Opts[0] == "WiFi")
        {
            var ssid = (i.Text ?? "").Trim();
            if (ssid.Length == 0) throw new FormatException("Isi nama WiFi (SSID) di kotak teks");
            var pass = i.Opts.Length > 1 ? i.Opts[1] : "";
            var sec = string.IsNullOrEmpty(pass) ? "nopass" : "WPA";
            text = $"WIFI:T:{sec};S:{ssid};P:{pass};;";
        }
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
    public static bool Fits(ToolDef tool, string path) => tool != null && (Directory.Exists(path) ? tool.Folders
        : tool.Filter != null && tool.Filter.Split('|')[1].Split(';').Any(x => x == "*.*" || path.EndsWith(x.TrimStart('*'), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Tools that accept all of these paths, the ones made for the file type first.</summary>
    public static List<ToolDef> For(string[] paths) => All.Where(t => t.Id switch
        {
            "pdf-studio" => paths.All(p => File.Exists(p) && PdfSource.Takes(p)),
            "img-studio" => paths.All(p => File.Exists(p) && Fits(t, p)),
            "media-studio" => paths.Length == 1 && File.Exists(paths[0]) && Fits(t, paths[0]),
            "file-studio" => paths.All(p => Fits(t, p)),
            _ => t.Filter != null && (t.Many || paths.Length == 1) && paths.All(p => Fits(t, p))
        })
        .OrderBy(t => t.Filter?.EndsWith("*.*") == true).ToList();

    public static (ToolDef Tool, string Mode) Resolve(string id)
    {
        if (string.IsNullOrEmpty(id)) return (null, null);
        var direct = All.FirstOrDefault(t => t.Id == id);
        if (direct != null) return (direct, null);
        if (id == "pdf-sign") return (All.FirstOrDefault(t => t.Id == "pdf-studio"), "pdf-sign");
        if (id == "wifi-qr") return (All.FirstOrDefault(t => t.Id == "qr"), null);
        foreach (var (studioId, modes) in StudioModes)
        {
            if (modes.Any(m => m.Id == id))
                return (All.FirstOrDefault(t => t.Id == studioId), id);
        }
        return (null, null);
    }

    public static readonly Dictionary<string, List<ToolDef>> StudioModes = new()
    {
        ["img-studio"] = new()
        {
            new() { Cat = "Gambar", Id = "compress", Name = "Kompres & ubah ukuran", Hint = "Gambar atau PDF ke ukuran file target",
                Filter = "Gambar atau PDF|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.pdf", Launch = Compress },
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
            F("Gambar", "img-redact", "Sensor area", "Pikselkan area sensitif berdasarkan persentase (X, Y, L, T)", Images, true,
                i => Wrote(ToolFiles.Redact(i.Files, ToolOps.Int(i.Opts[0], 0, 99), ToolOps.Int(i.Opts[1], 0, 99), ToolOps.Int(i.Opts[2], 1, 100), ToolOps.Int(i.Opts[3], 1, 100))),
                "X (%)", "10", "Y (%)", "10", "Lebar (%)", "40", "Tinggi (%)", "20"),
            F("Gambar", "img-compare", "Bandingkan 2 gambar", "Tampilkan dua gambar berdampingan + PSNR", Images, true,
                i => ToolFiles.CompareImages(i.Files)),
            F("Gambar", "img-frame", "Sudut bulat & bingkai", "Tambahkan sudut bulat dan bingkai rapi", Images, true,
                i => Wrote(ToolFiles.Frame(i.Files, ToolOps.Int(i.Opts[0], 0, 120), ToolOps.Int(i.Opts[1], 0, 120), i.Opts[2])),
                "Radius", "24", "Padding", "20", "Warna", "#1E222A"),
            F("Gambar", "img-whitebg", "Hapus latar putih", "Jadikan latar putih transparan (untuk tanda tangan)", Images, true,
                i => Wrote(ToolFiles.RemoveWhiteBg(i.Files, ToolOps.Int(i.Opts[0], 150, 254))), "Ambang", "235"),
            F("Gambar", "img-aibg", "Hapus latar AI", "Hapus latar foto otomatis secara offline (perlu add-on)", Images, false,
                i => Wrote(BgRemove.RemoveBackground(i.Files[0]))),
        },
        ["dev-studio"] = new()
        {
            T("Data & Dev", "json", "Format JSON", "Rapikan atau padatkan, sekaligus cek valid",
                i => ToolOps.Json(i.Text, i.Opts[0] == "Padatkan"), "Mode", "Rapikan|Padatkan"),
            T("Data & Dev", "csv-json", "CSV ke JSON", "Baris pertama jadi nama kolom", i => ToolOps.CsvToJson(i.Text)),
            T("Data & Dev", "json-csv", "JSON ke CSV", "Daftar objek jadi tabel", i => ToolOps.JsonToCsv(i.Text)),
            T("Data & Dev", "xml", "Format XML", "Rapikan dan cek valid", i => ToolOps.Xml(i.Text)),
            T("Data & Dev", "yaml-json", "YAML ke JSON", "Ubah konfigurasi YAML menjadi JSON", i => ToolOps.YamlToJson(i.Text)),
            T("Data & Dev", "stats", "Statistik angka", "Rata-rata, median, simpangan baku",
                i => ToolOps.Stats(i.Text, i.Opts[0] == "Koma"), "Tanda desimal", "Titik|Koma"),
            T("Data & Dev", "base64", "Base64", "Encode atau decode teks",
                i => ToolOps.Base64(i.Text, i.Opts[0] == "Decode"), "Mode", "Encode|Decode"),
            T("Data & Dev", "url", "URL encode", "Encode atau decode parameter URL",
                i => ToolOps.Url(i.Text, i.Opts[0] == "Decode"), "Mode", "Encode|Decode"),
            T("Data & Dev", "hash", "Hash teks", "SHA-256, SHA-1, SHA-512, MD5",
                i => ToolOps.Hash(i.Text, i.Opts[0]), "Algoritma", "SHA-256|SHA-1|SHA-512|MD5"),
            N("Data & Dev", "uuid", "UUID", "Buat UUID v4 acak", i => ToolOps.Uuids(i.Opts[0]), "Jumlah", "5"),
            T("Data & Dev", "timestamp", "Timestamp", "Unix ke tanggal dan sebaliknya; kosong = sekarang", i => ToolOps.Timestamp(i.Text)),
            T("Data & Dev", "jwt", "Baca JWT", "Isi header dan payload", i => ToolOps.Jwt(i.Text)),
            T("Data & Dev", "regex", "Uji regex", "Daftar kecocokan dan grup", i => ToolOps.RegexTest(i.Text, i.Opts[0]), "Pola", ""),
            T("Data & Dev", "base-number", "Basis angka", "Desimal, hex, biner, oktal",
                i => ToolOps.NumberBase(i.Text, i.Opts[0]), "Basis asal", "DEC|HEX|BIN|OCT"),
            T("Data & Dev", "px-rem", "px ↔ rem", "Konversi ukuran CSS", i => ToolOps.PxRem(i.Text, i.Opts[0]), "Font dasar (px)", "16"),
            T("Data & Dev", "color", "Warna & kontras", "HEX ke RGB/HSL, rasio WCAG",
                i => ToolOps.Color(i.Text, i.Opts[0]), "Bandingkan dengan (HEX)", "#000000"),
        },
        ["text-studio"] = new()
        {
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
        },
        ["file-studio"] = new()
        {
            new() { Cat = "File", Id = "zip", Name = "Buat ZIP", Hint = "Kemas file atau folder", Filter = Any, Many = true, Folders = true,
                Run = i => Wrote(ToolFiles.Zip(i.Files)) },
            F("File", "unzip", "Ekstrak ZIP", "Ke folder baru di sebelahnya", "ZIP|*.zip", false, i => Wrote(ToolFiles.Unzip(i.Files[0]))),
            F("File", "file-hash", "Hash file", "Cek keaslian unduhan", Any, true,
                i => new ToolResult(ToolFiles.HashFiles(i.Files, i.Opts[0])), "Algoritma", "SHA-256|SHA-1|SHA-512|MD5"),
            F("File", "rename", "Ganti nama massal", "Cari-ganti nama, awalan, nomor {n}", Any, true,
                i => new ToolResult(ToolFiles.Rename(i.Files, i.Opts[0], i.Opts[1], i.Opts[2], i.Opts[3] == "Terapkan")),
                "Cari di nama", "", "Ganti dengan", "", "Awalan", "", "Mode", "Pratinjau|Terapkan"),
            F("File", "file-info", "Info file", "Ukuran dan tanggal", Any, true, i => new ToolResult(ToolFiles.FileInfoText(i.Files))),
            new() { Cat = "File", Id = "duplicates", Name = "Cari duplikat", Hint = "File kembar dalam satu folder", Folders = true, Launch = Duplicates },
            Go("File", "disk-analyzer", "Analisis ruang disk", "Lihat folder dan file terbesar untuk dibersihkan", DiskSpace),
            Go("File", "port-lock", "Port & kunci file", "Cek proses pengunci file atau port TCP aktif", () => PortLockWindow.Show()),
        },
        ["media-studio"] = new()
        {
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
        },
    };

    public static readonly List<ToolDef> All = new()
    {
        new() { Cat = "Gambar", Id = "img-studio", Name = "Studio Gambar", Hint = "Ubah format, potong, putar, gabung, watermark, sensor, bingkai, kompres", Filter = Images, Many = true, Studio = true },
        new() { Cat = "PDF", Id = "pdf-studio", Name = "Studio PDF", Hint = "Susun, potong, putar, gabung, pisah, kompres, nomor, watermark, tanda tangan, sandi", Studio = true },
        new() { Cat = "Data & Dev", Id = "dev-studio", Name = "Studio Data & Dev", Hint = "JSON, CSV, XML, YAML, statistik, Base64, URL, hash, UUID, JWT, regex, warna", Studio = true },
        new() { Cat = "Teks", Id = "text-studio", Name = "Studio Teks", Hint = "Hitung kata, ubah huruf, cari-ganti, bandingkan, rapikan, urutkan, slug", Studio = true },
        new() { Cat = "File", Id = "file-studio", Name = "Studio File", Hint = "ZIP, ekstrak, hash file, ganti nama massal, info file, duplikat", Filter = Any, Many = true, Folders = true, Studio = true },
        Go("Utilitas", "ocr", "OCR area", "Salin teks dari layar", () => ScreenOcr.PickAndCopy(), closeFirst: true),
        Go("Utilitas", "colorpick", "Pipet warna", "Ambil kode warna dari layar", () => ColorPick.Pick(), closeFirst: true),
        new() { Cat = "Utilitas", Id = "qr", Name = "Buat QR", Hint = "Teks, tautan, atau WiFi jadi gambar PNG", Text = true, Opts = O("Mode", "Teks|WiFi", "Sandi WiFi", ""), Run = Qr },
        N("Utilitas", "password", "Kata sandi acak", "5 pilihan, tanpa karakter mirip",
            i => ToolOps.Password(i.Opts[0], i.Opts[1] == "Ya"), "Panjang", "16", "Simbol", "Ya|Tidak"),
        N("Utilitas", "date", "Selisih tanggal", "Hari, minggu, hari kerja; akhir kosong = hari ini",
            i => ToolOps.DateSpan(i.Opts[0], i.Opts[1]), "Tanggal awal", "", "Tanggal akhir", ""),
        T("Utilitas", "calc", "Hitung & konversi", "12*5, 5 km mi, 100 c f",
            i => Calc.Run(i.Text.Trim().TrimStart('='))?.Text ?? throw new FormatException("Contoh: 12*5  ·  5 km mi  ·  100 c f")),
        T("Utilitas", "percent-calc", "Kalkulator persen", "Hitung persen, diskon, dan selisih perubahan",
            i => ToolOps.PercentCalc(i.Text)),
        new() { Cat = "Media", Id = "media-studio", Name = "Studio Media", Hint = "Ambil audio, kompres video, MP4, potong, GIF, ubah audio (ffmpeg)", Filter = "Media|" + Videos.Split('|')[1] + ";" + Sounds.Split('|')[1], Studio = true },
    };
}
