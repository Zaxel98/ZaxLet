using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ZaxLet;

static class WorkerRows
{
    public static void AddWorkerRows(StackPanel host, List<WorkerRow> rows, int max)
    {
        if (rows == null || rows.Count == 0 || max <= 0) return;

        var now = DateTimeOffset.Now;
        foreach (var row in rows.Take(max))
            AddRow(host, row, now, detail: false);
    }

    public static void AddWorkerDetail(StackPanel host, List<WorkerRow> rows)
    {
        if (rows == null || rows.Count == 0) return;

        var now = DateTimeOffset.Now;
        var active = rows.Where(r => r.State == "BERJALAN").OrderByDescending(r => r.Info.Updated).ToList();
        var done = rows.Where(r => r.State != "BERJALAN").OrderByDescending(r => r.Info.Updated).Take(12).ToList();

        if (active.Count > 0)
        {
            host.Children.Add(UI.T($"{L.T("Aktif")} · {active.Count}", 11, UI.Accent, true));
            foreach (var row in active)
                AddRow(host, row, now, detail: true);
        }

        if (done.Count > 0)
        {
            var hdr = UI.T($"{L.T("Selesai")} · {done.Count}", 11, UI.Dim, true);
            if (active.Count > 0) hdr.Margin = new Thickness(0, 8, 0, 0);
            host.Children.Add(hdr);
            foreach (var row in done)
                AddRow(host, row, now, detail: true);
        }
    }

    static void AddRow(StackPanel host, WorkerRow row, DateTimeOffset now, bool detail)
    {
        var w = row.Info;
        var line = UI.Cols(0, -1, 0);
        line.Margin = new Thickness(0, 3, 0, 0);

        var dot = new Ellipse
        {
            Width = 6, Height = 6, Fill = StateColor(row.State),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0)
        };
        line.Children.Add(dot);

        var left = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (detail)
        {
            if (!string.IsNullOrEmpty(w.Repo))
                left.Inlines.Add(new Run($"{w.Repo} · ") { FontSize = 11, Foreground = UI.Dim });
            left.Inlines.Add(new Run(AiTaskParse.Describe(w)) { FontSize = 11, Foreground = UI.Fg, FontWeight = FontWeights.SemiBold });
        }
        else
        {
            var label = string.IsNullOrEmpty(w.Repo) ? w.Name : $"{w.Repo} · {w.Name}";
            left.Inlines.Add(new Run(label) { FontSize = 11, Foreground = UI.Fg, FontWeight = FontWeights.SemiBold });
        }

        var phase = detail
            ? (row.State == "MATI" ? L.T("mati") : (w.Phase == "sub" ? "sub" : w.Phase))
            : row.State switch
            {
                "SELESAI" => w.Phase == "sub" ? "sub · " + L.T("selesai") : L.T("selesai"),
                "MATI" => L.T("mati"),
                _ => w.Phase,
            };
        if (!string.IsNullOrEmpty(phase))
            left.Inlines.Add(new Run("  " + phase) { FontSize = 10.5, Foreground = w.Phase == "sub" ? UI.Accent : UI.Dim });
        line.Children.Add(left.At(0, 1));

        var right = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        if (detail && !string.IsNullOrEmpty(w.Model))
            right.Inlines.Add(new Run(ShortModel(w.Model)) { FontSize = 10, Foreground = UI.Faint });
        if (w.Started != DateTimeOffset.MinValue || (w.Phase == "sub" && w.Updated != DateTimeOffset.MinValue))
        {
            string timeText;
            if (w.Phase == "sub" && row.State != "BERJALAN" && w.Updated != DateTimeOffset.MinValue)
            {
                var ago = now - w.Updated;
                if (ago < TimeSpan.Zero) ago = TimeSpan.Zero;
                timeText = UI.Span(ago);
            }
            else
            {
                var start = w.Started != DateTimeOffset.MinValue ? w.Started : w.Updated;
                var end = row.State == "BERJALAN" ? now : (w.Updated != DateTimeOffset.MinValue ? w.Updated : now);
                var dur = end - start;
                if (dur < TimeSpan.Zero) dur = TimeSpan.Zero;
                timeText = UI.Span(dur);
            }
            right.Inlines.Add(new Run((right.Inlines.Count > 0 ? " · " : "") + timeText) { FontSize = 10.5, Foreground = UI.Dim });
        }
        long tok = AiTaskParse.Tokens(w.Detail);
        if (tok > 0)
            right.Inlines.Add(new Run((right.Inlines.Count > 0 ? " · " : "") + UI.Tok(tok)) { FontSize = 10.5, Foreground = UI.Dim });
        var verdict = AiTaskParse.Verdict(w.Detail);
        if (verdict != null)
        {
            var vBrush = verdict == "OK" ? UI.Good : UI.Warn;
            right.Inlines.Add(new Run((right.Inlines.Count > 0 ? " · " : "") + $"VONIS: {verdict}") { FontSize = 10, Foreground = vBrush, FontWeight = FontWeights.SemiBold });
        }
        line.Children.Add(right.At(0, 2));
        host.Children.Add(line);

        if (row.State == "BERJALAN")
        {
            int stage = AiTaskParse.Stage(w.Phase);
            if (stage > 0)
            {
                var bar = new Bar(2) { Margin = new Thickness(11, 1, 0, 0) };
                bar.Set(stage / 4.0, UI.Accent);
                host.Children.Add(bar);
            }
        }
    }

    static string ShortModel(string m)
    {
        if (string.IsNullOrWhiteSpace(m)) return "";
        if (m.StartsWith("claude-", StringComparison.OrdinalIgnoreCase)) m = m[7..];
        return m.Length > 16 ? m[..16] : m;
    }

    static Brush StateColor(string state) => state switch
    {
        "BERJALAN" => UI.Accent,
        "SELESAI" => UI.Good,
        "MASALAH" => UI.Bad,
        _ => UI.Warn,
    };
}
