using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

namespace ZaxLet;

/// <summary>File lock finder (Windows Restart Manager) and listening TCP port inspector/killer.</summary>
public static class PortLockTools
{
    public sealed record LockProc(int Pid, string Name, string AppName, DateTime? StartTimeUtc = null);
    public sealed record PortEntry(int Port, string LocalAddr, int Pid, string ProcessName, DateTime? StartTimeUtc = null);

    static readonly HashSet<string> SystemProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "idle", "system", "registry", "memcompression", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "fontdrvhost", "dwm"
    };

    const int RmSessionKeyLen = 32;
    const int ErrorMoreData = 234;

    [StructLayout(LayoutKind.Sequential)]
    struct RmUniqueProcess
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct RmProcessInfo
    {
        public RmUniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames, uint nApplications, IntPtr rgApplications, uint nServices, string[] rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo, [In, Out] RmProcessInfo[] rgAffectedApps, ref uint lpdwRebootReasons);

    [StructLayout(LayoutKind.Sequential)]
    struct MibTcpRowOwnerPid
    {
        public uint dwState, dwLocalAddr, dwLocalPort, dwRemoteAddr, dwRemotePort, dwOwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved);

    public static List<LockProc> FindLockers(string path)
    {
        var result = new List<LockProc>();
        if (string.IsNullOrWhiteSpace(path)) return result;

        string[] targets;
        if (Directory.Exists(path))
            targets = Directory.EnumerateFiles(path, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }).Take(32).ToArray();
        else if (File.Exists(path))
            targets = new[] { path };
        else
            return result;

        if (targets.Length == 0) return result;

        uint handle = 0;
        var key = Guid.NewGuid().ToString("N")[..RmSessionKeyLen];
        if (RmStartSession(out handle, 0, key) != 0) return result;
        try
        {
            if (RmRegisterResources(handle, (uint)targets.Length, targets, 0, IntPtr.Zero, 0, null) != 0) return result;
            uint needed = 0, count = 0, reason = 0;
            int rc = RmGetList(handle, out needed, ref count, null, ref reason);
            if (rc == ErrorMoreData && needed > 0)
            {
                var arr = new RmProcessInfo[needed];
                count = needed;
                rc = RmGetList(handle, out needed, ref count, arr, ref reason);
                if (rc == 0)
                {
                    var seen = new HashSet<int>();
                    for (int i = 0; i < count; i++)
                    {
                        int pid = arr[i].Process.dwProcessId;
                        if (!seen.Add(pid)) continue;
                        var (name, startUtc) = SafeProcInfo(pid);
                        result.Add(new LockProc(pid, name, arr[i].strAppName ?? "", startUtc));
                    }
                }
            }
        }
        finally { RmEndSession(handle); }
        return result;
    }

    public static List<PortEntry> ListListeningPorts()
    {
        var list = new List<PortEntry>();
        int len = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref len, true, 2, 3, 0);   // AF_INET = 2, TCP_TABLE_OWNER_PID_LISTENER = 3
        if (len <= 0) return list;

        IntPtr buf = Marshal.AllocHGlobal(len);
        try
        {
            if (GetExtendedTcpTable(buf, ref len, true, 2, 3, 0) != 0) return list;
            int count = Marshal.ReadInt32(buf);
            int rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();
            IntPtr ptr = IntPtr.Add(buf, 4);
            var seen = new HashSet<(int Port, int Pid)>();
            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(ptr);
                ptr = IntPtr.Add(ptr, rowSize);
                int port = (ushort)IPAddress.NetworkToHostOrder((short)row.dwLocalPort);
                int pid = (int)row.dwOwningPid;
                if (!seen.Add((port, pid))) continue;
                var addr = new IPAddress(row.dwLocalAddr).ToString();
                var (name, startUtc) = SafeProcInfo(pid);
                list.Add(new PortEntry(port, addr, pid, name, startUtc));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list.OrderBy(p => p.Port).ToList();
    }

    public static List<PortEntry> FilterPorts(IEnumerable<PortEntry> items, string query)
    {
        if (items == null) return new List<PortEntry>();
        var q = (query ?? "").Trim();
        if (q.Length == 0) return items.ToList();
        return items.Where(x =>
            x.Port.ToString().Contains(q, StringComparison.OrdinalIgnoreCase)
            || x.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || x.Pid.ToString().Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static bool IsSystemProcess(int pid, string name = null)
    {
        if (pid <= 4 || pid == Environment.ProcessId) return true;
        if (string.IsNullOrWhiteSpace(name)) return false;
        var clean = Path.GetFileNameWithoutExtension(name.Trim());
        return SystemProcessNames.Contains(clean);
    }

    public static (bool Ok, string Msg) KillProcess(int pid, string expectedName = null, DateTime? expectedStartTimeUtc = null)
    {
        if (IsSystemProcess(pid, expectedName))
            return (false, "Proses sistem atau ZaxLet tidak boleh dimatikan");
        try
        {
            using var p = Process.GetProcessById(pid);
            if (IsSystemProcess(pid, p.ProcessName))
                return (false, "Proses sistem atau ZaxLet tidak boleh dimatikan");
            if (!string.IsNullOrWhiteSpace(expectedName)
                && !string.Equals(p.ProcessName, expectedName, StringComparison.OrdinalIgnoreCase))
                return (false, $"PID {pid} sekarang dipakai proses lain ({p.ProcessName}), daftar sudah usang");
            if (expectedStartTimeUtc.HasValue)
            {
                try
                {
                    if (Math.Abs((p.StartTime.ToUniversalTime() - expectedStartTimeUtc.Value).TotalSeconds) > 1)
                        return (false, $"PID {pid} sekarang dipakai proses lain ({p.ProcessName}), daftar sudah usang");
                }
                catch
                {
                    return (false, $"Identitas proses {p.ProcessName} (PID {pid}) tidak dapat diverifikasi, muat ulang daftar");
                }
            }
            try
            {
                p.Kill(true);
                p.WaitForExit(2000);
                return (true, $"Proses {p.ProcessName} (PID {pid}) dimatikan");
            }
            catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException)
            {
                using var elev = Process.Start(new ProcessStartInfo("taskkill", $"/F /T /PID {pid}")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
                elev?.WaitForExit(5000);
                return elev?.ExitCode == 0 ? (true, $"Proses {p.ProcessName} (PID {pid}) dimatikan (Admin)") : (false, "Gagal mematikan proses");
            }
        }
        catch (ArgumentException) { return (false, $"Proses {pid} sudah tidak berjalan"); }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public static (bool Ok, string Msg) UnlockAndDelete(string path, IReadOnlyList<LockProc> confirmedLockers = null)
    {
        var lockers = confirmedLockers ?? Array.Empty<LockProc>();
        foreach (var l in lockers)
        {
            var res = KillProcess(l.Pid, l.Name, l.StartTimeUtc);
            if (!res.Ok) return res;
        }
        if (lockers.Count > 0) Thread.Sleep(250);
        return DiskAnalyzer.DeleteToRecycleBin(path);
    }

    static (string Name, DateTime? StartTimeUtc) SafeProcInfo(int pid)
    {
        if (pid <= 0) return ("System", null);
        try
        {
            using var p = Process.GetProcessById(pid);
            DateTime? start = null;
            try { start = p.StartTime.ToUniversalTime(); } catch { }
            return (p.ProcessName, start);
        }
        catch { return ("PID " + pid, null); }
    }
}
