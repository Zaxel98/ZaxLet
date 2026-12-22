using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
#if WINDOWS
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
#endif

namespace ZaxLet;

/// <summary>Watches for Windows File Explorer "File/Folder In Use" dialogs and opens PortLockWindow automatically.</summary>
public static class ExplorerLockWatch
{
    static readonly string[] LockKeywords =
    {
        "file in use", "folder in use",
        "file sedang digunakan", "folder sedang digunakan",
        "is open in", "terbuka di",
        "cannot be completed because", "can't be completed because",
        "tidak dapat diselesaikan karena",
    };

    static readonly HashSet<string> ButtonNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "try again", "skip", "cancel", "do this for all current items",
        "coba lagi", "lewati", "batal", "lakukan ini untuk semua item saat ini",
        "more details", "fewer details", "detail selengkapnya", "lebih sedikit detail",
        "ok", "yes", "no", "ya", "tidak", "file in use", "folder in use",
        "file sedang digunakan", "folder sedang digunakan",
    };

    public static (bool IsLockDialog, string CandidateName) ParseLockDialog(string title, IEnumerable<string> texts)
    {
        var list = (texts ?? Enumerable.Empty<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct()
            .ToList();

        var combined = ((title ?? "") + " " + string.Join(" ", list)).ToLowerInvariant();
        bool isLock = LockKeywords.Any(k => combined.Contains(k, StringComparison.Ordinal));
        if (!isLock) return (false, null);

        string candidate = null;
        foreach (var line in list)
        {
            if (ButtonNoise.Contains(line)) continue;
            if (line.Length > 220) continue;
            var low = line.ToLowerInvariant();
            if (LockKeywords.Any(k => low.Contains(k, StringComparison.Ordinal))) continue;
            if (low.StartsWith("close the ", StringComparison.Ordinal) || low.StartsWith("tutup ", StringComparison.Ordinal)) continue;
            if (line.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
            candidate = line;
            if (line.Contains('.')) break;
        }
        return (true, candidate);
    }

#if WINDOWS
    static IntPtr _lastHwnd;
    static bool _checking;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

    public static void Poll()
    {
        if (_checking) return;
        if (_lastHwnd != IntPtr.Zero && !IsWindow(_lastHwnd)) _lastHwnd = IntPtr.Zero;
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == _lastHwnd) return;

        var cls = new StringBuilder(64);
        if (GetClassName(hwnd, cls, cls.Capacity) <= 0) return;
        var c = cls.ToString();
        if (c != "OperationStatusWindow" && c != "#32770") return;

        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            if (!p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return;
        }
        catch { return; }

        _lastHwnd = hwnd;
        _checking = true;
        _ = Task.Run(() => InspectExplorerDialog(hwnd));
    }

    static void InspectExplorerDialog(IntPtr hwnd)
    {
        try
        {
            var tb = new StringBuilder(256);
            GetWindowText(hwnd, tb, tb.Capacity);
            var title = tb.ToString();

            var texts = new List<string>();
            EnumChildWindows(hwnd, (ch, _) =>
            {
                var b = new StringBuilder(512);
                if (GetWindowText(ch, b, b.Capacity) > 0) texts.Add(b.ToString());
                return true;
            }, IntPtr.Zero);

            if (texts.Count == 0)
            {
                try
                {
                    var el = AutomationElement.FromHandle(hwnd);
                    if (el != null)
                    {
                        var all = el.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
                        for (int i = 0; i < all.Count && i < 60; i++)
                        {
                            var name = all[i].Current.Name;
                            if (!string.IsNullOrWhiteSpace(name)) texts.Add(name);
                        }
                    }
                }
                catch { }
            }

            var (isLock, candidate) = ParseLockDialog(title, texts);
            if (!isLock) return;

            string resolved = ResolveLockedPath(candidate);
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                PortLockWindow.Show(resolved, string.IsNullOrEmpty(resolved)
                    ? L.T("File Explorer terkunci — seret file ke sini untuk melepas kunci")
                    : L.T("File terkunci di File Explorer — siap dilepas & dihapus"));
            });
        }
        catch { }
        finally { _checking = false; }
    }

    static string ResolveLockedPath(string candidateName)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return null;
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic windows = shell.Windows();
            int count = windows.Count;

            if (!string.IsNullOrWhiteSpace(candidateName))
            {
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        string folder = windows.Item(i)?.Document?.Folder?.Self?.Path;
                        if (string.IsNullOrWhiteSpace(folder)) continue;
                        var p = Path.Combine(folder, candidateName);
                        if (File.Exists(p) || Directory.Exists(p)) return p;
                    }
                    catch { }
                }
            }

            for (int i = 0; i < count; i++)
            {
                try
                {
                    dynamic sel = windows.Item(i)?.Document?.SelectedItems();
                    if (sel == null) continue;
                    int sc = sel.Count;
                    for (int j = 0; j < sc && j < 5; j++)
                    {
                        string p = sel.Item(j)?.Path;
                        if (!string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)) && PortLockTools.FindLockers(p).Count > 0)
                            return p;
                    }
                }
                catch { }
            }
        }
        catch { }
        return null;
    }
#endif
}
