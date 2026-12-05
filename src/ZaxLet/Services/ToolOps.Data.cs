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
}
