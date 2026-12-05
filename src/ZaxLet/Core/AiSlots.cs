using System;
using System.Collections.Generic;
using System.Linq;

namespace ZaxLet;

public sealed class QuotaWindow
{
    public string Label { get; set; }
    public double Pct { get; set; }
    public DateTimeOffset? Reset { get; set; }
}

public readonly record struct AgyPeriodStats(int Sessions, int Steps, long Tokens);

public readonly record struct AgySummary(AgyPeriodStats Today, AgyPeriodStats Week, AgyPeriodStats Month)
{
    public bool HasData => Today.Sessions > 0 || Week.Sessions > 0 || Month.Sessions > 0;
}

/// <summary>Pure slot layout, legacy migration, and quota window selection for AI providers.</summary>
public static class AiSlots
{
    public static readonly string[] Providers = { "claude", "antigravity", "codex" };

    public static bool IsProvider(string v) => v is "claude" or "antigravity" or "codex";

    public static string NormalizeSlot1(string v) => IsProvider(v) ? v : "claude";

    public static string NormalizeSlot2(string v, string slot1)
    {
        var s1 = NormalizeSlot1(slot1);
        if (v == "off" || !IsProvider(v) || v == s1) return "off";
        return v;
    }

    /// <summary>Migrates legacy ClaudeOn / CodexOn settings when Slot1 is absent.</summary>
    public static void MigrateLegacy(ref string slot1, ref string slot2, bool claudeOn, bool codexOn)
    {
        if (string.IsNullOrEmpty(slot1))
        {
            if (claudeOn && codexOn)
            {
                slot1 = "claude";
                slot2 = IsProvider(slot2) && slot2 != "claude" ? slot2 : "codex";
            }
            else if (!claudeOn && codexOn)
            {
                slot1 = IsProvider(slot2) ? slot2 : "codex";
                slot2 = "off";
            }
            else
            {
                slot1 = "claude";
                slot2 = "off";
            }
        }
        slot1 = NormalizeSlot1(slot1);
        slot2 = NormalizeSlot2(slot2, slot1);
    }

    public static void SetSlot1(ref string slot1, ref string slot2, string next)
    {
        var cur1 = NormalizeSlot1(slot1);
        var cur2 = NormalizeSlot2(slot2, cur1);
        var n = NormalizeSlot1(next);
        if (cur2 == n) cur2 = cur1;
        slot1 = n;
        slot2 = NormalizeSlot2(cur2, n);
    }

    public static void SetSlot2(ref string slot1, ref string slot2, string next)
    {
        var cur1 = NormalizeSlot1(slot1);
        var cur2 = NormalizeSlot2(slot2, cur1);
        if (next == "off")
        {
            slot1 = cur1;
            slot2 = "off";
            return;
        }
        var n = NormalizeSlot1(next);
        if (cur1 == n)
            cur1 = cur2 != "off" && cur2 != n ? cur2 : (n == "claude" ? "antigravity" : "claude");
        slot1 = cur1;
        slot2 = n;
    }

    public static QuotaWindow PickQuotaWindow(IReadOnlyList<QuotaWindow> windows, bool hasError, string windowPref, DateTimeOffset now)
    {
        if (windows == null || windows.Count == 0) return null;
        bool Live(QuotaWindow q) => q != null && !string.IsNullOrEmpty(q.Label) && !(hasError && q.Reset != null && q.Reset < now);
        bool Match(QuotaWindow q) => windowPref == "weekly"
            ? q.Label.Equals("Weekly", StringComparison.OrdinalIgnoreCase) || q.Label.EndsWith("weekly", StringComparison.OrdinalIgnoreCase)
            : q.Label.Equals("5-hour", StringComparison.OrdinalIgnoreCase) || q.Label.EndsWith("5h", StringComparison.OrdinalIgnoreCase);
        return windows.FirstOrDefault(q => Live(q) && Match(q)) ?? windows.FirstOrDefault(Live);
    }

    public static AgySummary AggregateAgySessions(IEnumerable<IReadOnlyList<(long Ts, long Tok)>> sessions, long todayEpoch, long weekEpoch, long monthEpoch)
    {
        if (sessions == null) return default;
        int tSess = 0, tSteps = 0, wSess = 0, wSteps = 0, mSess = 0, mSteps = 0;
        long tTok = 0, wTok = 0, mTok = 0;
        foreach (var ev in sessions)
        {
            if (ev == null || ev.Count == 0) continue;
            bool hasT = false, hasW = false, hasM = false;
            foreach (var (ts, tok) in ev)
            {
                if (ts >= todayEpoch) { tTok += tok; tSteps++; hasT = true; }
                if (ts >= weekEpoch) { wTok += tok; wSteps++; hasW = true; }
                if (ts >= monthEpoch) { mTok += tok; mSteps++; hasM = true; }
            }
            if (hasT) tSess++;
            if (hasW) wSess++;
            if (hasM) mSess++;
        }
        return new AgySummary(new(tSess, tSteps, tTok), new(wSess, wSteps, wTok), new(mSess, mSteps, mTok));
    }
}
