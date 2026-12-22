using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ZaxLet;

public sealed record WorkerRow(WorkerInfo Info, string State);

/// <summary>
/// Local file scanner for Hydrogen worker status (~/.config/ponytail/workers/*.json).
/// </summary>
public static partial class AiTaskScan
{
    /// <summary>Scans the worker JSON folder, filters for active or finished <= 1 hour ago, and sorts them.</summary>
    public static List<WorkerRow> Workers(string dir, DateTimeOffset now, Func<int, bool> pidAlive)
    {
        var list = new List<WorkerRow>();
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return list;

        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(dir, "*.json"); }
        catch { return list; }

        foreach (var file in files)
        {
            try
            {
                var w = AiTaskParse.ParseWorker(File.ReadAllText(file));
                if (w == null) continue;
                var eff = AiTaskParse.Effective(w, now, pidAlive);
                bool keep = eff == "BERJALAN"
                    || (w.Updated != DateTimeOffset.MinValue && now - w.Updated <= TimeSpan.FromHours(1));
                if (keep) list.Add(new WorkerRow(w, eff));
            }
            catch { /* skip files currently being written or locked */ }
        }

        list.Sort(Compare);
        return list;
    }

    public static List<WorkerRow> MergeWorkers(IEnumerable<WorkerRow> a, IEnumerable<WorkerRow> b)
    {
        var list = new List<WorkerRow>();
        if (a != null) list.AddRange(a);
        if (b != null) list.AddRange(b);
        list.Sort(Compare);
        return list;
    }

    static int Compare(WorkerRow a, WorkerRow b)
    {
        int c = Rank(a.State).CompareTo(Rank(b.State));
        return c != 0 ? c : b.Info.Updated.CompareTo(a.Info.Updated);
    }

    static int Rank(string state) => state switch
    {
        "BERJALAN" => 0,
        "MATI" => 1,
        _ => 2,
    };

    /// <summary>Selects up to <paramref name="max"/> page-1 rows (BERJALAN highest stage then earliest Started first) plus remaining BERJALAN count.</summary>
    public static (List<WorkerRow> Shown, int MoreRunning) PageOne(List<WorkerRow> rows, int max)
    {
        if (rows == null || rows.Count == 0) return (new List<WorkerRow>(), 0);
        if (max < 0) max = 0;

        var ordered = rows.Where(r => r.State == "BERJALAN")
            .OrderByDescending(r => AiTaskParse.Stage(r.Info.Phase))
            .ThenBy(r => r.Info.Started)
            .Concat(rows.Where(r => r.State != "BERJALAN"))
            .ToList();

        var shown = ordered.Take(max).ToList();
        int moreRunning = ordered.Skip(max).Count(r => r.State == "BERJALAN");
        return (shown, moreRunning);
    }

    /// <summary>Groups workers by task (GroupKey, case-insensitive), newest group first; within each group BERJALAN first then newest first.</summary>
    public static List<(string Title, List<WorkerRow> Rows)> Groups(List<WorkerRow> rows)
    {
        var result = new List<(string Title, List<WorkerRow> Rows)>();
        if (rows == null || rows.Count == 0) return result;

        foreach (var g in rows.GroupBy(r => AiTaskParse.GroupKey(r.Info), StringComparer.OrdinalIgnoreCase))
        {
            var title = AiTaskParse.GroupKey(g.First().Info);
            var list = g
                .OrderByDescending(r => r.State == "BERJALAN")
                .ThenByDescending(r => r.Info.Started)
                .ToList();
            result.Add((title, list));
        }

        return result
            .OrderByDescending(g => g.Rows.Max(r => r.Info.Started))
            .ToList();
    }

    /// <summary>Scans Claude Code subagents under projects/*/*/subagents/agent-*.meta.json using mtime filtering and metadata only (never reading conversation content).</summary>
    public static List<WorkerRow> ClaudeSubagents(string claudeDir, DateTimeOffset now, TimeSpan? activeStale = null, TimeSpan? historyWindow = null)
    {
        var list = new List<WorkerRow>();
        if (string.IsNullOrEmpty(claudeDir)) return list;
        var projectsDir = Path.Combine(claudeDir, "projects");
        if (!Directory.Exists(projectsDir)) return list;

        var stale = activeStale ?? TimeSpan.FromMinutes(5);
        var window = historyWindow ?? TimeSpan.FromHours(24);
        var cutoff = now - window;

        IEnumerable<string> projDirs;
        try { projDirs = Directory.EnumerateDirectories(projectsDir); }
        catch { return list; }

        foreach (var projDir in projDirs)
        {
            var repo = ShortProjectName(Path.GetFileName(projDir));
            IEnumerable<string> sessDirs;
            try { sessDirs = Directory.EnumerateDirectories(projDir); }
            catch { continue; }

            foreach (var sessDir in sessDirs)
            {
                var subDir = Path.Combine(sessDir, "subagents");
                if (!Directory.Exists(subDir)) continue;
                IEnumerable<string> metaFiles;
                try { metaFiles = Directory.EnumerateFiles(subDir, "agent-*.meta.json"); }
                catch { continue; }

                foreach (var metaPath in metaFiles)
                {
                    try
                    {
                        var metaWrite = new DateTimeOffset(File.GetLastWriteTimeUtc(metaPath), TimeSpan.Zero);
                        var jsonlPath = metaPath[..^".meta.json".Length] + ".jsonl";
                        var jsonlWrite = File.Exists(jsonlPath)
                            ? new DateTimeOffset(File.GetLastWriteTimeUtc(jsonlPath), TimeSpan.Zero)
                            : DateTimeOffset.MinValue;
                        var newest = jsonlWrite > metaWrite ? jsonlWrite : metaWrite;
                        if (newest < cutoff) continue;

                        using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
                        var root = doc.RootElement;
                        if (root.ValueKind != JsonValueKind.Object) continue;

                        string agentType = ReadJsonStr(root, "agentType");
                        string desc = ReadJsonStr(root, "description");
                        string model = ReadJsonStr(root, "model");
                        bool? finished = root.TryGetProperty("finished", out var fin)
                            ? fin.ValueKind == JsonValueKind.True ? true
                            : fin.ValueKind == JsonValueKind.False ? false : (bool?)null
                            : null;

                        var created = new DateTimeOffset(File.GetCreationTimeUtc(metaPath), TimeSpan.Zero);
                        if (string.IsNullOrEmpty(model) && File.Exists(jsonlPath))
                            model = TailJsonlModel(jsonlPath);

                        bool active = finished != true && (now - newest) <= stale;
                        string state = active ? "BERJALAN" : "SELESAI";
                        string rawName = !string.IsNullOrWhiteSpace(desc) ? desc
                            : !string.IsNullOrWhiteSpace(agentType) ? agentType
                            : Path.GetFileNameWithoutExtension(metaPath);
                        string name = rawName.Replace('\r', ' ').Replace('\n', ' ').Trim();
                        if (name.Length > 40) name = name[..40].TrimEnd();

                        var info = new WorkerInfo(
                            Name: name,
                            Repo: repo,
                            State: state,
                            Phase: "sub",
                            Model: model ?? "",
                            TimeoutMin: (int)Math.Max(1, stale.TotalMinutes),
                            Started: created,
                            Updated: newest,
                            Pid: 0,
                            Detail: Array.Empty<string>(),
                            Title: desc ?? "",
                            Group: "sub");
                        list.Add(new WorkerRow(info, state));
                    }
                    catch { /* skip locked or partial subagent metadata */ }
                }
            }
        }

        list.Sort(Compare);
        return list;
    }

    static string ShortProjectName(string dirName)
    {
        if (string.IsNullOrWhiteSpace(dirName)) return "";
        int dd = dirName.LastIndexOf("--", StringComparison.Ordinal);
        var s = dd >= 0 && dd + 2 < dirName.Length ? dirName[(dd + 2)..] : dirName;
        int dash = s.LastIndexOf('-');
        if (dash > 0 && dash + 1 < s.Length) s = s[(dash + 1)..];
        return s.Length > 18 ? s[..18] : s;
    }

    static string ReadJsonStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static string TailJsonlModel(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long start = Math.Max(0, fs.Length - 4096);
            fs.Seek(start, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            string tail = sr.ReadToEnd();
            int idx = tail.LastIndexOf("\"model\":\"", StringComparison.Ordinal);
            if (idx < 0) return "";
            int s = idx + 9;
            int e = tail.IndexOf('"', s);
            return e > s ? tail[s..e] : "";
        }
        catch { return ""; }
    }

    /// <summary>Checks whether the process with the given PID is still running.</summary>
    public static bool PidAlive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch { return false; }
    }
}
