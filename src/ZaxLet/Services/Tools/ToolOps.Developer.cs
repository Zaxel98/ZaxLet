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

public static partial class ToolOps
{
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
            try { t = n is > 100_000_000_000L or < -100_000_000_000L ? DateTimeOffset.FromUnixTimeMilliseconds(n) : DateTimeOffset.FromUnixTimeSeconds(n); }
            catch (ArgumentOutOfRangeException) { throw Bad("Waktu di luar jangkauan"); }
        }
        else if (!DateTimeOffset.TryParse(s, Inv, DateTimeStyles.AssumeLocal, out t)) throw Bad("Isi Unix timestamp atau tanggal (2026-12-06 14:30)");
        DateTimeOffset local;
        try { local = t.ToLocalTime(); }
        catch (ArgumentOutOfRangeException) { throw Bad("Waktu di luar jangkauan"); }
        return Join(new[]
        {
            "Unix (s):  " + t.ToUnixTimeSeconds(),
            "Unix (ms): " + t.ToUnixTimeMilliseconds(),
            "Lokal:     " + local.ToString("yyyy-MM-dd HH:mm:ss zzz", Inv),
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

    static double Num(string s) => double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var d) && double.IsFinite(d) ? d : throw Bad("Bukan angka");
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
}
