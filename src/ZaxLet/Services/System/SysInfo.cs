using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ZaxLet;

public sealed record DiskSpec(string Model, long Bytes, string Kind, string Letters);

public sealed record NicSpec(string Name, string Adapter, bool Wireless, long BitsPerSec, string Address);

public sealed record CpuDetailSpec(
    string Vendor,
    string Architecture,
    string Family,
    string Model,
    string Stepping,
    int Sockets,
    bool VirtualizationSupported,
    long L1CacheBytes,
    long L2CacheBytes,
    long L3CacheBytes,
    string InstructionSets);

public sealed record MachineSpec(
    string Cpu,
    int Cores,
    int Logical,
    double BaseGHz,
    long RamBytes,
    List<string> Gpus,
    List<DiskSpec> Disks,
    List<NicSpec> Nics,
    string Os,
    List<string> VirtualGpus = null,
    List<NicSpec> VirtualNics = null,
    CpuDetailSpec CpuDetail = null);

public sealed record LiveSys(
    int Processes,
    int Threads,
    int Handles,
    long CommittedBytes,
    long CommitLimitBytes,
    long CachedBytes,
    long PagedPoolBytes,
    long NonPagedPoolBytes,
    double CpuGHz,
    double DiskActivePct,
    double CpuKernelPct = 0,
    long MemPhysicalTotalBytes = 0,
    long MemPhysicalAvailBytes = 0,
    long MemStandbyBytes = -1,
    long MemModifiedBytes = -1,
    long MemFreeBytes = -1);

public sealed class SysInfo : IDisposable
{
    const int RelationProcessorCore = 0;
    const int RelationCache = 2;
    const int RelationProcessorPackage = 3;
    const int PfVirtFirmwareEnabled = 21;
    const int SystemProcessorPerformanceInformation = 8;
    const uint ErrorInsufficientBuffer = 122;
    const uint DisplayDeviceMirroringDriver = 0x00000008;

    const uint FileShareRead = 0x00000001;
    const uint FileShareWrite = 0x00000002;
    const uint OpenExisting = 3;
    static readonly IntPtr InvalidHandleValue = new(-1);

    const uint IoctlDiskGetDriveGeometryEx = 0x000700A0;
    const uint IoctlStorageGetDeviceNumber = 0x002D1080;
    const uint IoctlStorageQueryProperty = 0x002D1400;
    const uint FileDeviceDisk = 7;
    const int StorageDeviceProperty = 0;
    const int StorageDeviceSeekPenaltyProperty = 7;
    const int PropertyStandardQuery = 0;
    const int BusTypeUsb = 7;
    const int BusTypeNvme = 17;
    const int NcfVirtual = 0x01;
    const int NcfPhysical = 0x04;
    const string NetworkClassKeyPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICEW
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

    [StructLayout(LayoutKind.Sequential)]
    struct STORAGE_DEVICE_NUMBER
    {
        public uint DeviceType;
        public uint DeviceNumber;
        public uint PartitionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct STORAGE_PROPERTY_QUERY
    {
        public int PropertyId;
        public int QueryType;
        public int AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PERFORMANCE_INFORMATION
    {
        public int cb;
        public IntPtr CommitTotal;
        public IntPtr CommitLimit;
        public IntPtr CommitPeak;
        public IntPtr PhysicalTotal;
        public IntPtr PhysicalAvailable;
        public IntPtr SystemCache;
        public IntPtr KernelTotal;
        public IntPtr KernelPaged;
        public IntPtr KernelNonpaged;
        public IntPtr PageSize;
        public int HandleCount;
        public int ProcessCount;
        public int ThreadCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer, ref int returnedLength);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevicesW(string lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        int nInBufferSize,
        IntPtr lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        ref STORAGE_PROPERTY_QUERY lpInBuffer,
        int nInBufferSize,
        IntPtr lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        int nInBufferSize,
        out STORAGE_DEVICE_NUMBER lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [StructLayout(LayoutKind.Sequential)]
    struct ProcPerfInfo
    {
        public long Idle;
        public long Kernel;
        public long User;
        public long Dpc;
        public long Interrupt;
        public uint IntCount;
    }

    [DllImport("ntdll.dll")]
    static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);

    [DllImport("kernel32.dll")]
    static extern bool IsProcessorFeaturePresent(int processorFeature);

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, int cb);

    readonly PdhQuery _pdh;
    readonly int _cpuPerfIdx;
    readonly int _diskIdleIdx;
    readonly int _memStandbyCoreIdx;
    readonly int _memStandbyNormIdx;
    readonly int _memStandbyResIdx;
    readonly int _memModifiedIdx;
    readonly int _memFreeIdx;
    readonly double _baseGHz;
    ProcPerfInfo[] _prevProcPerf;
    bool _disposed;

    public SysInfo()
    {
        _pdh = new PdhQuery();
        _cpuPerfIdx = _pdh.Add(@"\Processor Information(_Total)\% Processor Performance");
        _diskIdleIdx = _pdh.Add(@"\PhysicalDisk(_Total)\% Idle Time");
        _memStandbyCoreIdx = _pdh.Add(@"\Memory\Standby Cache Core Bytes");
        _memStandbyNormIdx = _pdh.Add(@"\Memory\Standby Cache Normal Priority Bytes");
        _memStandbyResIdx = _pdh.Add(@"\Memory\Standby Cache Reserve Bytes");
        _memModifiedIdx = _pdh.Add(@"\Memory\Modified Page List Bytes");
        _memFreeIdx = _pdh.Add(@"\Memory\Free & Zero Page List Bytes");
        _pdh.Collect();
        _baseGHz = ReadBaseGHz();
    }

    public static MachineSpec Machine()
    {
        string cpu = ReadCpuName();
        double baseGHz = ReadBaseGHz();
        int cores = ReadPhysicalCores();
        int logical = Environment.ProcessorCount;
        long ramBytes = ReadRamBytes();
        var (gpus, virtualGpus) = ReadGpus();
        List<DiskSpec> disks = ReadDisks();
        var (nics, virtualNics) = ReadNics();
        string os = ReadOs();
        CpuDetailSpec cpuDetail = ReadCpuDetail();

        return new MachineSpec(cpu, cores, logical, baseGHz, ramBytes, gpus, disks, nics, os, virtualGpus, virtualNics, cpuDetail);
    }

    public LiveSys Live()
    {
        if (_disposed)
            return new LiveSys(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        int processes = 0, threads = 0, handles = 0;
        long committed = 0, commitLimit = 0, cached = 0, paged = 0, nonPaged = 0;
        long physTotal = 0, physAvail = 0;

        try
        {
            if (GetPerformanceInfo(out var pi, Marshal.SizeOf<PERFORMANCE_INFORMATION>()))
            {
                long pageSize = pi.PageSize.ToInt64();
                processes = pi.ProcessCount;
                threads = pi.ThreadCount;
                handles = pi.HandleCount;
                committed = pi.CommitTotal.ToInt64() * pageSize;
                commitLimit = pi.CommitLimit.ToInt64() * pageSize;
                cached = pi.SystemCache.ToInt64() * pageSize;
                paged = pi.KernelPaged.ToInt64() * pageSize;
                nonPaged = pi.KernelNonpaged.ToInt64() * pageSize;
                physTotal = pi.PhysicalTotal.ToInt64() * pageSize;
                physAvail = pi.PhysicalAvailable.ToInt64() * pageSize;
            }
        }
        catch
        {
        }

        double cpuGHz = 0.0;
        double diskActivePct = 0.0;
        long standbyBytes = -1, modifiedBytes = -1, freeBytes = -1;
        try
        {
            if (_pdh.Collect())
            {
                if (_cpuPerfIdx >= 0 && _baseGHz > 0)
                {
                    foreach (var (_, val) in _pdh.Read(_cpuPerfIdx))
                    {
                        if (!double.IsNaN(val) && !double.IsInfinity(val) && val > 0)
                        {
                            cpuGHz = _baseGHz * val / 100.0;
                            break;
                        }
                    }
                }

                if (_diskIdleIdx >= 0)
                {
                    foreach (var (_, val) in _pdh.Read(_diskIdleIdx))
                    {
                        if (!double.IsNaN(val) && !double.IsInfinity(val))
                        {
                            diskActivePct = Math.Clamp(100.0 - val, 0.0, 100.0);
                            break;
                        }
                    }
                }

                double? sc = ReadFirstPdh(_memStandbyCoreIdx);
                double? sn = ReadFirstPdh(_memStandbyNormIdx);
                double? sr = ReadFirstPdh(_memStandbyResIdx);
                if (sc is { } c && sn is { } n && sr is { } r)
                    standbyBytes = Math.Max(0L, (long)(c + n + r));

                if (ReadFirstPdh(_memModifiedIdx) is { } mod)
                    modifiedBytes = Math.Max(0L, (long)mod);

                if (ReadFirstPdh(_memFreeIdx) is { } fr)
                    freeBytes = Math.Max(0L, (long)fr);
            }
        }
        catch
        {
        }

        double cpuKernelPct = SampleKernelCpuPct();

        return new LiveSys(
            processes,
            threads,
            handles,
            committed,
            commitLimit,
            cached,
            paged,
            nonPaged,
            cpuGHz,
            diskActivePct,
            cpuKernelPct,
            physTotal,
            physAvail,
            standbyBytes,
            modifiedBytes,
            freeBytes);
    }

    double? ReadFirstPdh(int idx)
    {
        if (idx < 0) return null;
        foreach (var (_, val) in _pdh.Read(idx))
        {
            if (!double.IsNaN(val) && !double.IsInfinity(val) && val >= 0)
                return val;
        }
        return null;
    }

    double SampleKernelCpuPct()
    {
        int n = Environment.ProcessorCount;
        int sz = Marshal.SizeOf<ProcPerfInfo>();
        IntPtr buf = Marshal.AllocHGlobal(n * sz);
        try
        {
            if (NtQuerySystemInformation(SystemProcessorPerformanceInformation, buf, n * sz, out _) != 0)
                return 0.0;
            var cur = new ProcPerfInfo[n];
            for (int i = 0; i < n; i++)
                cur[i] = Marshal.PtrToStructure<ProcPerfInfo>(IntPtr.Add(buf, i * sz));

            double pct = 0.0;
            if (_prevProcPerf != null && _prevProcPerf.Length == n)
            {
                double kernelBusy = 0, all = 0;
                for (int i = 0; i < n; i++)
                {
                    double idle = cur[i].Idle - _prevProcPerf[i].Idle;
                    double kernel = cur[i].Kernel - _prevProcPerf[i].Kernel;
                    double total = (cur[i].Kernel + cur[i].User) - (_prevProcPerf[i].Kernel + _prevProcPerf[i].User);
                    kernelBusy += Math.Max(0.0, kernel - idle);
                    all += total;
                }
                if (all > 0) pct = Math.Clamp(kernelBusy / all * 100.0, 0.0, 100.0);
            }
            _prevProcPerf = cur;
            return pct;
        }
        catch
        {
            return 0.0;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    static string ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    static double ReadBaseGHz()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            object val = key?.GetValue("~MHz");
            if (val is int mhz && mhz > 0)
                return mhz / 1000.0;
        }
        catch
        {
        }
        return 0.0;
    }

    static int ReadPhysicalCores()
    {
        try
        {
            int len = 0;
            GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref len);
            if (len <= 0 || Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
                return Environment.ProcessorCount;

            IntPtr buf = Marshal.AllocHGlobal(len);
            try
            {
                if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buf, ref len))
                    return Environment.ProcessorCount;

                int count = 0;
                int offset = 0;
                while (offset + 8 <= len)
                {
                    int rel = Marshal.ReadInt32(buf, offset);
                    int size = Marshal.ReadInt32(buf, offset + 4);
                    if (size <= 0) break;
                    if (rel == RelationProcessorCore)
                        count++;
                    offset += size;
                }
                return count > 0 ? count : Environment.ProcessorCount;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch
        {
            return Environment.ProcessorCount;
        }
    }

    static CpuDetailSpec ReadCpuDetail()
    {
        string vendor = string.Empty;
        string family = string.Empty;
        string model = string.Empty;
        string stepping = string.Empty;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key != null)
            {
                vendor = (key.GetValue("VendorIdentifier") as string)?.Trim() ?? string.Empty;
                string ident = (key.GetValue("Identifier") as string)?.Trim() ?? string.Empty;
                var m = Regex.Match(ident, @"Family\s+(\d+)\s+Model\s+(\d+)\s+Stepping\s+(\d+)", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    family = m.Groups[1].Value;
                    model = m.Groups[2].Value;
                    stepping = m.Groups[3].Value;
                }
            }
        }
        catch
        {
        }

        int sockets = CountLogicalRelation(RelationProcessorPackage, 1);
        var (l1, l2, l3) = ReadCacheSizes();
        bool virt = false;
        // the firmware flag reads false once a hypervisor owns VT-x, so also check the CPUID hypervisor bit
        try { virt = IsProcessorFeaturePresent(PfVirtFirmwareEnabled) || (System.Runtime.Intrinsics.X86.X86Base.IsSupported && (System.Runtime.Intrinsics.X86.X86Base.CpuId(1, 0).Ecx & (1 << 31)) != 0); } catch { }

        return new CpuDetailSpec(
            vendor,
            RuntimeInformation.OSArchitecture.ToString(),
            family,
            model,
            stepping,
            sockets,
            virt,
            l1,
            l2,
            l3,
            ReadInstructionSets());
    }

    static int CountLogicalRelation(int relation, int fallback)
    {
        try
        {
            int len = 0;
            GetLogicalProcessorInformationEx(relation, IntPtr.Zero, ref len);
            if (len <= 0 || Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
                return fallback;

            IntPtr buf = Marshal.AllocHGlobal(len);
            try
            {
                if (!GetLogicalProcessorInformationEx(relation, buf, ref len))
                    return fallback;

                int count = 0, offset = 0;
                while (offset + 8 <= len)
                {
                    int rel = Marshal.ReadInt32(buf, offset);
                    int size = Marshal.ReadInt32(buf, offset + 4);
                    if (size <= 0) break;
                    if (rel == relation) count++;
                    offset += size;
                }
                return count > 0 ? count : fallback;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch
        {
            return fallback;
        }
    }

    static (long L1, long L2, long L3) ReadCacheSizes()
    {
        long l1 = 0, l2 = 0, l3 = 0;
        try
        {
            int len = 0;
            GetLogicalProcessorInformationEx(RelationCache, IntPtr.Zero, ref len);
            if (len <= 0 || Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
                return (0, 0, 0);

            IntPtr buf = Marshal.AllocHGlobal(len);
            try
            {
                if (!GetLogicalProcessorInformationEx(RelationCache, buf, ref len))
                    return (0, 0, 0);

                int offset = 0;
                while (offset + 8 <= len)
                {
                    int rel = Marshal.ReadInt32(buf, offset);
                    int size = Marshal.ReadInt32(buf, offset + 4);
                    if (size <= 0) break;
                    if (rel == RelationCache && offset + 20 <= len)
                    {
                        byte level = Marshal.ReadByte(buf, offset + 8);
                        long cacheBytes = (uint)Marshal.ReadInt32(buf, offset + 12);
                        if (level == 1) l1 += cacheBytes;
                        else if (level == 2) l2 += cacheBytes;
                        else if (level == 3) l3 += cacheBytes;
                    }
                    offset += size;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch
        {
        }
        return (l1, l2, l3);
    }

    static string ReadInstructionSets()
    {
        var list = new List<string>();
        if (X86Base.IsSupported)
        {
            if (Sse.IsSupported) list.Add("SSE");
            if (Sse2.IsSupported) list.Add("SSE2");
            if (Sse3.IsSupported) list.Add("SSE3");
            if (Ssse3.IsSupported) list.Add("SSSE3");
            if (Sse41.IsSupported) list.Add("SSE4.1");
            if (Sse42.IsSupported) list.Add("SSE4.2");
            if (Avx.IsSupported) list.Add("AVX");
            if (Avx2.IsSupported) list.Add("AVX2");
            if (Avx512F.IsSupported) list.Add("AVX-512");
            if (Fma.IsSupported) list.Add("FMA");
            if (System.Runtime.Intrinsics.X86.Aes.IsSupported) list.Add("AES-NI");
            if (Pclmulqdq.IsSupported) list.Add("PCLMULQDQ");
            if (Bmi1.IsSupported) list.Add("BMI1");
            if (Bmi2.IsSupported) list.Add("BMI2");
            if (Popcnt.IsSupported) list.Add("POPCNT");
            if (Lzcnt.IsSupported) list.Add("LZCNT");
        }
        else if (ArmBase.IsSupported)
        {
            list.Add("ARMv8");
            if (AdvSimd.IsSupported) list.Add("NEON");
            if (System.Runtime.Intrinsics.Arm.Aes.IsSupported) list.Add("AES");
            if (Crc32.IsSupported) list.Add("CRC32");
            if (Dp.IsSupported) list.Add("DotProd");
            if (Sha1.IsSupported) list.Add("SHA1");
            if (Sha256.IsSupported) list.Add("SHA256");
        }
        return string.Join(", ", list);
    }

    static long ReadRamBytes()
    {
        try
        {
            var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref ms))
                return (long)ms.ullTotalPhys;
        }
        catch
        {
        }
        return 0;
    }

    static bool IsVirtualBusId(string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId)) return false;
        return deviceId.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase)
            || deviceId.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase)
            || deviceId.StartsWith(@"UMB\", StringComparison.OrdinalIgnoreCase);
    }

    static (List<string> Physical, List<string> Virtual) ReadGpus()
    {
        var physical = new List<string>();
        var virtualGpus = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var dd = new DISPLAY_DEVICEW { cb = Marshal.SizeOf<DISPLAY_DEVICEW>() };
            for (uint i = 0; EnumDisplayDevicesW(null, i, ref dd, 0); i++)
            {
                if ((dd.StateFlags & DisplayDeviceMirroringDriver) == 0)
                {
                    string name = dd.DeviceString?.Trim() ?? string.Empty;
                    if (name.Length > 0 && seen.Add(name))
                    {
                        if (IsVirtualBusId(dd.DeviceID))
                            virtualGpus.Add(name);
                        else
                            physical.Add(name);
                    }
                }
                dd.cb = Marshal.SizeOf<DISPLAY_DEVICEW>();
            }
        }
        catch
        {
        }
        return (physical, virtualGpus);
    }

    static List<DiskSpec> ReadDisks()
    {
        var disks = new List<DiskSpec>();
        try
        {
            var lettersByDisk = MapDriveLetters();
            IntPtr geomBuf = Marshal.AllocHGlobal(256);
            IntPtr propBuf = Marshal.AllocHGlobal(1024);
            IntPtr seekBuf = Marshal.AllocHGlobal(32);

            try
            {
                for (int n = 0; n < 32; n++)
                {
                    IntPtr h = CreateFileW(
                        $@"\\.\PhysicalDrive{n}",
                        0,
                        FileShareRead | FileShareWrite,
                        IntPtr.Zero,
                        OpenExisting,
                        0,
                        IntPtr.Zero);

                    if (h == InvalidHandleValue || h == IntPtr.Zero)
                        continue;

                    try
                    {
                        long bytes = 0;
                        if (DeviceIoControl(h, IoctlDiskGetDriveGeometryEx, IntPtr.Zero, 0, geomBuf, 256, out int geomRet, IntPtr.Zero) && geomRet >= 32)
                            bytes = Math.Max(0L, Marshal.ReadInt64(geomBuf, 24));

                        string model = string.Empty;
                        int busType = 0;
                        var devQuery = new STORAGE_PROPERTY_QUERY
                        {
                            PropertyId = StorageDeviceProperty,
                            QueryType = PropertyStandardQuery
                        };
                        if (DeviceIoControl(h, IoctlStorageQueryProperty, ref devQuery, Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(), propBuf, 1024, out int propRet, IntPtr.Zero) && propRet >= 32)
                        {
                            int vendorOff = Marshal.ReadInt32(propBuf, 0x0C);
                            int productOff = Marshal.ReadInt32(propBuf, 0x10);
                            busType = Marshal.ReadInt32(propBuf, 0x1C);

                            string vendor = ReadAnsiAt(propBuf, propRet, vendorOff);
                            string product = ReadAnsiAt(propBuf, propRet, productOff);
                            if (vendor.Length > 0 && product.Length > 0 && !product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase))
                                model = $"{vendor} {product}";
                            else
                                model = product.Length > 0 ? product : vendor;
                        }

                        string kind = string.Empty;
                        if (busType == BusTypeUsb)
                        {
                            kind = "USB";
                        }
                        else
                        {
                            var seekQuery = new STORAGE_PROPERTY_QUERY
                            {
                                PropertyId = StorageDeviceSeekPenaltyProperty,
                                QueryType = PropertyStandardQuery
                            };
                            if (DeviceIoControl(h, IoctlStorageQueryProperty, ref seekQuery, Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(), seekBuf, 32, out int seekRet, IntPtr.Zero) && seekRet >= 9)
                            {
                                bool seeks = Marshal.ReadByte(seekBuf, 8) != 0;
                                kind = seeks ? "HDD" : "SSD";
                            }
                            else if (busType == BusTypeNvme)
                            {
                                kind = "SSD";
                            }
                        }

                        string letters = lettersByDisk.TryGetValue((uint)n, out var l) ? string.Join(" ", l) : string.Empty;
                        disks.Add(new DiskSpec(model, bytes, kind, letters));
                    }
                    finally
                    {
                        CloseHandle(h);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(geomBuf);
                Marshal.FreeHGlobal(propBuf);
                Marshal.FreeHGlobal(seekBuf);
            }
        }
        catch
        {
        }
        return disks;
    }

    static Dictionary<uint, List<string>> MapDriveLetters()
    {
        var map = new Dictionary<uint, List<string>>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)
                    continue;
                if (string.IsNullOrEmpty(d.Name)) continue;

                string vol = d.Name.TrimEnd('\\');
                IntPtr h = CreateFileW(
                    $@"\\.\{vol}",
                    0,
                    FileShareRead | FileShareWrite,
                    IntPtr.Zero,
                    OpenExisting,
                    0,
                    IntPtr.Zero);

                if (h == InvalidHandleValue || h == IntPtr.Zero)
                    continue;

                try
                {
                    if (DeviceIoControl(h, IoctlStorageGetDeviceNumber, IntPtr.Zero, 0, out var devNum, Marshal.SizeOf<STORAGE_DEVICE_NUMBER>(), out _, IntPtr.Zero)
                        && devNum.DeviceType == FileDeviceDisk)
                    {
                        if (!map.TryGetValue(devNum.DeviceNumber, out var list))
                        {
                            list = new List<string>();
                            map[devNum.DeviceNumber] = list;
                        }
                        list.Add(vol);
                    }
                }
                finally
                {
                    CloseHandle(h);
                }
            }
        }
        catch
        {
        }
        return map;
    }

    static string ReadAnsiAt(IntPtr buf, int bufLen, int offset)
    {
        if (offset <= 0 || offset >= bufLen) return string.Empty;
        return (Marshal.PtrToStringAnsi(IntPtr.Add(buf, offset)) ?? string.Empty).Trim();
    }

    static Dictionary<string, bool> ReadVirtualNicMap()
    {
        var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(NetworkClassKeyPath);
            if (cls == null) return map;
            foreach (var subName in cls.GetSubKeyNames())
            {
                try
                {
                    using var sub = cls.OpenSubKey(subName);
                    if (sub == null) continue;
                    string id = sub.GetValue("NetCfgInstanceId") as string;
                    if (string.IsNullOrEmpty(id)) continue;

                    bool isVirtual;
                    if (sub.GetValue("Characteristics") is int chars)
                    {
                        if ((chars & NcfVirtual) != 0)
                            isVirtual = true;
                        else if ((chars & NcfPhysical) != 0)
                            isVirtual = false;
                        else
                            isVirtual = IsVirtualBusId(sub.GetValue("DeviceInstanceID") as string);
                    }
                    else
                    {
                        isVirtual = IsVirtualBusId(sub.GetValue("DeviceInstanceID") as string);
                    }

                    map[id] = isVirtual;
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
        return map;
    }

    static (List<NicSpec> Physical, List<NicSpec> Virtual) ReadNics()
    {
        var physical = new List<NicSpec>();
        var virtualNics = new List<NicSpec>();
        try
        {
            var virtualMap = ReadVirtualNicMap();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    continue;

                string ipv4 = string.Empty;
                try
                {
                    foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            ipv4 = ua.Address.ToString();
                            break;
                        }
                    }
                }
                catch
                {
                    continue;
                }

                if (ipv4.Length == 0) continue;

                var spec = new NicSpec(
                    nic.Name ?? string.Empty,
                    nic.Description ?? string.Empty,
                    nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                    Math.Max(0L, nic.Speed),
                    ipv4);

                if (virtualMap.TryGetValue(nic.Id ?? string.Empty, out bool isVirtual) && isVirtual)
                    virtualNics.Add(spec);
                else
                    physical.Add(spec);
            }
        }
        catch
        {
        }
        return (physical, virtualNics);
    }

    static string ReadOs()
    {
        try
        {
            var v = Environment.OSVersion.Version;
            if (v.Major == 10 && v.Build >= 22000)
                return $"Windows 11 (build {v.Build})";
            if (v.Major == 10)
                return $"Windows 10 (build {v.Build})";
            return $"Windows {v.Major}.{v.Minor} (build {v.Build})";
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pdh.Dispose();
    }
}
