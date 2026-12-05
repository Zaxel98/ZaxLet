using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ZaxLet;

/// <summary>Text, developer and data operations for the Tools window. Pure (no WPF), so it is testable. Error messages are Indonesian keys for <see cref="L"/>.</summary>
public static class ToolOps
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static Exception Bad(string message) => new FormatException(message);
    static string[] Lines(string s) => (s ?? "").Replace("\r\n", "\n").Split('\n');
    static string Join(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines);

    // ---------- text ----------

    public static string Count(string s)
    {
        s ??= "";
        int words = Regex.Matches(s, @"[\p{L}\p{N}]+(['’\-][\p{L}\p{N}]+)*").Count;
        int sentences = Regex.Split(s, @"(?<=[.!?])\s+").Count(x => x.Any(char.IsLetterOrDigit));
        int paragraphs = Regex.Split(s.Replace("\r\n", "\n"), @"\n\s*\n").Count(x => x.Trim().Length > 0);
        int chars = s.Count(c => c is not ('\r' or '\n'));
        return Join(new[]
        {
            L.F("Kata: {0}", words),
            L.F("Karakter: {0}", chars),
            L.F("Karakter tanpa spasi: {0}", s.Count(c => !char.IsWhiteSpace(c))),
            L.F("Kalimat: {0}", sentences),
            L.F("Paragraf: {0}", paragraphs),
            L.F("Baris: {0}", s.Length == 0 ? 0 : Lines(s).Length),
            L.F("Waktu baca: {0} menit", (int)Math.Ceiling(words / 200.0)),
        });
    }

    static IEnumerable<string> Words(string line) =>
        Regex.Matches(line, @"\p{Lu}+(?!\p{Ll})|\p{Lu}?\p{Ll}+|\p{N}+|\p{Lo}+").Select(m => m.Value.ToLower(Inv));

    static string Cap(string w) => w.Length == 0 ? w : char.ToUpper(w[0], Inv) + w[1..];

    public static string ChangeCase(string s, string mode) => mode switch
    {
        "UPPER" => (s ?? "").ToUpper(Inv),
        "lower" => (s ?? "").ToLower(Inv),
        "Title" => Regex.Replace((s ?? "").ToLower(Inv), @"(?<![\p{L}'’])\p{L}", m => m.Value.ToUpper(Inv)),
        "Sentence" => Regex.Replace((s ?? "").ToLower(Inv), @"(^|[.!?]\s+|\n)(\p{L})", m => m.Groups[1].Value + m.Groups[2].Value.ToUpper(Inv)),
        "camel" => Join(Lines(s).Select(l => string.Concat(Words(l).Select((w, i) => i == 0 ? w : Cap(w))))),
        "Pascal" => Join(Lines(s).Select(l => string.Concat(Words(l).Select(Cap)))),
        "snake" => Join(Lines(s).Select(l => string.Join("_", Words(l)))),
        "kebab" => Join(Lines(s).Select(l => string.Join("-", Words(l)))),
        _ => s
    };

    public static string Replace(string s, string find, string with, bool regex)
    {
        if (string.IsNullOrEmpty(find)) throw Bad("Isi teks yang dicari");
        if (!regex) return (s ?? "").Replace(find, with ?? "");
        try { return Regex.Replace(s ?? "", find, with ?? "", RegexOptions.None, TimeSpan.FromSeconds(2)); }
        catch (ArgumentException) { throw Bad("Pola regex tidak valid"); }
    }

    public static string SortLines(string s, bool descending)
    {
        var sorted = Lines(s).OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
        return Join(descending ? sorted.Reverse() : sorted);
    }

    public static string UniqueLines(string s) => Join(Lines(s).Distinct());

    public static string Extract(string s, bool email)
    {
        var pattern = email ? @"[\w.+\-]+@[\w\-]+(\.[\w\-]+)+" : @"https?://[^\s""'<>\)\]]+";
        var found = Regex.Matches(s ?? "", pattern).Select(m => m.Value.TrimEnd('.', ',', ';')).Distinct().ToList();
        return found.Count == 0 ? L.T("Tidak ada yang ditemukan") : Join(found);
    }

    public static string Slug(string s)
    {
        var plain = new string((s ?? "").Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return Regex.Replace(plain.ToLower(Inv), @"[^a-z0-9]+", "-").Trim('-');
    }

    /// <summary>Line diff (longest common subsequence): "- " only in the first text, "+ " only in the second.</summary>
    public static string Diff(string a, string b)
    {
        var x = Lines(a);
        var y = Lines(b);
        if ((long)x.Length * y.Length > 4_000_000) throw Bad("Teks terlalu panjang untuk dibandingkan");
        var len = new int[x.Length + 1, y.Length + 1];
        for (int i = x.Length - 1; i >= 0; i--)
            for (int j = y.Length - 1; j >= 0; j--)
                len[i, j] = x[i] == y[j] ? len[i + 1, j + 1] + 1 : Math.Max(len[i + 1, j], len[i, j + 1]);
        var o = new List<string>();
        int p = 0, q = 0;
        while (p < x.Length && q < y.Length)
        {
            if (x[p] == y[q]) { o.Add("  " + x[p]); p++; q++; }
            else if (len[p + 1, q] >= len[p, q + 1]) o.Add("- " + x[p++]);
            else o.Add("+ " + y[q++]);
        }
        while (p < x.Length) o.Add("- " + x[p++]);
        while (q < y.Length) o.Add("+ " + y[q++]);
        return Join(o);
    }

    public static string Lorem(string count)
    {
        const string P = "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.";
        return string.Join(Environment.NewLine + Environment.NewLine, Enumerable.Repeat(P, Int(count, 1, 100)));
    }

    // ---------- developer ----------

    public static int Int(string s, int min, int max)
    {
        if (!int.TryParse((s ?? "").Trim(), out var n) || n < min || n > max) throw new FormatException(L.F("Isi angka {0} sampai {1}", min, max));
        return n;
    }

    public static string Base64(string s, bool decode)
    {
        if (!decode) return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
        try { return Encoding.UTF8.GetString(FromBase64Url(s)); }
        catch (FormatException) { throw Bad("Bukan Base64 yang valid"); }
    }

    static byte[] FromBase64Url(string s)
    {
        var t = Regex.Replace(s ?? "", @"\s", "").Replace('-', '+').Replace('_', '/').TrimEnd('=');
        return Convert.FromBase64String(t.PadRight((t.Length + 3) / 4 * 4, '='));
    }

    public static string Url(string s, bool decode) => decode ? Uri.UnescapeDataString((s ?? "").Replace('+', ' ')) : Uri.EscapeDataString(s ?? "");

    public static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    public static HashAlgorithm Hasher(string name) => name switch
    {
        "MD5" => MD5.Create(),
        "SHA-1" => SHA1.Create(),
        "SHA-512" => SHA512.Create(),
        _ => SHA256.Create()
    };

    public static string Hash(string s, string name)
    {
        using var h = Hasher(name);
        return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s ?? "")));
    }

    public static string Uuids(string count) => Join(Enumerable.Range(0, Int(count, 1, 500)).Select(_ => Guid.NewGuid().ToString()));

    public static string Timestamp(string s)
    {
        s = (s ?? "").Trim();
        DateTimeOffset t;
        if (s.Length == 0) t = DateTimeOffset.Now;
        else if (long.TryParse(s, out var n))
        {
            try { t = Math.Abs(n) > 100_000_000_000L ? DateTimeOffset.FromUnixTimeMilliseconds(n) : DateTimeOffset.FromUnixTimeSeconds(n); }
            catch (ArgumentOutOfRangeException) { throw Bad("Waktu di luar jangkauan"); }
        }
        else if (!DateTimeOffset.TryParse(s, Inv, DateTimeStyles.AssumeLocal, out t)) throw Bad("Isi Unix timestamp atau tanggal (2026-12-06 14:30)");
        return Join(new[]
        {
            "Unix (s):  " + t.ToUnixTimeSeconds(),
            "Unix (ms): " + t.ToUnixTimeMilliseconds(),
            "Lokal:     " + t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", Inv),
            "UTC:       " + t.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", Inv) + "Z",
        });
    }

    public static string Jwt(string token)
    {
        var parts = (token ?? "").Trim().Split('.');
        if (parts.Length < 2) throw Bad("Bukan JWT yang valid");
        try
        {
            return Join(new[]
            {
                "Header:", Json(Encoding.UTF8.GetString(FromBase64Url(parts[0])), false), "",
                "Payload:", Json(Encoding.UTF8.GetString(FromBase64Url(parts[1])), false), "",
                L.T("Tanda tangan tidak diverifikasi.")
            });
        }
        catch (FormatException) { throw Bad("Bukan JWT yang valid"); }
    }

    public static string RegexTest(string text, string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) throw Bad("Isi pola regex");
        try
        {
            var m = Regex.Matches(text ?? "", pattern, RegexOptions.Multiline, TimeSpan.FromSeconds(2));
            var o = new List<string> { L.F("{0} cocok", m.Count) };
            foreach (Match x in m.Take(200))
            {
                o.Add($"[{x.Index}] {x.Value}");
                for (int g = 1; g < x.Groups.Count; g++) o.Add($"    ${g} = {x.Groups[g].Value}");
            }
            return Join(o);
        }
        catch (ArgumentException) { throw Bad("Pola regex tidak valid"); }
        catch (RegexMatchTimeoutException) { throw Bad("Pola terlalu berat untuk teks ini"); }
    }

    public static string NumberBase(string value, string from)
    {
        int radix = from switch { "BIN" => 2, "OCT" => 8, "HEX" => 16, _ => 10 };
        var v = (value ?? "").Trim().Replace("_", "").Replace(" ", "");
        long n;
        try { n = Convert.ToInt64(v, radix); }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException) { throw Bad("Angka tidak valid untuk basis itu"); }
        return Join(new[] { "DEC: " + n.ToString(Inv), "HEX: " + Convert.ToString(n, 16).ToUpperInvariant(), "BIN: " + Convert.ToString(n, 2), "OCT: " + Convert.ToString(n, 8) });
    }

    public static string PxRem(string value, string rootPx)
    {
        double root = Num(rootPx);
        if (root <= 0) throw Bad("Ukuran font dasar harus lebih dari 0");
        double v = Num((value ?? "").Replace("px", "").Replace("rem", ""));
        return Join(new[] { $"{F(v)}px = {F(v / root)}rem", $"{F(v)}rem = {F(v * root)}px" });
    }

    static double Num(string s) => double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var d) ? d : throw Bad("Bukan angka");
    static string F(double d) => d.ToString("0.####", Inv);

    static (int R, int G, int B) Rgb(string hex)
    {
        var h = (hex ?? "").Trim().TrimStart('#');
        if (h.Length == 3) h = string.Concat(h.Select(c => new string(c, 2)));
        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, Inv, out var n)) throw Bad("Warna harus berbentuk #RRGGBB");
        return (n >> 16, (n >> 8) & 255, n & 255);
    }

    static double Luminance((int R, int G, int B) c)
    {
        static double Ch(int v) { var s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }

    public static string Color(string hex, string against)
    {
        var c = Rgb(hex);
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, d = max - min, s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d + 6) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        var o = new List<string>
        {
            $"HEX: #{c.R:X2}{c.G:X2}{c.B:X2}",
            $"RGB: rgb({c.R}, {c.G}, {c.B})",
            $"HSL: hsl({h.ToString("0", Inv)}, {(s * 100).ToString("0", Inv)}%, {(l * 100).ToString("0", Inv)}%)"
        };
        if (!string.IsNullOrWhiteSpace(against))
        {
            double a = Luminance(c), z = Luminance(Rgb(against)), ratio = (Math.Max(a, z) + 0.05) / (Math.Min(a, z) + 0.05);
            o.Add("");
            o.Add(L.F("Kontras: {0}:1", ratio.ToString("0.00", Inv)));
            o.Add(L.F("Teks biasa: {0}", ratio >= 7 ? "AAA" : ratio >= 4.5 ? "AA" : L.T("kurang")));
            o.Add(L.F("Teks besar: {0}", ratio >= 4.5 ? "AAA" : ratio >= 3 ? "AA" : L.T("kurang")));
        }
        return Join(o);
    }

    // ---------- data ----------

    static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    static JsonDocument Parse(string s)
    {
        try { return JsonDocument.Parse(s ?? "", Lenient); }
        catch (JsonException ex) { throw new FormatException(L.F("JSON tidak valid di baris {0}", (ex.LineNumber ?? 0) + 1)); }
    }

    static string Write(Action<Utf8JsonWriter> body, bool compact)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = !compact, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            body(w);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string Json(string s, bool compact)
    {
        using var doc = Parse(s);
        return Write(doc.RootElement.WriteTo, compact);
    }

    /// <summary>RFC 4180 style rows; the delimiter is whichever of comma, semicolon or tab occurs most in the first line.</summary>
    public static List<List<string>> CsvRows(string s)
    {
        s = (s ?? "").Replace("\r\n", "\n").TrimEnd('\n');
        var first = s.Split('\n')[0];
        char sep = new[] { ',', ';', '\t' }.OrderByDescending(c => first.Count(x => x == c)).First();
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < s.Length && s[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>(); }
            else cell.Append(c);
        }
        row.Add(cell.ToString());
        rows.Add(row);
        return rows;
    }

    public static string CsvToJson(string s)
    {
        var rows = CsvRows(s);
        if (rows.Count < 2) throw Bad("CSV butuh baris judul dan minimal satu baris data");
        var head = rows[0];
        return Write(w =>
        {
            w.WriteStartArray();
            foreach (var r in rows.Skip(1))
            {
                w.WriteStartObject();
                for (int i = 0; i < head.Count; i++) w.WriteString(head[i], i < r.Count ? r[i] : "");
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }, false);
    }

    public static string JsonToCsv(string s)
    {
        using var doc = Parse(s);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.Object))
            throw Bad("JSON harus berupa daftar objek: [ { ... }, { ... } ]");
        var items = doc.RootElement.EnumerateArray().ToList();
        var keys = items.SelectMany(e => e.EnumerateObject().Select(p => p.Name)).Distinct().ToList();
        if (keys.Count == 0) throw Bad("Tidak ada kolom di JSON ini");
        static string Q(string v) => v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0 ? v : "\"" + v.Replace("\"", "\"\"") + "\"";
        var o = new List<string> { string.Join(",", keys.Select(Q)) };
        foreach (var e in items)
            o.Add(string.Join(",", keys.Select(k => Q(!e.TryGetProperty(k, out var v) || v.ValueKind == JsonValueKind.Null ? ""
                : v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()))));
        return Join(o);
    }

    public static string Xml(string s)
    {
        try
        {
            var doc = XDocument.Parse(s ?? "");
            return (doc.Declaration == null ? "" : doc.Declaration + Environment.NewLine) + doc;
        }
        catch (System.Xml.XmlException ex) { throw new FormatException(L.F("XML tidak valid di baris {0}", ex.LineNumber)); }
    }

    public static string Stats(string s, bool decimalComma)
    {
        var split = decimalComma ? new[] { ' ', '\n', '\r', '\t', ';' } : new[] { ' ', '\n', '\r', '\t', ';', ',' };
        var n = (s ?? "").Split(split, StringSplitOptions.RemoveEmptyEntries).Select(Num).OrderBy(x => x).ToList();
        if (n.Count == 0) throw Bad("Isi deretan angka");
        double sum = n.Sum(), mean = sum / n.Count;
        double median = n.Count % 2 == 1 ? n[n.Count / 2] : (n[n.Count / 2 - 1] + n[n.Count / 2]) / 2;
        double sq = n.Sum(x => (x - mean) * (x - mean));
        return Join(new[]
        {
            "n: " + n.Count,
            L.F("Jumlah: {0}", F(sum)),
            L.F("Rata-rata: {0}", F(mean)),
            L.F("Median: {0}", F(median)),
            L.F("Min: {0}", F(n[0])),
            L.F("Maks: {0}", F(n[^1])),
            L.F("Simpangan baku sampel: {0}", n.Count > 1 ? F(Math.Sqrt(sq / (n.Count - 1))) : "-"),
        });
    }

    // ---------- utilities ----------

    public static string Password(string length, bool symbols)
    {
        // no look-alikes (0 O 1 l I), so a password can be retyped by hand
        var set = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789" + (symbols ? "!@#$%^&*-_=+?" : "");
        return Join(Enumerable.Range(0, 5).Select(_ => string.Concat(Enumerable.Range(0, Int(length, 6, 128)).Select(_ => set[RandomNumberGenerator.GetInt32(set.Length)]))).ToList());
    }

    static DateTime Date(string s) =>
        DateTime.TryParseExact((s ?? "").Trim(), new[] { "yyyy-M-d", "d/M/yyyy", "d-M-yyyy" }, Inv, DateTimeStyles.None, out var d) ? d : throw Bad("Tanggal ditulis 2026-12-06 atau 6/12/2026");

    public static string DateSpan(string from, string to)
    {
        var a = Date(from);
        var b = string.IsNullOrWhiteSpace(to) ? DateTime.Today : Date(to);
        if (b < a) (a, b) = (b, a);
        int days = (b - a).Days, work = 0;
        if (days > 40_000) throw Bad("Rentang terlalu panjang");
        for (var d = a; d <= b; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) work++;
        return Join(new[]
        {
            L.F("Selisih: {0} hari", days),
            L.F("Atau: {0} minggu {1} hari", days / 7, days % 7),
            L.F("Hari kerja Senin-Jumat (termasuk kedua tanggal): {0}", work),
            L.T("Libur nasional tidak dihitung."),
        });
    }

    /// <summary>"1,3-5" -> 1,3,4,5 in the order written (so it also reorders). Pages are 1-based and must be inside the document.</summary>
    public static List<int> Pages(string spec, int total)
    {
        var o = new List<int>();
        foreach (var part in (spec ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var r = part.Split('-', StringSplitOptions.TrimEntries);
            if (r.Length > 2 || !int.TryParse(r[0], out var a) || !int.TryParse(r[^1], out var b) || a < 1 || b < 1 || a > total || b > total)
                throw new FormatException(L.F("Halaman ditulis seperti 1,3-5 (dokumen punya {0} halaman)", total));
            for (int i = a; ; i += a <= b ? 1 : -1)
            {
                o.Add(i);
                if (i == b) break;
            }
        }
        if (o.Count == 0) throw new FormatException(L.F("Halaman ditulis seperti 1,3-5 (dokumen punya {0} halaman)", total));
        return o;
    }
}
