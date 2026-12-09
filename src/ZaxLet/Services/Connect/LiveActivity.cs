using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ZaxLet;

/// <summary>Receives local Live Activity status updates (127.0.0.1 POST/DELETE /live) and displays the latest active item as a compact chip on the idle pill.</summary>
public static class LiveActivity
{
    public sealed record Entry(string Id, string Title, string Text, int Pct, DateTime ExpiresAt);

    static readonly Dictionary<string, Entry> Items = new();
    static readonly object _lk = new();
    public static event Action Changed;

    public static void Update(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return;
        var id = r.TryGetProperty("id", out var ie) && ie.ValueKind == JsonValueKind.String ? ie.GetString()?.Trim() : "default";
        if (string.IsNullOrEmpty(id)) id = "default";
        bool done = r.TryGetProperty("done", out var de) && de.ValueKind == JsonValueKind.True;
        lock (_lk)
        {
            if (done) Items.Remove(id);
            else
            {
                var title = r.TryGetProperty("title", out var te) && te.ValueKind == JsonValueKind.String ? te.GetString()?.Trim() ?? "" : "";
                var text = r.TryGetProperty("text", out var xe) && xe.ValueKind == JsonValueKind.String ? xe.GetString()?.Trim() ?? "" : "";
                int pct = r.TryGetProperty("pct", out var pe) && pe.ValueKind == JsonValueKind.Number ? Math.Clamp(pe.GetInt32(), -1, 100) : -1;
                int ttl = r.TryGetProperty("ttl", out var le) && le.ValueKind == JsonValueKind.Number ? Math.Clamp(le.GetInt32(), 5, 3600) : 120;
                if (Items.Count > 16) Items.Clear();
                Items[id] = new Entry(id, title, text, pct, DateTime.UtcNow.AddSeconds(ttl));
            }
        }
        Changed?.Invoke();
    }

    public static void Clear(string id = null)
    {
        bool changed;
        lock (_lk)
        {
            if (string.IsNullOrWhiteSpace(id)) { changed = Items.Count > 0; Items.Clear(); }
            else changed = Items.Remove(id.Trim());
        }
        if (changed) Changed?.Invoke();
    }

    public static Entry Current()
    {
        var now = DateTime.UtcNow;
        lock (_lk)
        {
            foreach (var k in Items.Where(kv => kv.Value.ExpiresAt <= now).Select(kv => kv.Key).ToList()) Items.Remove(k);
            return Items.Values.OrderByDescending(e => e.ExpiresAt).FirstOrDefault();
        }
    }

    public static string Format(Entry e)
    {
        if (e == null) return "";
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(e.Title)) parts.Add(e.Title);
        if (!string.IsNullOrWhiteSpace(e.Text)) parts.Add(e.Text);
        if (e.Pct >= 0) parts.Add(e.Pct + "%");
        return string.Join(" · ", parts);
    }

    public static string Badge(Entry e)
    {
        if (e == null) return "";
        if (e.Pct >= 0) return e.Pct + "%";
        var s = !string.IsNullOrWhiteSpace(e.Title) ? e.Title : e.Text;
        if (string.IsNullOrWhiteSpace(s)) return "Live";
        return s.Length <= 12 ? s : s[..11] + "…";
    }
}
