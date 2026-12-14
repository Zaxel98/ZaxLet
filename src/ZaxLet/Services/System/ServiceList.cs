using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace ZaxLet;

public sealed record ServiceRow(
    string Name,
    string DisplayName,
    string State,
    int Pid,
    string StartType,
    string Description = "",
    string BinaryPath = "");

/// <summary>Lists and controls Windows services via advapi32.dll P/Invoke with elevated sc.exe fallback.</summary>
public static class ServiceList
{
    const uint SC_MANAGER_CONNECT = 0x0001;
    const uint SC_MANAGER_ENUMERATE_SERVICE = 0x0004;

    const uint SERVICE_QUERY_CONFIG = 0x0001;
    const uint SERVICE_QUERY_STATUS = 0x0004;
    const uint SERVICE_START = 0x0010;
    const uint SERVICE_STOP = 0x0020;
    const uint SERVICE_CONFIG_DESCRIPTION = 1;

    static readonly ConcurrentDictionary<string, string> DescriptionCache = new(StringComparer.OrdinalIgnoreCase);

    const int SC_ENUM_PROCESS_INFO = 0;
    const uint SERVICE_WIN32 = 0x00000030;
    const uint SERVICE_STATE_ALL = 0x00000003;

    const uint SERVICE_CONTROL_STOP = 0x00000001;

    const uint SERVICE_STOPPED = 1;
    const uint SERVICE_START_PENDING = 2;
    const uint SERVICE_STOP_PENDING = 3;
    const uint SERVICE_RUNNING = 4;
    const uint SERVICE_CONTINUE_PENDING = 5;
    const uint SERVICE_PAUSE_PENDING = 6;
    const uint SERVICE_PAUSED = 7;

    const int ERROR_ACCESS_DENIED = 5;
    const int ERROR_MORE_DATA = 234;
    const int ERROR_SERVICE_ALREADY_RUNNING = 1056;
    const int ERROR_SERVICE_NOT_ACTIVE = 1062;
    const int ERROR_CANCELLED = 1223;

    [StructLayout(LayoutKind.Sequential)]
    struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SERVICE_STATUS_PROCESS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
        public uint dwProcessId;
        public uint dwServiceFlags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ENUM_SERVICE_STATUS_PROCESSW
    {
        public IntPtr lpServiceName;
        public IntPtr lpDisplayName;
        public SERVICE_STATUS_PROCESS ServiceStatusProcess;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct QUERY_SERVICE_CONFIGW
    {
        public uint dwServiceType;
        public uint dwStartType;
        public uint dwErrorControl;
        public IntPtr lpBinaryPathName;
        public IntPtr lpLoadOrderGroup;
        public uint dwTagId;
        public IntPtr lpDependencies;
        public IntPtr lpServiceStartName;
        public IntPtr lpDisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SERVICE_DESCRIPTIONW
    {
        public IntPtr lpDescription;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr OpenSCManagerW(string lpMachineName, string lpDatabaseName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr OpenServiceW(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool CloseServiceHandle(IntPtr hSCObject);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool EnumServicesStatusExW(
        IntPtr hSCManager,
        int infoLevel,
        uint dwServiceType,
        uint dwServiceState,
        IntPtr lpServices,
        uint cbBufSize,
        out uint pcbBytesNeeded,
        out uint lpServicesReturned,
        ref uint lpResumeHandle,
        string pszGroupName);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryServiceConfigW(
        IntPtr hService,
        IntPtr lpServiceConfig,
        uint cbBufSize,
        out uint pcbBytesNeeded);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryServiceConfig2W(
        IntPtr hService,
        uint dwInfoLevel,
        IntPtr lpBuffer,
        uint cbBufSize,
        out uint pcbBytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool QueryServiceStatus(IntPtr hService, out SERVICE_STATUS lpServiceStatus);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool StartServiceW(IntPtr hService, uint dwNumServiceArgs, IntPtr lpServiceArgVectors);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool ControlService(IntPtr hService, uint dwControl, out SERVICE_STATUS lpServiceStatus);

    public static List<ServiceRow> List()
    {
        var result = new List<ServiceRow>();
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT | SC_MANAGER_ENUMERATE_SERVICE);
        if (scm == IntPtr.Zero) return result;

        IntPtr enumBuf = IntPtr.Zero;
        IntPtr cfgBuf = IntPtr.Zero;
        uint cfgBufSize = 0;

        try
        {
            uint bytesNeeded = 0;
            uint count = 0;
            uint resume = 0;

            EnumServicesStatusExW(
                scm, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_STATE_ALL,
                IntPtr.Zero, 0, out bytesNeeded, out count, ref resume, null);

            if (bytesNeeded == 0) return result;

            uint enumBufSize = bytesNeeded;
            enumBuf = Marshal.AllocHGlobal((int)enumBufSize);
            resume = 0;

            bool ok = EnumServicesStatusExW(
                scm, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_STATE_ALL,
                enumBuf, enumBufSize, out bytesNeeded, out count, ref resume, null);

            if (!ok && Marshal.GetLastWin32Error() == ERROR_MORE_DATA && bytesNeeded > enumBufSize)
            {
                Marshal.FreeHGlobal(enumBuf);
                enumBufSize = bytesNeeded;
                enumBuf = Marshal.AllocHGlobal((int)enumBufSize);
                resume = 0;
                ok = EnumServicesStatusExW(
                    scm, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_STATE_ALL,
                    enumBuf, enumBufSize, out bytesNeeded, out count, ref resume, null);
            }

            if (!ok && count == 0) return result;

            int structSize = Marshal.SizeOf<ENUM_SERVICE_STATUS_PROCESSW>();
            for (int i = 0; i < count; i++)
            {
                IntPtr itemPtr = IntPtr.Add(enumBuf, i * structSize);
                var item = Marshal.PtrToStructure<ENUM_SERVICE_STATUS_PROCESSW>(itemPtr);
                string svcName = Marshal.PtrToStringUni(item.lpServiceName) ?? "";
                string dispName = Marshal.PtrToStringUni(item.lpDisplayName) ?? svcName;
                string state = MapState(item.ServiceStatusProcess.dwCurrentState);
                int pid = (int)item.ServiceStatusProcess.dwProcessId;
                var (startType, desc, binPath) = QueryServiceDetails(scm, svcName, ref cfgBuf, ref cfgBufSize);
                result.Add(new ServiceRow(svcName, dispName, state, pid, startType, desc, binPath));
            }
        }
        finally
        {
            if (cfgBuf != IntPtr.Zero) Marshal.FreeHGlobal(cfgBuf);
            if (enumBuf != IntPtr.Zero) Marshal.FreeHGlobal(enumBuf);
            CloseServiceHandle(scm);
        }

        return result;
    }

    public static (bool Ok, string Msg) Control(string name, string verb)
    {
        if (string.IsNullOrWhiteSpace(name))
            return (false, "Nama layanan tidak valid.");

        string op = verb?.Trim().ToLowerInvariant();
        if (op != "start" && op != "stop" && op != "restart")
            return (false, "Perintah layanan tidak valid.");

        var match = List().FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (match == null)
            return (false, "Layanan tidak ditemukan.");

        string svcName = match.Name;

        uint access = op switch
        {
            "start" => SERVICE_START | SERVICE_QUERY_STATUS,
            "stop" => SERVICE_STOP | SERVICE_QUERY_STATUS,
            _ => SERVICE_STOP | SERVICE_START | SERVICE_QUERY_STATUS
        };

        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == ERROR_ACCESS_DENIED)
                return ControlElevated(svcName, op);
            return (false, "Gagal membuka Service Control Manager.");
        }

        IntPtr svc = IntPtr.Zero;
        try
        {
            svc = OpenServiceW(scm, svcName, access);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == ERROR_ACCESS_DENIED)
                    return ControlElevated(svcName, op);
                return (false, "Gagal membuka layanan.");
            }

            if (op == "start")
                return TryStartDirect(svc, svcName);
            if (op == "stop")
                return TryStopDirect(svc, svcName);

            // restart = stop, wait until stopped, start
            var stopRes = TryStopDirect(svc, svcName);
            if (!stopRes.Ok) return stopRes;
            if (!WaitUntilStopped(svc, 20000))
                return (false, "Layanan belum berhenti tepat waktu.");
            return TryStartDirect(svc, svcName);
        }
        finally
        {
            if (svc != IntPtr.Zero) CloseServiceHandle(svc);
            CloseServiceHandle(scm);
        }
    }

    static (bool Ok, string Msg) TryStartDirect(IntPtr svc, string svcName)
    {
        if (StartServiceW(svc, 0, IntPtr.Zero))
            return (true, "Layanan berhasil dijalankan.");

        int err = Marshal.GetLastWin32Error();
        if (err == ERROR_SERVICE_ALREADY_RUNNING)
            return (true, "Layanan sudah berjalan.");
        if (err == ERROR_ACCESS_DENIED)
            return ControlElevated(svcName, "start");
        return (false, "Gagal menjalankan layanan.");
    }

    static (bool Ok, string Msg) TryStopDirect(IntPtr svc, string svcName)
    {
        if (ControlService(svc, SERVICE_CONTROL_STOP, out _))
            return (true, "Layanan berhasil dihentikan.");

        int err = Marshal.GetLastWin32Error();
        if (err == ERROR_SERVICE_NOT_ACTIVE)
            return (true, "Layanan sudah berhenti.");
        if (err == ERROR_ACCESS_DENIED)
            return ControlElevated(svcName, "stop");
        return (false, "Gagal menghentikan layanan.");
    }

    static (bool Ok, string Msg) ControlElevated(string svcName, string op)
    {
        if (op == "restart")
        {
            var (stopOk, stopMsg) = RunElevatedSc("stop", svcName);
            if (!stopOk) return (false, stopMsg);
            if (!WaitUntilStoppedByName(svcName, 20000))
                return (false, "Layanan belum berhenti tepat waktu.");
            var (startOk, startMsg) = RunElevatedSc("start", svcName);
            return startOk ? (true, "Layanan berhasil dimulai ulang.") : (false, startMsg);
        }

        var (ok, msg) = RunElevatedSc(op, svcName);
        if (!ok) return (false, msg);
        return (true, op == "start" ? "Layanan berhasil dijalankan." : "Layanan berhasil dihentikan.");
    }

    static (bool Ok, string Msg) RunElevatedSc(string verb, string svcName)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = System.IO.Path.Combine(Environment.SystemDirectory, "sc.exe"),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            psi.ArgumentList.Add(verb);
            psi.ArgumentList.Add(svcName);

            using var proc = Process.Start(psi);
            if (proc == null) return (false, "Gagal menjalankan sc.exe.");
            if (!proc.WaitForExit(20000)) return (false, "Proses sc.exe kehabisan waktu.");

            // sc.exe returns 1062 when already stopped or 1056 when already running
            if (proc.ExitCode == 0 ||
                (verb == "stop" && proc.ExitCode == ERROR_SERVICE_NOT_ACTIVE) ||
                (verb == "start" && proc.ExitCode == ERROR_SERVICE_ALREADY_RUNNING))
                return (true, "Berhasil.");

            return (false, "Perintah sc.exe gagal.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            return (false, "Izin administrator dibatalkan.");
        }
        catch
        {
            return (false, "Gagal menjalankan sc.exe.");
        }
    }

    static bool WaitUntilStopped(IntPtr svc, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (QueryServiceStatus(svc, out var st) && st.dwCurrentState == SERVICE_STOPPED)
                return true;
            Thread.Sleep(250);
        }
        return QueryServiceStatus(svc, out var finalSt) && finalSt.dwCurrentState == SERVICE_STOPPED;
    }

    static bool WaitUntilStoppedByName(string svcName, int timeoutMs)
    {
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return false;
        IntPtr svc = IntPtr.Zero;
        try
        {
            svc = OpenServiceW(scm, svcName, SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return false;
            return WaitUntilStopped(svc, timeoutMs);
        }
        finally
        {
            if (svc != IntPtr.Zero) CloseServiceHandle(svc);
            CloseServiceHandle(scm);
        }
    }

    static (string StartType, string Description, string BinaryPath) QueryServiceDetails(
        IntPtr scm, string svcName, ref IntPtr cfgBuf, ref uint cfgBufSize)
    {
        IntPtr svc = OpenServiceW(scm, svcName, SERVICE_QUERY_CONFIG);
        if (svc == IntPtr.Zero) return ("", "", "");
        try
        {
            string startType = "";
            string binPath = "";
            QueryServiceConfigW(svc, cfgBuf, cfgBufSize, out uint needed);
            if (needed > cfgBufSize)
            {
                if (cfgBuf != IntPtr.Zero) Marshal.FreeHGlobal(cfgBuf);
                cfgBufSize = needed;
                cfgBuf = Marshal.AllocHGlobal((int)cfgBufSize);
            }
            if (cfgBuf != IntPtr.Zero && QueryServiceConfigW(svc, cfgBuf, cfgBufSize, out _))
            {
                var cfg = Marshal.PtrToStructure<QUERY_SERVICE_CONFIGW>(cfgBuf);
                startType = cfg.dwStartType switch
                {
                    0 => "Boot",
                    1 => "System",
                    2 => "Auto",
                    3 => "Manual",
                    4 => "Disabled",
                    _ => ""
                };
                if (cfg.lpBinaryPathName != IntPtr.Zero)
                    binPath = ExtractExePath(Marshal.PtrToStringUni(cfg.lpBinaryPathName));
            }

            if (!DescriptionCache.TryGetValue(svcName, out string desc))
            {
                desc = ReadDescription(svc, ref cfgBuf, ref cfgBufSize);
                DescriptionCache.TryAdd(svcName, desc);
            }
            return (startType, desc, binPath);
        }
        finally
        {
            CloseServiceHandle(svc);
        }
    }

    static string ReadDescription(IntPtr svc, ref IntPtr cfgBuf, ref uint cfgBufSize)
    {
        QueryServiceConfig2W(svc, SERVICE_CONFIG_DESCRIPTION, cfgBuf, cfgBufSize, out uint needed);
        if (needed > cfgBufSize)
        {
            if (cfgBuf != IntPtr.Zero) Marshal.FreeHGlobal(cfgBuf);
            cfgBufSize = needed;
            cfgBuf = Marshal.AllocHGlobal((int)cfgBufSize);
        }
        if (cfgBuf == IntPtr.Zero || !QueryServiceConfig2W(svc, SERVICE_CONFIG_DESCRIPTION, cfgBuf, cfgBufSize, out _))
            return "";

        var descStruct = Marshal.PtrToStructure<SERVICE_DESCRIPTIONW>(cfgBuf);
        return descStruct.lpDescription != IntPtr.Zero
            ? (Marshal.PtrToStringUni(descStruct.lpDescription) ?? "").Trim()
            : "";
    }

    static string ExtractExePath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = Environment.ExpandEnvironmentVariables(raw.Trim());
        if (s.StartsWith(@"\??\", StringComparison.Ordinal))
            s = s[4..];
        if (s.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            s = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), s[12..]);

        string candidate;
        if (s.StartsWith('"'))
        {
            int end = s.IndexOf('"', 1);
            candidate = end > 1 ? s[1..end] : s.Trim('"');
        }
        else
        {
            int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx >= 0)
            {
                int end = exeIdx + 4;
                candidate = (end == s.Length || char.IsWhiteSpace(s[end])) ? s[..end] : s;
            }
            else
            {
                int sp = s.IndexOf(' ');
                candidate = sp > 0 ? s[..sp] : s;
            }
        }
        return File.Exists(candidate) ? candidate : "";
    }

    static string MapState(uint state) => state switch
    {
        SERVICE_RUNNING => "Running",
        SERVICE_STOPPED => "Stopped",
        SERVICE_PAUSED => "Paused",
        SERVICE_START_PENDING or SERVICE_STOP_PENDING or SERVICE_CONTINUE_PENDING or SERVICE_PAUSE_PENDING => "Pending",
        _ => "Stopped"
    };
}
