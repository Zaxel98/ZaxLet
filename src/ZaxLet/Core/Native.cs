using System;
using System.Runtime.InteropServices;

namespace ZaxLet;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct ProcPerf { public long Idle, Kernel, User, Dpc, Interrupt; public uint IntCount; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExt;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("ntdll.dll")] public static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
    [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MemStatus m);
    [DllImport("psapi.dll")] public static extern bool EmptyWorkingSet(IntPtr process);

    [StructLayout(LayoutKind.Sequential)]
    struct MemCountersEx2
    {
        public uint Cb, PageFaults;
        public UIntPtr PeakWorkingSet, WorkingSet, QuotaPeakPaged, QuotaPaged, QuotaPeakNonPaged, QuotaNonPaged, Pagefile, PeakPagefile, PrivateUsage, PrivateWorkingSet, SharedCommit;
    }
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("psapi.dll")] static extern bool GetProcessMemoryInfo(IntPtr h, ref MemCountersEx2 c, uint cb);

    /// <summary>Trims a child process's working set (e.g. a minimized WebView2 renderer) via EmptyWorkingSet.</summary>
    public static void TrimProcess(int pid)
    {
        var h = OpenProcess(0x0100 | 0x1000, false, pid);   // PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return;
        try { EmptyWorkingSet(h); } finally { CloseHandle(h); }
    }

    /// <summary>Private working set in bytes (the number Task Manager shows as Memory): RAM only this process uses, so sums over processes do not count shared pages twice. 0 when the process cannot be opened.</summary>
    public static long PrivateWorkingSet(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return 0;
        try
        {
            var c = new MemCountersEx2 { Cb = (uint)Marshal.SizeOf<MemCountersEx2>() };
            return GetProcessMemoryInfo(h, ref c, c.Cb) ? (long)c.PrivateWorkingSet : 0;
        }
        finally { CloseHandle(h); }
    }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out Rect r, int size);

    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x00000008;
    public static readonly IntPtr HWND_TOPMOST = new(-1), HWND_NOTOPMOST = new(-2);
    public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    public static double MonitorDpiScale(System.Drawing.Rectangle bounds)
    {
        try
        {
            var mon = MonitorFromPoint(new Point { X = bounds.Left + bounds.Width / 2, Y = bounds.Top + bounds.Height / 2 }, 2);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 && dx > 0)
                return dx / 96.0;
        }
        catch { }
        return 1.0;
    }

    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MonitorInfo mi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);

    /// <summary>PID of the foreground window's owner (0 if none).</summary>
    public static int ForegroundPid()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(h, out var pid);
        return (int)pid;
    }

    /// <summary>True while the Alt key (left/right) is held down, in any application.</summary>
    public static bool AltDown() => (GetAsyncKeyState(0x12) & 0x8000) != 0;

    /// <summary>True if the active window (not ours / desktop / taskbar / maximized) is in true fullscreen on the island's monitor.</summary>
    public static bool ForegroundFullscreenOnPrimary(System.Drawing.Rectangle? on = null)
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var pid);
        if (pid == Environment.ProcessId) return false;
        var sb = new System.Text.StringBuilder(64);
        GetClassName(h, sb, 64);
        var b = on ?? System.Windows.Forms.Screen.PrimaryScreen.Bounds;   // monitor where the island is located
        var mon = MonitorFromPoint(new Point { X = b.Left + b.Width / 2, Y = b.Top + b.Height / 2 }, 2);
        if (MonitorFromWindow(h, 2) != mon) return false;
        var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(mon, ref mi)) return false;
        if (DwmGetWindowAttribute(h, 9, out var r, Marshal.SizeOf<Rect>()) != 0 && !GetWindowRect(h, out r)) return false;
        int style = GetWindowLong(h, GWL_STYLE);
        return FullscreenCheck.IsTrueFullscreen(
            r.Left, r.Top, r.Right, r.Bottom,
            mi.Monitor.Left, mi.Monitor.Top, mi.Monitor.Right, mi.Monitor.Bottom,
            style, IsZoomed(h), sb.ToString());
    }

    public static Rect? ForegroundBounds()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return null;
        return DwmGetWindowAttribute(h, 9, out var r, Marshal.SizeOf<Rect>()) == 0 ? r : null;
    }

    public static (bool Ok, string Message) ToggleTopmost(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return (false, "Tidak ada jendela target");
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return (false, "Tidak ada jendela target");
        var sb = new System.Text.StringBuilder(64);
        GetClassName(hwnd, sb, 64);
        if (sb.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow")
            return (false, "Tidak ada jendela target");

        bool wasTop = (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        if (!SetWindowPos(hwnd, wasTop ? HWND_NOTOPMOST : HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE))
            return (false, "Tidak bisa: jendela itu berjalan sebagai admin");

        return (true, wasTop ? "Sematan dilepas" : "Jendela disematkan di atas");
    }
}
