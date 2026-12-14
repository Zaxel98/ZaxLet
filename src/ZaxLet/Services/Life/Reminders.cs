using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace ZaxLet;

/// <summary>One-time and recurring labeled reminders (independent of TimerService/Pomodoro), saved to reminders.json.</summary>
public sealed class ReminderService
{
    public static readonly ReminderService I = new();
    static readonly TimeSpan MaxLate = TimeSpan.FromHours(12);

    public event Action Changed;
    readonly List<ReminderItem> _items = Store.Load<List<ReminderItem>>("reminders.json") ?? new();
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(1) };

    ReminderService()
    {
        _t.Tick += (_, _) => CheckDue(startup: false);
    }

    public IReadOnlyList<ReminderItem> Pending => _items.Where(x => x.Enabled).OrderBy(x => x.DueAt).ToList();
    public IReadOnlyList<ReminderItem> RecurringItems => _items.Where(x => x.Recurring).OrderBy(x => x.Hour).ThenBy(x => x.Minute).ToList();

    public void Start()
    {
        var now = DateTime.Now;
        bool changed = false;
        foreach (var it in _items)
        {
            if (it.Recurring && it.Enabled && it.DueAt == default)
            {
                it.DueAt = ReminderLogic.NextOccurrence(now, it.Hour, it.Minute, it.Days);
                changed = true;
            }
        }
        if (changed) Store.Save("reminders.json", _items);
        CheckDue(startup: true);
        if (_items.Any(x => x.Enabled)) _t.Start();
    }

    public ReminderItem Add(string arg)
    {
        if (!ReminderLogic.TryParse(arg, DateTime.Now, out var due, out var label)) return null;
        var item = new ReminderItem { Label = label, DueAt = due };
        _items.Add(item);
        SaveAndSync();
        return item;
    }

    public ReminderItem AddRecurring(string label, int hour, int minute, IReadOnlyList<int> days)
    {
        var clean = (label ?? "").Trim();
        if (clean.Length == 0) return null;
        if (clean.Length > 200) clean = clean[..200];
        var dList = days?.Distinct().Where(d => d is >= 0 and <= 6).ToList() ?? new List<int>();
        var item = new ReminderItem
        {
            Label = clean,
            Recurring = true,
            Enabled = true,
            Hour = Math.Clamp(hour, 0, 23),
            Minute = Math.Clamp(minute, 0, 59),
            Days = dList,
            DueAt = ReminderLogic.NextOccurrence(DateTime.Now, hour, minute, dList),
        };
        _items.Add(item);
        SaveAndSync();
        return item;
    }

    public void UpdateRecurring(string id, string label, int hour, int minute, IReadOnlyList<int> days)
    {
        var item = _items.FirstOrDefault(x => x.Id == id && x.Recurring);
        if (item == null) return;
        var clean = (label ?? "").Trim();
        if (clean.Length == 0) return;
        if (clean.Length > 200) clean = clean[..200];
        item.Label = clean;
        item.Hour = Math.Clamp(hour, 0, 23);
        item.Minute = Math.Clamp(minute, 0, 59);
        item.Days = days?.Distinct().Where(d => d is >= 0 and <= 6).ToList() ?? new List<int>();
        item.LastFiredDate = null;
        item.DueAt = ReminderLogic.NextOccurrence(DateTime.Now, item.Hour, item.Minute, item.Days);
        SaveAndSync();
    }

    public void ToggleEnabled(string id)
    {
        var item = _items.FirstOrDefault(x => x.Id == id);
        if (item == null) return;
        item.Enabled = !item.Enabled;
        if (item.Enabled && item.Recurring)
            item.DueAt = ReminderLogic.NextOccurrence(DateTime.Now, item.Hour, item.Minute, item.Days);
        SaveAndSync();
    }

    public void Remove(string id)
    {
        if (_items.RemoveAll(x => x.Id == id) > 0) SaveAndSync();
    }

    void CheckDue(bool startup)
    {
        if (!_items.Any(x => x.Enabled)) { _t.Stop(); return; }
        var now = DateTime.Now;
        var threshold = startup ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(2);
        bool anyDue = _items.Any(x => x.Enabled && x.DueAt <= now);
        var (remaining, due) = ReminderLogic.EvaluateDue(_items, now, MaxLate, threshold);
        if (remaining.Count == _items.Count && due.Count == 0 && !anyDue) return;

        _items.Clear();
        _items.AddRange(remaining);
        SaveAndSync();

        foreach (var (item, isLate) in due)
        {
            var msg = isLate
                ? L.F("Pengingat (terlambat): {0}", item.Label)
                : L.F("Pengingat: {0}", item.Label);
            IslandWindow.Instance?.Alert(msg, sticky: true);
        }
    }

    void SaveAndSync()
    {
        Store.Save("reminders.json", _items);
        if (_items.Any(x => x.Enabled)) _t.Start();
        else _t.Stop();
        Changed?.Invoke();
    }
}
