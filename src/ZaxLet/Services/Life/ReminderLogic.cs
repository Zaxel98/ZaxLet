using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ZaxLet;

public sealed class ReminderItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "";
    public DateTime DueAt { get; set; }
    public bool Recurring { get; set; }
    public bool Enabled { get; set; } = true;
    public int Hour { get; set; }
    public int Minute { get; set; }
    public List<int> Days { get; set; } = new();   // 0=Sun..6=Sat; empty or 7 items = daily
    public DateTime? LastFiredDate { get; set; }
}

/// <summary>Pure labeled-reminder logic (no UI/timer) for parsing, recurring schedules, and due evaluation.</summary>
public static class ReminderLogic
{
    static readonly Regex ClockRx = new(@"^(\d{1,2})[:.](\d{2})$", RegexOptions.Compiled);

    public static bool TryParse(string arg, DateTime now, out DateTime due, out string label)
    {
        due = default;
        label = "";
        arg = (arg ?? "").Trim();
        int sp = arg.IndexOf(' ');
        if (sp <= 0) return false;
        string spec = arg[..sp].Trim();
        label = arg[(sp + 1)..].Trim();
        if (label.Length == 0) return false;
        if (label.Length > 200) label = label[..200];

        var cm = ClockRx.Match(spec);
        if (cm.Success)
        {
            int h = int.Parse(cm.Groups[1].Value, CultureInfo.InvariantCulture);
            int m = int.Parse(cm.Groups[2].Value, CultureInfo.InvariantCulture);
            if (h > 23 || m > 59) return false;
            due = now.Date.AddHours(h).AddMinutes(m);
            if (due <= now) due = due.AddDays(1);
            return true;
        }

        if (DurText.Parse(spec, 60, out var sec) && sec >= 1 && sec <= 365 * 86400)
        {
            due = now.AddSeconds(sec);
            return true;
        }
        return false;
    }

    public static bool TryParseClock(string text, out int hour, out int minute)
    {
        hour = minute = 0;
        var m = ClockRx.Match((text ?? "").Trim());
        if (!m.Success) return false;
        hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        minute = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return hour <= 23 && minute <= 59;
    }

    public static DateTime NextOccurrence(DateTime from, int hour, int minute, IReadOnlyList<int> days)
    {
        int h = Math.Clamp(hour, 0, 23);
        int m = Math.Clamp(minute, 0, 59);
        bool daily = days == null || days.Count == 0 || days.Count >= 7;
        for (int d = 0; d <= 7; d++)
        {
            var cand = from.Date.AddDays(d).AddHours(h).AddMinutes(m);
            if (cand <= from) continue;
            if (daily) return cand;
            int dow = (int)cand.DayOfWeek;
            for (int i = 0; i < days.Count; i++)
                if (days[i] == dow) return cand;
        }
        return from.Date.AddDays(1).AddHours(h).AddMinutes(m);
    }

    public static (List<ReminderItem> Remaining, List<(ReminderItem Item, bool IsLate)> Due) EvaluateDue(
        IReadOnlyList<ReminderItem> items, DateTime now, TimeSpan maxLate, TimeSpan lateThreshold)
    {
        var remaining = new List<ReminderItem>();
        var due = new List<(ReminderItem, bool)>();
        foreach (var item in items)
        {
            if (!item.Enabled) { remaining.Add(item); continue; }
            if (item.DueAt > now) { remaining.Add(item); continue; }
            var late = now - item.DueAt;
            if (item.Recurring)
            {
                if (late < maxLate && item.LastFiredDate != item.DueAt.Date)
                {
                    due.Add((item, late >= lateThreshold));
                    item.LastFiredDate = item.DueAt.Date;
                }
                item.DueAt = NextOccurrence(now, item.Hour, item.Minute, item.Days);
                remaining.Add(item);
                continue;
            }
            if (late < maxLate) due.Add((item, late >= lateThreshold));
        }
        return (remaining, due);
    }
}
