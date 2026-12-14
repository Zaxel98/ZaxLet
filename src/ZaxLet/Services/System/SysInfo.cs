using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ZaxLet;

public sealed record DiskSpec(string Model, long Bytes, string Kind, string Letters);

public sealed record NicSpec(string Name, string Adapter, bool Wireless, long BitsPerSec, string Address);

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
    List<NicSpec> VirtualNics = null);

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
    double DiskActivePct);

public sealed class SysInfo : IDisposable
{
    const int RelationProcessorCore = 0;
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

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, int cb);

    readonly PdhQuery _pdh;
    readonly int _cpuPerfIdx;
    readonly int _diskIdleIdx;
    readonly double _baseGHz;
    bool _disposed;

    public SysInfo()
    {
        _pdh = new PdhQuery();
        _cpuPerfIdx = _pdh.Add(@"\Processor Information(_Total)\% Processor Performance");
        _diskIdleIdx = _pdh.Add(@"\PhysicalDisk(_Total)\% Idle Time");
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

        return new MachineSpec(cpu, cores, logical, baseGHz, ramBytes, gpus, disks, nics, os, virtualGpus, virtualNics);
    }

    public LiveSys Live()
    {
        if (_disposed)
            return new LiveSys(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        int processes = 0, threads = 0, handles = 0;
        long committed = 0, commitLimit = 0, cached = 0, paged = 0, nonPaged = 0;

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
            }
        }
        catch
        {
        }

        double cpuGHz = 0.0;
        double diskActivePct = 0.0;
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
            }
        }
        catch
        {
        }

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
            diskActivePct);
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
