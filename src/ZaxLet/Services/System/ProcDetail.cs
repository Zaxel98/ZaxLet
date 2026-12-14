using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace ZaxLet;

public sealed record ProcInfo(
    string CommandLine,
    string User,
    string Company,
    string Description,
    string Version,
    string Priority,
    bool? Elevated);

public static class ProcDetail
{
    const uint ProcessQueryLimitedInformation = 0x1000;
    const uint TokenQuery = 0x0008;
    const int ProcessCommandLineInformation = 60;
    const int TokenElevation = 20;

    const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    const int StatusBufferOverflow = unchecked((int)0x80000005);
    const int StatusBufferTooSmall = unchecked((int)0xC0000023);

    const uint GwOwner = 4;
    const int GwlExStyle = -20;
    const long WsExToolWindow = 0x00000080L;
    const uint DwmwaCloaked = 14;
    const uint GaRoot = 2;

    const uint IdlePriorityClass = 0x00000040;
    const uint BelowNormalPriorityClass = 0x00004000;
    const uint NormalPriorityClass = 0x00000020;
    const uint AboveNormalPriorityClass = 0x00008000;
    const uint HighPriorityClass = 0x00000080;
    const uint RealtimePriorityClass = 0x00000100;

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint GetPriorityClass(IntPtr hProcess);

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        IntPtr processInformation,
        int processInformationLength,
        out int returnLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        out uint tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassNameW(IntPtr hWnd, char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, uint dwAttribute, out int pvAttribute, int cbAttribute);

    public static ProcInfo Get(int pid, string path)
    {
        string cmdLine = string.Empty;
        string user = string.Empty;
        string company = string.Empty;
        string description = string.Empty;
        string version = string.Empty;
        string priority = string.Empty;
        bool? elevated = null;

        if (pid > 0)
        {
            IntPtr hProc = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    cmdLine = ReadCommandLine(hProc);
                    priority = FormatPriority(GetPriorityClass(hProc));

                    if (OpenProcessToken(hProc, TokenQuery, out IntPtr hToken) && hToken != IntPtr.Zero)
                    {
                        try
                        {
                            user = ReadTokenUser(hToken);
                            if (GetTokenInformation(hToken, TokenElevation, out uint elev, sizeof(uint), out _))
                                elevated = elev != 0;
                        }
                        finally
                        {
                            CloseHandle(hToken);
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    CloseHandle(hProc);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            try
            {
                if (File.Exists(path))
                {
                    var fvi = FileVersionInfo.GetVersionInfo(path);
                    company = fvi.CompanyName?.Trim() ?? string.Empty;
                    description = fvi.FileDescription?.Trim() ?? string.Empty;
                    version = fvi.FileVersion?.Trim() ?? string.Empty;
                }
            }
            catch
            {
            }
        }

        return new ProcInfo(cmdLine, user, company, description, version, priority, elevated);
    }

    public static HashSet<int> WindowedPids()
    {
        var pids = new HashSet<int>();
        try
        {
            var classBuf = new char[256];
            EnumWindows((hwnd, _) =>
            {
                try
                {
                    if (!IsWindowVisible(hwnd)) return true;
                    if (GetWindow(hwnd, GwOwner) != IntPtr.Zero) return true;
                    if ((GetWindowExStyle(hwnd) & WsExToolWindow) != 0) return true;
                    if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                        return true;
                    if (GetWindowTextLengthW(hwnd) <= 0) return true;

                    GetWindowThreadProcessId(hwnd, out uint pid);
                    if (pid != 0)
                        pids.Add((int)pid);

                    int clsLen = GetClassNameW(hwnd, classBuf, classBuf.Length);
                    if (clsLen > 0 && classBuf.AsSpan(0, clsLen).SequenceEqual("ApplicationFrameWindow"))
                    {
                        EnumChildWindows(hwnd, (child, _) =>
                        {
                            int cLen = GetClassNameW(child, classBuf, classBuf.Length);
                            if (cLen > 0 && classBuf.AsSpan(0, cLen).SequenceEqual("Windows.UI.Core.CoreWindow"))
                            {
                                GetWindowThreadProcessId(child, out uint childPid);
                                if (childPid != 0 && childPid != pid)
                                    pids.Add((int)childPid);
                            }
                            return true;
                        }, IntPtr.Zero);
                    }
                }
                catch
                {
                }
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
        }
        return pids;
    }

    public static int PidUnderCursor()
    {
        try
        {
            if (!GetCursorPos(out POINT pt)) return 0;
            IntPtr hwnd = WindowFromPoint(pt);
            if (hwnd == IntPtr.Zero) return 0;

            IntPtr root = GetAncestor(hwnd, GaRoot);
            if (root != IntPtr.Zero)
                hwnd = root;

            GetWindowThreadProcessId(hwnd, out uint pid);
            return (int)pid;
        }
        catch
        {
            return 0;
        }
    }

    static string ReadCommandLine(IntPtr hProc)
    {
        int status = NtQueryInformationProcess(hProc, ProcessCommandLineInformation, IntPtr.Zero, 0, out int len);
        if (len <= 0 || (status != StatusInfoLengthMismatch && status != StatusBufferTooSmall && status != StatusBufferOverflow))
            return string.Empty;

        IntPtr buf = Marshal.AllocHGlobal(len);
        try
        {
            status = NtQueryInformationProcess(hProc, ProcessCommandLineInformation, buf, len, out len);
            if (status != 0) return string.Empty;

            int strBytes = (ushort)Marshal.ReadInt16(buf, 0);
            IntPtr strPtr = Marshal.ReadIntPtr(buf, IntPtr.Size == 8 ? 8 : 4);
            if (strBytes <= 0 || strPtr == IntPtr.Zero) return string.Empty;

            return Marshal.PtrToStringUni(strPtr, strBytes / 2) ?? string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    static string ReadTokenUser(IntPtr hToken)
    {
        try
        {
            using var id = new WindowsIdentity(hToken);
            return id.Name ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    static long GetWindowExStyle(IntPtr hwnd)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, GwlExStyle).ToInt64()
            : GetWindowLong32(hwnd, GwlExStyle);
    }

    static string FormatPriority(uint cls) => cls switch
    {
        IdlePriorityClass => "Idle",
        BelowNormalPriorityClass => "Below Normal",
        NormalPriorityClass => "Normal",
        AboveNormalPriorityClass => "Above Normal",
        HighPriorityClass => "High",
        RealtimePriorityClass => "Realtime",
        _ => string.Empty
    };
}
