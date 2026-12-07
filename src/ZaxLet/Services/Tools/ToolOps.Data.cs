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

    static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 512 };

    static JsonDocument Parse(string s)
    {
        try { return JsonDocument.Parse((s ?? "").TrimStart('\uFEFF'), Lenient); }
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
        s = (s ?? "").TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
        int cComma = 0, cSemi = 0, cTab = 0;
        bool inQ = false;
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (inQ)
            {
                if (ch == '"')
                {
                    if (i + 1 < s.Length && s[i + 1] == '"') i++;
                    else inQ = false;
                }
            }
            else if (ch == '"') inQ = true;
            else if (ch == '\n') break;
            else if (ch == ',') cComma++;
            else if (ch == ';') cSemi++;
            else if (ch == '\t') cTab++;
        }
        char sep = cSemi > cComma && cSemi >= cTab ? ';' : cTab > cComma && cTab > cSemi ? '\t' : ',';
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
        if (head.All(string.IsNullOrWhiteSpace)) throw Bad("Baris judul CSV tidak boleh kosong");
        var used = new HashSet<string>(StringComparer.Ordinal);
        var headers = new string[head.Count];
        for (int i = 0; i < head.Count; i++)
        {
            var baseName = string.IsNullOrWhiteSpace(head[i]) ? $"kolom_{i + 1}" : head[i];
            var name = baseName;
            for (int n = 2; !used.Add(name); n++) name = $"{baseName}_{n}";
            headers[i] = name;
        }
        return Write(w =>
        {
            w.WriteStartArray();
            foreach (var r in rows.Skip(1))
            {
                w.WriteStartObject();
                for (int i = 0; i < headers.Length; i++) w.WriteString(headers[i], i < r.Count ? r[i] : "");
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
                : v.ValueKind == JsonValueKind.String ? v.GetString() ?? ""
                : v.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? Write(v.WriteTo, true)
                : v.GetRawText()))));
        return Join(o);
    }

    public static string Xml(string s)
    {
        try
        {
            var doc = XDocument.Parse((s ?? "").TrimStart('\uFEFF'));
            return (doc.Declaration == null ? "" : doc.Declaration + Environment.NewLine) + doc;
        }
        catch (System.Xml.XmlException ex) { throw new FormatException(L.F("XML tidak valid di baris {0}", ex.LineNumber)); }
    }

    static readonly Regex ThousandsDot = new(@"^-?\d{1,3}(\.\d{3})+(,\d+)?$", RegexOptions.Compiled);

    static double ParseStatNum(string s, bool decimalComma)
    {
        s = (s ?? "").Trim();
        if (decimalComma && ThousandsDot.IsMatch(s)) s = s.Replace(".", "");
        double d = Num(s);
        if (!double.IsFinite(d)) throw Bad("Bukan angka");
        return d;
    }

    public static string Stats(string s, bool decimalComma)
    {
        // with a decimal point, a comma always separates numbers: "100,200,300" is three values
        var split = decimalComma ? new[] { ' ', '\n', '\r', '\t', ';' } : new[] { ' ', '\n', '\r', '\t', ';', ',' };
        var n = (s ?? "").Split(split, StringSplitOptions.RemoveEmptyEntries).Select(t => ParseStatNum(t, decimalComma)).OrderBy(x => x).ToList();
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

    public static string YamlToJson(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) throw Bad("Isi YAML terlebih dahulu");
        var lines = s.Replace("\r\n", "\n").Split('\n');
        int i = 0;
        object val = ParseYamlBlock(lines, ref i, 0);
        if (val == null) throw Bad("YAML kosong atau tidak terbaca");
        return JsonSerializer.Serialize(val, new JsonSerializerOptions { WriteIndented = true });
    }

    static object ParseYamlBlock(string[] lines, ref int i, int minIndent)
    {
        Dictionary<string, object> map = null;
        List<object> list = null;
        while (i < lines.Length)
        {
            var raw = lines[i];
            var trim = raw.Trim();
            if (trim.Length == 0 || trim.StartsWith('#')) { i++; continue; }
            int indent = 0;
            while (indent < raw.Length && raw[indent] == ' ') indent++;
            if (indent < minIndent) break;

            if (trim.StartsWith("- ") || trim == "-")
            {
                list ??= new List<object>();
                var rest = trim.Length > 2 ? trim[2..].Trim() : "";
                i++;
                if (rest.Length == 0) list.Add(ParseYamlBlock(lines, ref i, indent + 2));
                else list.Add(ParseYamlScalar(rest));
                continue;
            }
            int colon = trim.IndexOf(':');
            if (colon <= 0) { i++; continue; }
            map ??= new Dictionary<string, object>();
            var key = trim[..colon].Trim().Trim('"', '\'');
            var after = trim[(colon + 1)..].Trim();
            i++;
            if (after.Length == 0) map[key] = ParseYamlBlock(lines, ref i, indent + 1);
            else map[key] = ParseYamlScalar(after);
        }
        return (object)list ?? map;
    }

    static object ParseYamlScalar(string v)
    {
        if (v is "null" or "~") return null;
        if (v == "true") return true;
        if (v == "false") return false;
        if ((v.StartsWith('"') && v.EndsWith('"') && v.Length >= 2) || (v.StartsWith('\'') && v.EndsWith('\'') && v.Length >= 2))
            return v[1..^1];
        if (long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return l;
        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        return v;
    }
}
