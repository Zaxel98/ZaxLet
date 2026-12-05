using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZaxLet;

public sealed record WorkerInfo(
    string Name,
    string Repo,
    string State,
    string Phase,
    string Model,
    int TimeoutMin,
    DateTimeOffset Started,
    DateTimeOffset Updated,
    int Pid,
    string[] Detail,
    string Title = "",
    string Group = "");

public sealed record AgyConvEntry(
    string Id,
    string Title,
    string ParentId,
    string RunState,
    DateTimeOffset Created,
    DateTimeOffset Updated);

/// <summary>
/// Pure parser for Hydrogen worker status (JSON in ~/.config/ponytail/workers). No WPF or Settings.
/// </summary>
public static class AiTaskParse
{
    static readonly Regex TokenRx = new(@"^Durasi: \d+ s; token: (\d+)", RegexOptions.Multiline | RegexOptions.Compiled);

    /// <summary>Parses worker status JSON (tolerant of UTF-8 BOM and truncated files).</summary>
    public static WorkerInfo ParseWorker(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        json = json.TrimStart('\uFEFF');
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;

            var name = Str(r, "name");
            var state = Str(r, "state");
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(state)) return null;

            var repo = Str(r, "repo");
            var phase = Str(r, "phase");
            var model = Str(r, "model");
            int timeout = r.TryGetProperty("timeoutMin", out var tm) && tm.TryGetInt32(out int tv) ? tv : 0;
            int pid = r.TryGetProperty("pid", out var pe) && pe.TryGetInt32(out int pv) ? pv : 0;
            var started = Time(r, "startedAt");
            var updated = Time(r, "updatedAt");

            var detail = Array.Empty<string>();
            if (r.TryGetProperty("detail", out var de) && de.ValueKind == JsonValueKind.Array)
            {
                var list = new List<string>();
                foreach (var item in de.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString() ?? "");
                detail = list.ToArray();
            }

            var title = Str(r, "title");
            var group = Str(r, "group");
            return new WorkerInfo(name, repo, state, phase, model, timeout, started, updated, pid, detail, title, group);
        }
        catch { return null; }
    }

    /// <summary>Determines effective worker status: BERJALAN becomes MATI if PID is dead or idle past TimeoutMin + 10 minutes.</summary>
    public static string Effective(WorkerInfo w, DateTimeOffset now, Func<int, bool> pidAlive)
    {
        if (w == null) return "MATI";
        if (w.State != "BERJALAN") return w.State;
        if (w.Pid <= 0 || pidAlive == null || !pidAlive(w.Pid)) return "MATI";
        if (w.Updated != DateTimeOffset.MinValue && (now - w.Updated).TotalMinutes > w.TimeoutMin + 10) return "MATI";
        return "BERJALAN";
    }

    /// <summary>Maps worker phase text to stage 1..4, or 0 if unknown.</summary>
    public static int Stage(string phase)
    {
        if (string.IsNullOrEmpty(phase)) return 0;
        if (phase.Contains("worktree", StringComparison.OrdinalIgnoreCase)) return 1;
        if (phase.Contains("Hydrogen", StringComparison.OrdinalIgnoreCase)) return 2;
        if (phase.Contains("memeriksa", StringComparison.OrdinalIgnoreCase)) return 3;
        if (phase.Contains("reviewer", StringComparison.OrdinalIgnoreCase)) return 4;
        return 0;
    }

    /// <summary>Extracts reviewer verdict ("OK" or "PERIKSA") from detail lines, or null if absent.</summary>
    public static string Verdict(string[] detail)
    {
        if (detail == null) return null;
        string verdict = null;
        foreach (var entry in detail)
        {
            if (string.IsNullOrEmpty(entry)) continue;
            foreach (var raw in entry.Split('\n'))
            {
                var t = raw.TrimStart();
                if (!t.StartsWith("VONIS:", StringComparison.OrdinalIgnoreCase)) continue;
                var rest = t.Substring(6).TrimStart();
                if (rest.StartsWith("OK", StringComparison.OrdinalIgnoreCase)) verdict = "OK";
                else if (rest.StartsWith("PERIKSA", StringComparison.OrdinalIgnoreCase)) verdict = "PERIKSA";
            }
        }
        return verdict;
    }

    /// <summary>Extracts main worker token count from detail lines ("Durasi: ...; token: N"), 0 if absent.</summary>
    public static long Tokens(string[] detail)
    {
        if (detail == null || detail.Length == 0) return 0;
        var m = TokenRx.Match(string.Join("\n", detail));
        return m.Success && long.TryParse(m.Groups[1].Value, out long tok) ? tok : 0;
    }

    /// <summary>Categorizes worker kind by name prefix ("audit", "verify", or "other").</summary>
    public static string Kind(string name)
    {
        if (string.IsNullOrEmpty(name)) return "other";
        var n = name.ToLowerInvariant();
        if (n == "aud" || n == "audit" || n.StartsWith("aud-") || n.StartsWith("audit-")) return "audit";
        if (n == "ver" || n == "verify" || n == "verifikasi" || n.StartsWith("ver-") || n.StartsWith("verify-") || n.StartsWith("verifikasi-")) return "verify";
        return "other";
    }

    /// <summary>Task grouping key: Group if present, otherwise Repo, otherwise Name.</summary>
    public static string GroupKey(WorkerInfo w)
    {
        if (w == null) return "";
        var g = w.Group?.Trim();
        if (!string.IsNullOrEmpty(g)) return g;
        if (!string.IsNullOrWhiteSpace(w.Repo)) return w.Repo;
        return w.Name ?? "";
    }

    /// <summary>Display label for the worker kind.</summary>
    public static string KindTitle(string kind) => kind switch
    {
        "audit" => "Audit",
        "verify" => "Verify",
        _ => "Lainnya",
    };

    /// <summary>Short worker description from Title or cleaned-up name.</summary>
    public static string Describe(WorkerInfo w)
    {
        if (w == null) return "";
        if (!string.IsNullOrWhiteSpace(w.Title)) return w.Title.Trim();
        var name = w.Name ?? "";
        var kind = Kind(name);
        if (kind == "other") return name.Replace('-', ' ');
        var rest = StripKindPrefix(name, kind).Replace('-', ' ').Trim();
        var title = KindTitle(kind);
        return string.IsNullOrEmpty(rest) ? title : $"{title} · {rest}";
    }

    static string StripKindPrefix(string name, string kind)
    {
        string[] prefixes = kind == "audit"
            ? new[] { "audit-", "aud-" }
            : new[] { "verifikasi-", "verify-", "ver-" };
        foreach (var p in prefixes)
            if (name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                return name.Substring(p.Length);
        return "";
    }

    static string Str(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static DateTimeOffset Time(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), out var dt)
            ? dt
            : DateTimeOffset.MinValue;

    /// <summary>Parses Antigravity ConversationService ListConversations JSON response.</summary>
    public static List<AgyConvEntry> ParseAgyConversations(string json)
    {
        var list = new List<AgyConvEntry>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("conversations", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;
            foreach (var c in arr.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object) continue;
                var id = Str(c, "id");
                if (string.IsNullOrEmpty(id)) continue;

                string title = "", parentId = "", runState = "";
                DateTimeOffset created = DateTimeOffset.MinValue, updated = DateTimeOffset.MinValue;

                if (c.TryGetProperty("annotations", out var ann) && ann.ValueKind == JsonValueKind.Object)
                    title = Str(ann, "title");
                if (c.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
                {
                    parentId = Str(meta, "parentConversationId");
                    created = Time(meta, "createTime");
                }
                if (c.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.Object)
                {
                    if (string.IsNullOrWhiteSpace(title)) title = Str(st, "summary");
                    runState = Str(st, "runState");
                    updated = Time(st, "updateTime");
                }
                if (string.IsNullOrWhiteSpace(title))
                    title = id.Length > 8 ? id[..8] : id;
                title = CleanLine(title, 70);
                list.Add(new AgyConvEntry(id, title, parentId, runState, created, updated));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Converts Antigravity conversations (active or updated within 1h) to WorkerRow entries.</summary>
    public static List<WorkerRow> AgyEntriesToWorkers(IEnumerable<AgyConvEntry> entries, DateTimeOffset now, IReadOnlyDictionary<string, string> parentTitles = null)
    {
        var list = new List<WorkerRow>();
        if (entries == null) return list;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in entries)
        {
            if (e == null || string.IsNullOrEmpty(e.Id) || !seen.Add(e.Id)) continue;
            var (state, phase) = e.RunState switch
            {
                "RUN_STATE_RUNNING" => ("BERJALAN", "bekerja"),
                "RUN_STATE_CANCELLING" => ("BERJALAN", "membatalkan"),
                _ => ("SELESAI", "selesai"),
            };
            bool keep = state == "BERJALAN" || (e.Updated != DateTimeOffset.MinValue && now - e.Updated <= TimeSpan.FromHours(1));
            if (!keep) continue;

            bool isChild = !string.IsNullOrEmpty(e.ParentId);
            string repo = isChild ? "AGY sub" : "AGY";
            string group = isChild && parentTitles != null && parentTitles.TryGetValue(e.ParentId, out var pt) && !string.IsNullOrWhiteSpace(pt)
                ? pt
                : "Antigravity";
            var info = new WorkerInfo(
                Name: CleanLine(e.Title, 32),
                Repo: repo,
                State: state,
                Phase: phase,
                Model: "",
                TimeoutMin: 0,
                Started: e.Created,
                Updated: e.Updated,
                Pid: 0,
                Detail: Array.Empty<string>(),
                Title: e.Title,
                Group: group);
            list.Add(new WorkerRow(info, state));
        }
        return list;
    }

    static string CleanLine(string text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var flat = Regex.Replace(text.Trim(), @"\s+", " ");
        return flat.Length <= maxLen ? flat : flat[..(maxLen - 1)].TrimEnd() + "…";
    }
}
