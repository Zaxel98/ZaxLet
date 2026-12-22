using System;
using System.Collections.Generic;
#if WINDOWS
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
#endif

namespace ZaxLet;

public sealed record ToastItem(uint Id, string AppName, IReadOnlyList<string> Lines);

/// <summary>Mirrors Windows Action Center toast notifications into the island via polling (NotificationChanged fails for unpackaged apps).</summary>
public static class NotifMirror
{
    public const int BasePollMs = 1500;
    public const int MaxBackoffMs = 30000;
    public const int MaxRememberedIds = 500;
    public const int ShowSeconds = 6;
    public const int MaxPerBurst = 3;

    /// <summary>Formats a toast as "App: line1 · line2", returning null for ZaxLet's own toasts or empty content.</summary>
    public static string FormatAlert(string appName, IReadOnlyList<string> lines)
    {
        var app = appName?.Trim() ?? "";
        if (string.Equals(app, "ZaxLet", StringComparison.OrdinalIgnoreCase)) return null;

        var picked = new List<string>(2);
        if (lines != null)
        {
            foreach (var raw in lines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                foreach (var part in raw.Split('\n'))
                {
                    var trimmed = part.Trim();
                    if (trimmed.Length == 0) continue;
                    picked.Add(trimmed);
                    if (picked.Count == 2) break;
                }
                if (picked.Count == 2) break;
            }
        }
        if (picked.Count == 0) return null;

        var body = picked.Count == 1 ? picked[0] : $"{picked[0]} · {picked[1]}";
        return app.Length > 0 ? $"{app}: {body}" : body;
    }

    /// <summary>
    /// Tracks seen notification IDs with a bounded FIFO memory.
    /// The first call seeds the baseline without returning any items so old notifications do not flood the island.
    /// </summary>
    public static List<T> SelectNew<T>(
        IReadOnlyList<T> current,
        Func<T, uint> getId,
        HashSet<uint> seen,
        Queue<uint> order,
        ref bool initialized,
        int maxRemembered = MaxRememberedIds)
    {
        int cap = Math.Max(1, maxRemembered);
        var fresh = new List<T>();
        if (!initialized)
        {
            initialized = true;
            if (current != null)
                foreach (var item in current)
                    Remember(getId(item), seen, order, cap);
            return fresh;
        }

        if (current == null) return fresh;
        foreach (var item in current)
            if (Remember(getId(item), seen, order, cap))
                fresh.Add(item);
        return fresh;
    }

    static bool Remember(uint id, HashSet<uint> seen, Queue<uint> order, int cap)
    {
        if (!seen.Add(id)) return false;
        order.Enqueue(id);
        while (order.Count > cap)
            seen.Remove(order.Dequeue());
        return true;
    }

    /// <summary>Returns polling delay in ms, backing off exponentially after 3+ consecutive failures.</summary>
    public static int NextDelayMs(int consecutiveFailures)
    {
        if (consecutiveFailures < 3) return BasePollMs;
        int shift = Math.Min(consecutiveFailures - 2, 5);
        return Math.Min(MaxBackoffMs, BasePollMs << shift);
    }

    /// <summary>Log only the first failure of a streak: revoked access fails on every poll and would rotate other errors out of the log.</summary>
    public static bool ShouldLog(int consecutiveFailures) => consecutiveFailures == 1;

    /// <summary>
    /// Shows a burst one message at a time so each stays readable; anything past <see cref="MaxPerBurst"/> is counted on the last one.
    /// </summary>
    public static async System.Threading.Tasks.Task ShowInTurn(IReadOnlyList<string> messages, Action<string> show, Func<System.Threading.Tasks.Task> wait)
    {
        int n = Math.Min(messages.Count, MaxPerBurst), rest = messages.Count - n;
        for (int i = 0; i < n; i++)
        {
            show(i == n - 1 && rest > 0 ? $"{messages[i]} · {L.F("+{0} lagi", rest)}" : messages[i]);
            await wait();
        }
    }

#if WINDOWS
    static readonly object _gate = new();
    static readonly HashSet<uint> _seen = new();
    static readonly Queue<uint> _order = new();
    static bool _initialized;
    static CancellationTokenSource _cts;

    public static async Task<bool> RequestAccessAsync()
    {
        try
        {
            var status = await UserNotificationListener.Current.RequestAccessAsync().AsTask();
            return status == UserNotificationListenerAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            App.Log(new Exception(ex.GetType().Name));
            return false;
        }
    }

    public static void Sync(bool enabled)
    {
        if (enabled) Start();
        else Stop();
    }

    public static void Start()
    {
        lock (_gate)
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            _initialized = false;
            _seen.Clear();
            _order.Clear();
            var ct = _cts.Token;
            _ = Task.Run(() => PollLoopAsync(ct), ct);
        }
    }

    public static void Stop()
    {
        lock (_gate)
        {
            if (_cts == null) return;
            _cts.Cancel();
            _cts.Dispose();
            _cts = null;
            _initialized = false;
            _seen.Clear();
            _order.Clear();
        }
    }

    static async Task PollLoopAsync(CancellationToken ct)
    {
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var list = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast).AsTask(ct);
                failures = 0;

                var items = new List<ToastItem>(list.Count);
                foreach (var n in list)
                {
                    if (ct.IsCancellationRequested) break;
                    string app = null;
                    try { app = n.AppInfo?.DisplayInfo?.DisplayName; } catch { }
                    var lines = new List<string>();
                    try
                    {
                        var els = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements();
                        if (els != null)
                            foreach (var el in els)
                                if (!string.IsNullOrWhiteSpace(el.Text))
                                    lines.Add(el.Text);
                    }
                    catch { }
                    items.Add(new ToastItem(n.Id, app, lines));
                }

                List<ToastItem> fresh;
                lock (_gate)
                {
                    if (ct.IsCancellationRequested) break;
                    fresh = SelectNew(items, x => x.Id, _seen, _order, ref _initialized);
                }

                var messages = new List<string>(fresh.Count);
                foreach (var item in fresh)
                    if (FormatAlert(item.AppName, item.Lines) is { } msg) messages.Add(msg);
                // the wait also holds back the next poll, so a toast arriving meanwhile cannot replace the one on screen
                await ShowInTurn(messages, m => IslandWindow.Instance?.Alert(m, ShowSeconds, null, sound: false),
                    () => Task.Delay(ShowSeconds * 1000, ct));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (ShouldLog(++failures)) App.Log(new Exception(ex.GetType().Name));
            }

            try { await Task.Delay(NextDelayMs(failures), ct); }
            catch (OperationCanceledException) { break; }
        }
    }
#endif
}
