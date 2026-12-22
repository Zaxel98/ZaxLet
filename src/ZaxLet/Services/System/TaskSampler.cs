using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ZaxLet;

public sealed record ProcRow(
    int Pid,
    int ParentPid,
    string Name,
    string Path,
    double Cpu,
    long MemBytes,
    double DiskBps,
    double Gpu,
    int Threads,
    int Handles,
    bool Suspended,
    DateTime Started)
{
    public double DiskReadBps { get; init; }
    public double DiskWriteBps { get; init; }
}

public sealed class TaskSampler : IDisposable
{
    const int SystemProcessInformation = 5;
    const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    const uint ProcessQueryLimitedInformation = 0x1000;

    // SYSTEM_PROCESS_INFORMATION (x64) field offsets
    const int OffNextEntry = 0x000;
    const int OffThreadCount = 0x004;
    const int OffWorkingSetPrivate = 0x008;
    const int OffCreateTime = 0x020;
    const int OffUserTime = 0x028;
    const int OffKernelTime = 0x030;
    const int OffImageNameLen = 0x038;
    const int OffImageNameBuf = 0x040;
    const int OffPid = 0x050;
    const int OffParentPid = 0x058;
    const int OffHandleCount = 0x060;
    const int OffReadTransfer = 0x0E8;
    const int OffWriteTransfer = 0x0F0;
    const int SizeProcessInfo = 0x100;

    // SYSTEM_THREAD_INFORMATION (x64) field offsets
    const int OffThreadState = 0x44;
    const int OffWaitReason = 0x48;
    const int SizeThreadInfo = 0x50;
    const int StateWaiting = 5;
    const int WaitSuspended = 5;

    // declared here, not taken from Native: the test project cannot link Native.cs (WinForms types)
    [DllImport("ntdll.dll")]
    static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint flags, char[] exeName, ref int size);

    readonly record struct ProcKey(int Pid, long CreateTime);
    readonly record struct PrevSample(long CpuTicks, long ReadBytes, long WriteBytes);

    IntPtr _buf;
    int _bufSize = 512 * 1024;
    long _prevStamp;
    Dictionary<ProcKey, PrevSample> _prev = new();
    Dictionary<ProcKey, string> _pathCache = new();
    readonly PdhQuery _pdh;
    readonly int _gpuIdx;
    bool _disposed;

    public TaskSampler()
    {
        _buf = Marshal.AllocHGlobal(_bufSize);
        _pdh = new PdhQuery();
        _gpuIdx = _pdh.Add(@"\GPU Engine(*)\Utilization Percentage");
    }

    public List<ProcRow> Sample()
    {
        var rows = new List<ProcRow>();
        if (_disposed) return rows;

        int status = NtQuerySystemInformation(SystemProcessInformation, _buf, _bufSize, out int retLen);
        while (status == StatusInfoLengthMismatch)
        {
            int nextSize = retLen > _bufSize ? retLen + 65536 : _bufSize * 2;
            Marshal.FreeHGlobal(_buf);
            _buf = Marshal.AllocHGlobal(nextSize);
            _bufSize = nextSize;
            status = NtQuerySystemInformation(SystemProcessInformation, _buf, _bufSize, out retLen);
        }
        if (status != 0) return rows;

        long nowStamp = Stopwatch.GetTimestamp();
        double dt = _prevStamp != 0 ? (double)(nowStamp - _prevStamp) / Stopwatch.Frequency : 0.0;
        _prevStamp = nowStamp;

        Dictionary<int, double> gpuByPid = null;
        if (_gpuIdx >= 0 && _pdh.Collect())
        {
            gpuByPid = new Dictionary<int, double>();
            foreach (var (inst, val) in _pdh.Read(_gpuIdx))
            {
                if (double.IsNaN(val) || double.IsInfinity(val) || val <= 0) continue;
                int gpid = ParseGpuPid(inst);
                if (gpid <= 0) continue;
                double clamped = Math.Min(100.0, val);
                if (!gpuByPid.TryGetValue(gpid, out double cur) || clamped > cur)
                    gpuByPid[gpid] = clamped;
            }
        }

        var nextPrev = new Dictionary<ProcKey, PrevSample>();
        var nextPaths = new Dictionary<ProcKey, string>();
        double cpuDenom = dt > 0 ? 10_000_000.0 * dt * Environment.ProcessorCount : 0.0;

        IntPtr entry = _buf;
        while (true)
        {
            int nextOffset = Marshal.ReadInt32(entry, OffNextEntry);
            int pid = unchecked((int)Marshal.ReadIntPtr(entry, OffPid).ToInt64());

            if (pid != 0)
            {
                int ppid = unchecked((int)Marshal.ReadIntPtr(entry, OffParentPid).ToInt64());
                int threads = Marshal.ReadInt32(entry, OffThreadCount);
                int handles = Marshal.ReadInt32(entry, OffHandleCount);
                long memBytes = Math.Max(0L, Marshal.ReadInt64(entry, OffWorkingSetPrivate));
                long createTime = Marshal.ReadInt64(entry, OffCreateTime);
                long cpuTicks = Marshal.ReadInt64(entry, OffUserTime) + Marshal.ReadInt64(entry, OffKernelTime);
                long readBytes = Marshal.ReadInt64(entry, OffReadTransfer);
                long writeBytes = Marshal.ReadInt64(entry, OffWriteTransfer);

                string name = ReadImageName(entry, pid);
                var key = new ProcKey(pid, createTime);

                if (!nextPaths.TryGetValue(key, out string path))
                {
                    if (!_pathCache.TryGetValue(key, out path))
                        path = QueryPath(pid);
                    nextPaths[key] = path;
                }

                double cpu = 0.0;
                double diskReadBps = 0.0;
                double diskWriteBps = 0.0;
                if (dt > 0 && _prev.TryGetValue(key, out var prev))
                {
                    long dCpu = cpuTicks - prev.CpuTicks;
                    if (dCpu > 0 && cpuDenom > 0)
                        cpu = Math.Clamp((dCpu / cpuDenom) * 100.0, 0.0, 100.0);

                    long dRead = readBytes - prev.ReadBytes;
                    if (dRead > 0)
                        diskReadBps = dRead / dt;

                    long dWrite = writeBytes - prev.WriteBytes;
                    if (dWrite > 0)
                        diskWriteBps = dWrite / dt;
                }
                double diskBps = diskReadBps + diskWriteBps;
                nextPrev[key] = new PrevSample(cpuTicks, readBytes, writeBytes);

                bool suspended = IsAllThreadsSuspended(entry, nextOffset, threads);
                DateTime started = createTime > 0 ? SafeFromFileTime(createTime) : DateTime.MinValue;
                double gpu = gpuByPid != null && gpuByPid.TryGetValue(pid, out double g) ? g : 0.0;

                rows.Add(new ProcRow(
                    pid,
                    ppid,
                    name,
                    path,
                    cpu,
                    memBytes,
                    diskBps,
                    gpu,
                    threads,
                    handles,
                    suspended,
                    started)
                {
                    DiskReadBps = diskReadBps,
                    DiskWriteBps = diskWriteBps
                });
            }

            if (nextOffset == 0) break;
            entry = IntPtr.Add(entry, nextOffset);
        }

        _prev = nextPrev;
        _pathCache = nextPaths;
        return rows;
    }

    static string ReadImageName(IntPtr entry, int pid)
    {
        int lenBytes = (ushort)Marshal.ReadInt16(entry, OffImageNameLen);
        IntPtr ptr = Marshal.ReadIntPtr(entry, OffImageNameBuf);
        if (lenBytes <= 0 || ptr == IntPtr.Zero)
            return pid == 4 ? "System" : string.Empty;

        string raw = Marshal.PtrToStringUni(ptr, lenBytes / 2) ?? string.Empty;
        if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return raw.Substring(0, raw.Length - 4);
        return raw;
    }

    static bool IsAllThreadsSuspended(IntPtr entry, int nextOffset, int threads)
    {
        if (threads <= 0) return false;
        if (nextOffset != 0 && SizeProcessInfo + threads * SizeThreadInfo > nextOffset)
            return false;

        IntPtr t = IntPtr.Add(entry, SizeProcessInfo);
        for (int i = 0; i < threads; i++)
        {
            int state = Marshal.ReadInt32(t, OffThreadState);
            int reason = Marshal.ReadInt32(t, OffWaitReason);
            if (state != StateWaiting || reason != WaitSuspended)
                return false;
            t = IntPtr.Add(t, SizeThreadInfo);
        }
        return true;
    }

    static string QueryPath(int pid)
    {
        if (pid <= 4) return string.Empty;
        IntPtr h = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero) return string.Empty;
        try
        {
            var buf = new char[1024];
            int len = buf.Length;
            if (QueryFullProcessImageNameW(h, 0, buf, ref len) && len > 0)
                return new string(buf, 0, len);
            return string.Empty;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    static int ParseGpuPid(string inst)
    {
        if (string.IsNullOrEmpty(inst) || !inst.StartsWith("pid_", StringComparison.Ordinal))
            return 0;
        int end = inst.IndexOf('_', 4);
        if (end <= 4) return 0;
        return int.TryParse(inst.AsSpan(4, end - 4), out int pid) ? pid : 0;
    }

    static DateTime SafeFromFileTime(long fileTime)
    {
        try { return DateTime.FromFileTime(fileTime); }
        catch { return DateTime.MinValue; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_buf != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buf);
            _buf = IntPtr.Zero;
        }
        _pdh.Dispose();
    }
}

public static class TaskActions
{
    const uint ProcessTerminate = 0x0001;
    const uint ProcessSetInformation = 0x0200;
    const uint ProcessSuspendResume = 0x0800;
    const uint ProcessQueryLimitedInformation = 0x1000;
    const int ErrorAccessDenied = 5;
    const int ErrorCancelled = 1223;
    const string MsgPidReused = "Proses sudah berganti (PID dipakai ulang).";

    static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "csrss",
        "wininit",
        "winlogon",
        "smss",
        "services",
        "lsass"
    };

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetProcessTimes(IntPtr hProcess, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateProcess(IntPtr hProcess, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetPriorityClass(IntPtr hProcess, uint priorityClass);

    [DllImport("ntdll.dll")]
    static extern int NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll")]
    static extern int NtResumeProcess(IntPtr processHandle);

    public static bool IsProtected(int pid, string name)
    {
        if (pid <= 4 || pid == Environment.ProcessId)
            return true;
        if (string.IsNullOrWhiteSpace(name))
            return false;
        string clean = Path.GetFileNameWithoutExtension(name.Trim());
        return ProtectedNames.Contains(clean);
    }

    public static (bool Ok, string Msg) End(int pid, bool tree, DateTime? expectedStarted = null)
    {
        if (!TryCheckMutable(pid, expectedStarted, out string err))
            return (false, err);

        IntPtr h = OpenProcess(ProcessTerminate | ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero)
        {
            return Marshal.GetLastWin32Error() == ErrorAccessDenied
                ? EndElevated(pid, tree)
                : (false, "Proses tidak ditemukan.");
        }

        try
        {
            if (!HandleMatchesStart(h, expectedStarted))
                return (false, MsgPidReused);
            if (!tree)
                return TerminateProcess(h, 1)
                    ? (true, "Proses dihentikan.")
                    : (Marshal.GetLastWin32Error() == ErrorAccessDenied ? EndElevated(pid, tree) : (false, "Gagal menghentikan proses."));
            using var p = Process.GetProcessById(pid);
            p.Kill(true);
            return (true, "Pohon proses dihentikan.");
        }
        catch (ArgumentException)
        {
            return (false, "Proses tidak ditemukan.");
        }
        catch (Exception ex) when (ex is Win32Exception || ex is UnauthorizedAccessException)
        {
            return EndElevated(pid, tree);
        }
        catch
        {
            return (false, "Gagal menghentikan proses.");
        }
        finally
        {
            CloseHandle(h);
        }
    }

    public static (bool Ok, string Msg) Suspend(int pid, DateTime? expectedStarted = null)
    {
        if (!TryCheckMutable(pid, expectedStarted, out string err))
            return (false, err);

        IntPtr h = OpenProcess(ProcessSuspendResume | ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero)
            return (false, OpenProcessError());

        try
        {
            if (!HandleMatchesStart(h, expectedStarted))
                return (false, MsgPidReused);
            return NtSuspendProcess(h) == 0
                ? (true, "Proses ditangguhkan.")
                : (false, "Gagal menangguhkan proses.");
        }
        finally
        {
            CloseHandle(h);
        }
    }

    public static (bool Ok, string Msg) Resume(int pid, DateTime? expectedStarted = null)
    {
        if (!TryCheckMutable(pid, expectedStarted, out string err))
            return (false, err);

        IntPtr h = OpenProcess(ProcessSuspendResume | ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero)
            return (false, OpenProcessError());

        try
        {
            if (!HandleMatchesStart(h, expectedStarted))
                return (false, MsgPidReused);
            return NtResumeProcess(h) == 0
                ? (true, "Proses dilanjutkan.")
                : (false, "Gagal melanjutkan proses.");
        }
        finally
        {
            CloseHandle(h);
        }
    }

    public static (bool Ok, string Msg) SetPriority(int pid, ProcessPriorityClass cls, DateTime? expectedStarted = null)
    {
        IntPtr h = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero)
            return (false, OpenProcessError());

        try
        {
            if (!HandleMatchesStart(h, expectedStarted))
                return (false, MsgPidReused);
            return SetPriorityClass(h, (uint)cls)
                ? (true, "Prioritas proses diubah.")
                : (false, OpenProcessError());
        }
        finally
        {
            CloseHandle(h);
        }
    }

    public static List<int> Descendants(int pid, IReadOnlyList<ProcRow> rows)
    {
        var result = new List<int>();
        if (rows == null || rows.Count == 0) return result;

        var byPid = new Dictionary<int, ProcRow>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (!byPid.ContainsKey(r.Pid))
                byPid[r.Pid] = r;
        }

        if (!byPid.ContainsKey(pid)) return result;

        var children = new Dictionary<int, List<int>>();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Pid <= 0 || r.Pid == r.ParentPid) continue;
            if (!byPid.TryGetValue(r.ParentPid, out var parent)) continue;
            if (r.Started != DateTime.MinValue && parent.Started != DateTime.MinValue && r.Started < parent.Started)
                continue;

            if (!children.TryGetValue(r.ParentPid, out var list))
            {
                list = new List<int>();
                children[r.ParentPid] = list;
            }
            list.Add(r.Pid);
        }

        var visited = new HashSet<int> { pid };
        var queue = new Queue<int>();
        queue.Enqueue(pid);

        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (!children.TryGetValue(cur, out var kids)) continue;
            for (int i = 0; i < kids.Count; i++)
            {
                int childPid = kids[i];
                if (visited.Add(childPid))
                {
                    result.Add(childPid);
                    queue.Enqueue(childPid);
                }
            }
        }

        return result;
    }

    static bool HandleMatchesStart(IntPtr h, DateTime? expectedStarted)
    {
        if (expectedStarted is not { } exp || exp == DateTime.MinValue) return true;
        if (!GetProcessTimes(h, out long creationFt, out _, out _, out _)) return false;
        return Math.Abs((DateTime.FromFileTimeUtc(creationFt) - exp.ToUniversalTime()).TotalMilliseconds) < 1.0;
    }

    static bool TryCheckMutable(int pid, DateTime? expectedStarted, out string err)
    {
        if (pid <= 4 || pid == Environment.ProcessId)
        {
            err = "Proses sistem dilindungi.";
            return false;
        }

        if (expectedStarted is { } exp && exp != DateTime.MinValue)
        {
            IntPtr qh = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (qh == IntPtr.Zero)
            {
                err = Marshal.GetLastWin32Error() == ErrorAccessDenied ? "Akses ditolak." : "Proses tidak ditemukan.";
                return false;
            }
            try
            {
                if (!HandleMatchesStart(qh, exp))
                {
                    err = MsgPidReused;
                    return false;
                }
            }
            finally { CloseHandle(qh); }
        }

        try
        {
            using var p = Process.GetProcessById(pid);
            if (IsProtected(pid, p.ProcessName))
            {
                err = "Proses sistem dilindungi.";
                return false;
            }
            err = string.Empty;
            return true;
        }
        catch (ArgumentException)
        {
            err = "Proses tidak ditemukan.";
            return false;
        }
        catch
        {
            // Process exists but ProcessName may be inaccessible without elevation; allow caller to attempt action.
            err = string.Empty;
            return true;
        }
    }

    static (bool Ok, string Msg) EndElevated(int pid, bool tree)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), tree ? $"/F /T /PID {pid}" : $"/F /PID {pid}")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            CreateNoWindow = true
        };
        try
        {
            using var tk = Process.Start(psi);
            if (tk == null) return (false, "Gagal menjalankan taskkill.");
            tk.WaitForExit(10000);
            return tk.ExitCode == 0
                ? (true, tree ? "Pohon proses dihentikan (admin)." : "Proses dihentikan (admin).")
                : (false, "Gagal menghentikan proses.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return (false, "Izin admin dibatalkan.");
        }
        catch
        {
            return (false, "Gagal menghentikan proses.");
        }
    }

    static string OpenProcessError()
    {
        return Marshal.GetLastWin32Error() == ErrorAccessDenied
            ? "Akses ditolak."
            : "Proses tidak ditemukan.";
    }
}
