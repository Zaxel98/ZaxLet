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
    // ---------- text ----------

    static int TextElements(string s, bool skipWhitespace)
    {
        int n = 0;
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext())
        {
            var t = e.GetTextElement();
            if (t[0] is '\r' or '\n') continue;
            if (skipWhitespace && string.IsNullOrWhiteSpace(t)) continue;
            n++;
        }
        return n;
    }

    public static string Count(string s)
    {
        s ??= "";
        int words = Regex.Matches(s, @"[\p{L}\p{N}][\p{L}\p{M}\p{N}]*(['’\-][\p{L}\p{N}][\p{L}\p{M}\p{N}]*)*").Count;
        int sentences = Regex.Split(s, @"(?<=[.!?])\s+").Count(x => x.Any(char.IsLetterOrDigit));
        int paragraphs = Regex.Split(s.Replace("\r\n", "\n"), @"\n\s*\n").Count(x => x.Trim().Length > 0);
        return Join(new[]
        {
            L.F("Kata: {0}", words),
            L.F("Karakter: {0}", TextElements(s, false)),
            L.F("Karakter tanpa spasi: {0}", TextElements(s, true)),
            L.F("Kalimat: {0}", sentences),
            L.F("Paragraf: {0}", paragraphs),
            L.F("Baris: {0}", s.Length == 0 ? 0 : Lines(s).Length),
            L.F("Waktu baca: {0} menit", (int)Math.Ceiling(words / 200.0)),
        });
    }

    static IEnumerable<string> Words(string line) =>
        Regex.Matches(line, @"(?:\p{Lu}\p{M}*)+(?![\p{Ll}\p{M}])|(?:\p{Lu}\p{M}*)?(?:\p{Ll}\p{M}*)+|\p{N}+|(?:\p{Lo}\p{M}*)+").Select(m => m.Value.ToLower(Inv));

    static string Cap(string w) => w.Length == 0 ? w : char.ToUpper(w[0], Inv) + w[1..];

    public static string ChangeCase(string s, string mode) => mode switch
    {
        "UPPER" => (s ?? "").ToUpper(Inv),
        "lower" => (s ?? "").ToLower(Inv),
        "Title" => Regex.Replace((s ?? "").ToLower(Inv), @"(?<![\p{L}\p{M}'’])\p{L}", m => m.Value.ToUpper(Inv)),
        "Sentence" => Regex.Replace((s ?? "").ToLower(Inv), @"((?:^|[.!?]\s+|\n)[\s""'“‘(\[]*)(\p{L})", m => m.Groups[1].Value + m.Groups[2].Value.ToUpper(Inv)),
        "camel" => Join(Lines(s).Select(l => string.Concat(Words(l).Select((w, i) => i == 0 ? w : Cap(w))))),
        "Pascal" => Join(Lines(s).Select(l => string.Concat(Words(l).Select(Cap)))),
        "snake" => Join(Lines(s).Select(l => string.Join("_", Words(l)))),
        "kebab" => Join(Lines(s).Select(l => string.Join("-", Words(l)))),
        _ => s ?? ""
    };

    public static string Replace(string s, string find, string with, bool regex)
    {
        if (string.IsNullOrEmpty(find)) throw Bad("Isi teks yang dicari");
        if (!regex) return (s ?? "").Replace(find, with ?? "");
        try { return Regex.Replace(s ?? "", find, with ?? "", RegexOptions.None, TimeSpan.FromSeconds(2)); }
        catch (RegexMatchTimeoutException) { throw Bad("Pola regex terlalu lama dijalankan"); }
        catch (ArgumentException) { throw Bad("Pola regex tidak valid"); }
    }

    public static string SortLines(string s, bool descending)
    {
        var lines = Lines(s);
        bool trailing = (s ?? "").EndsWith('\n') && lines.Length > 1 && lines[^1].Length == 0;
        var items = trailing ? lines[..^1] : lines;
        var sorted = descending
            ? items.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase)
            : items.OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
        return Join(sorted) + (trailing ? Environment.NewLine : "");
    }

    public static string UniqueLines(string s) => Join(Lines(s).Distinct());

    public static string Extract(string s, bool email)
    {
        var pattern = email ? @"[\w.+\-]+@[\w\-]+(\.[\w\-]+)+" : @"https?://[^\s""'<>\)\]]+";
        var found = Regex.Matches(s ?? "", pattern).Select(m => m.Value.TrimEnd('.', ',', ';', ':', '!', '?')).Distinct().ToList();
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
}
