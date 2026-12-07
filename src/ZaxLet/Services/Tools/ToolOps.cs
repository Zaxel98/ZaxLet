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
public static partial class ToolOps
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static Exception Bad(string message) => new FormatException(message);
    static string[] Lines(string s) => (s ?? "").Replace("\r\n", "\n").Split('\n');
    static string Join(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines);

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
        for (int i = 0; i <= days; i++)
            if (a.AddDays(i).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) work++;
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

    public static string PercentCalc(string s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) throw Bad("Contoh: 20% * 150000, 150000 - 20%, 80 -> 100");
        if (s.Contains("->"))
        {
            var p = s.Split("->", StringSplitOptions.TrimEntries);
            if (p.Length == 2)
            {
                double a = Num(p[0]), b = Num(p[1]);
                if (Math.Abs(a) < 1e-12) throw Bad("Nilai awal tidak boleh 0");
                double diff = b - a, pct = diff / a * 100.0;
                return L.F("Selisih: {0} ({1}%)", F(diff), F(pct));
            }
        }
        var m = Regex.Match(s, @"^([\d.,]+)\s*%\s*\*\s*([\d.,]+)$");
        if (m.Success)
        {
            double pct = Num(m.Groups[1].Value), baseV = Num(m.Groups[2].Value);
            return L.F("{0}% dari {1} = {2}", F(pct), F(baseV), F(baseV * pct / 100.0));
        }
        m = Regex.Match(s, @"^([\d.,]+)\s*([+-])\s*([\d.,]+)\s*%$");
        if (m.Success)
        {
            double baseV = Num(m.Groups[1].Value), pct = Num(m.Groups[3].Value);
            double delta = baseV * pct / 100.0;
            double res = m.Groups[2].Value == "+" ? baseV + delta : baseV - delta;
            return L.F("Hasil: {0} (potongan/tambah {1})", F(res), F(delta));
        }
        throw Bad("Format: 20% * 150000, 150000 - 20%, atau 80 -> 100");
    }
}
