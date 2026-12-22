using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ZaxLet;

/// <summary>Reads and sets monitor brightness and contrast for external DDC/CI monitors (dxva2.dll).</summary>
public static class MonitorBrightness
{
    public sealed record Entry(string Id, string Name, string DeviceName, int PhysicalIndex, int Percent, uint Min, uint Max, int Contrast = -1, uint CMin = 0, uint CMax = 100);

    delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevicesW(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool GetMonitorContrast(IntPtr hMonitor, out uint pdwMinimumContrast, out uint pdwCurrentContrast, out uint pdwMaximumContrast);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool SetMonitorContrast(IntPtr hMonitor, uint dwNewContrast);

    [DllImport("dxva2.dll", SetLastError = true)]
    static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    /// <summary>Maps a raw DDC/CI brightness value in [min, max] to 0..100.</summary>
    public static int ToPercent(uint value, uint min, uint max)
    {
        if (max <= min) return 0;
        uint clamped = Math.Clamp(value, min, max);
        return (int)Math.Round((clamped - min) * 100.0 / (max - min));
    }

    /// <summary>Maps a 0..100 percentage to a raw DDC/CI value in [min, max].</summary>
    public static uint FromPercent(int percent, uint min, uint max)
    {
        if (max <= min) return min;
        int p = Math.Clamp(percent, 0, 100);
        return min + (uint)Math.Round(p * (max - min) / 100.0);
    }

    /// <summary>Returns a cleaned monitor name, or null when Windows only provides a generic placeholder.</summary>
    public static string CleanDisplayName(string raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0) return null;
        if (s.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Generic Non-PnP Monitor", StringComparison.OrdinalIgnoreCase)
            || s.Equals("Generic Monitor", StringComparison.OrdinalIgnoreCase))
            return null;
        return s;
    }

    static string GetDisplayDeviceName(string deviceName)
    {
        var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        if (EnumDisplayDevicesW(deviceName, 0, ref dd, 0))
            return CleanDisplayName(dd.DeviceString);
        return null;
    }

    /// <summary>Enumerates controllable external DDC/CI displays. Slow: call on a background thread.</summary>
    public static List<Entry> ReadAll()
    {
        var list = new List<Entry>();

        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (!GetMonitorInfoW(hMonitor, ref mi)) return true;

                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
                    return true;

                var pms = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, pms))
                    return true;

                try
                {
                    string devName = GetDisplayDeviceName(mi.szDevice);
                    for (int i = 0; i < count; i++)
                    {
                        if (!GetMonitorBrightness(pms[i].hPhysicalMonitor, out uint min, out uint cur, out uint max) || max <= min)
                            continue;

                        string name = devName ?? CleanDisplayName(pms[i].szPhysicalMonitorDescription) ?? "";
                        int contrast = -1;
                        if (GetMonitorContrast(pms[i].hPhysicalMonitor, out uint cMin, out uint cCur, out uint cMax) && cMax > cMin)
                            contrast = ToPercent(cCur, cMin, cMax);
                        list.Add(new Entry($"ddc:{mi.szDevice}:{i}", name, mi.szDevice, i, ToPercent(cur, min, max), min, max, contrast, cMin, cMax));
                    }
                }
                finally
                {
                    DestroyPhysicalMonitors(count, pms);
                }

                return true;
            }, IntPtr.Zero);
        }
        catch { }

        return list;
    }

    /// <summary>Sets brightness (0..100) for an external DDC/CI monitor entry. Slow: call on a background thread.</summary>
    public static bool Set(Entry entry, int percent, out Exception error)
    {
        int pct = Math.Clamp(percent, 0, 100);
        return SetDdc(entry, h => SetMonitorBrightness(h, FromPercent(pct, entry.Min, entry.Max)), out error);
    }

    /// <summary>Sets contrast (0..100) on an external DDC/CI monitor. Slow: call on a background thread.</summary>
    public static bool SetContrast(Entry entry, int percent, out Exception error)
    {
        if (entry.Contrast < 0)
        {
            error = new InvalidOperationException("Contrast is not available for this display.");
            return false;
        }
        return SetDdc(entry, h => SetMonitorContrast(h, FromPercent(Math.Clamp(percent, 0, 100), entry.CMin, entry.CMax)), out error);
    }

    static bool SetDdc(Entry entry, Func<IntPtr, bool> apply, out Exception error)
    {
        error = null;
        try
        {
            bool found = false;
            bool ok = false;
            Exception innerErr = null;

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (!GetMonitorInfoW(hMonitor, ref mi) || !string.Equals(mi.szDevice, entry.DeviceName, StringComparison.OrdinalIgnoreCase))
                    return true;

                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
                    return true;

                var pms = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, pms))
                    return true;

                try
                {
                    if (entry.PhysicalIndex >= 0 && entry.PhysicalIndex < count)
                    {
                        found = true;
                        ok = apply(pms[entry.PhysicalIndex].hPhysicalMonitor);
                        if (!ok)
                            innerErr = new Win32Exception(Marshal.GetLastWin32Error());
                    }
                }
                finally
                {
                    DestroyPhysicalMonitors(count, pms);
                }

                return !found;
            }, IntPtr.Zero);

            if (!found)
            {
                error = new InvalidOperationException($"Monitor not found: {entry.DeviceName}");
                return false;
            }

            error = innerErr;
            return ok;
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
    }
}
