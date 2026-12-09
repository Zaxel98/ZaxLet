using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
#if WINDOWS
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;
#endif

namespace ZaxLet;

/// <summary>Direct NTFS $MFT sequential reader (~2-4s per drive) with unbuffered ReadFile and UAC helper mode.</summary>
public static class NtfsMftScanner
{
    public static string LastTiming { get; private set; } = "";

    // The helper runs elevated: only write the exact name the caller generates, directly in %TEMP%, and never over an existing file or link.
    internal static bool IsSafeOutFile(string p)
    {
        try
        {
            var full = Path.GetFullPath(p);
            return string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(full), "^zaxlet-mft-[0-9a-f]{32}\\.bin$")
                && !File.Exists(full) && !File.Exists(full + ".tmp");
        }
        catch { return false; }
    }

    public static List<(long Lcn, long Clusters)> ParseDataRuns(ReadOnlySpan<byte> buf, int offset)
    {
        var runs = new List<(long Lcn, long Clusters)>();
        int pos = offset;
        long lcn = 0;
        while (pos >= 0 && pos < buf.Length)
        {
            byte h = buf[pos++];
            if (h == 0) break;
            int lenBytes = h & 0x0F;
            int offBytes = (h >> 4) & 0x0F;
            if (lenBytes == 0 || lenBytes > 8 || offBytes > 8 || pos + lenBytes + offBytes > buf.Length) break;

            long clusters = 0;
            for (int i = 0; i < lenBytes; i++)
                clusters |= (long)buf[pos++] << (i * 8);

            long delta = 0;
            if (offBytes > 0)
            {
                for (int i = 0; i < offBytes; i++)
                    delta |= (long)buf[pos++] << (i * 8);
                if ((buf[pos - 1] & 0x80) != 0 && offBytes < 8)
                    delta |= -1L << (offBytes * 8);
            }

            lcn += delta;
            if (offBytes > 0 && clusters > 0 && lcn >= 0)
                runs.Add((lcn, clusters));
        }
        return runs;
    }

    public static bool ApplyFixup(Span<byte> record, int sectorSize)
    {
        if (record.Length < 48 || sectorSize < 64) return false;
        ushort usaOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
        ushort usaCount = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
        if (usaCount < 2 || usaOffset < 42 || usaOffset + usaCount * 2 > record.Length) return false;

        ushort usn = BinaryPrimitives.ReadUInt16LittleEndian(record[usaOffset..]);
        for (int i = 1; i < usaCount; i++)
        {
            int secEnd = i * sectorSize - 2;
            if (secEnd + 2 > record.Length) break;
            if (BinaryPrimitives.ReadUInt16LittleEndian(record[secEnd..]) != usn) return false;
            record[secEnd] = record[usaOffset + i * 2];
            record[secEnd + 1] = record[usaOffset + i * 2 + 1];
        }
        return true;
    }

#if WINDOWS
    const uint GenericRead = 0x80000000;
    const uint FileShareReadWrite = 0x00000001 | 0x00000002;
    const uint OpenExisting = 3;
    const uint FileFlagNoBuffering = 0x20000000;
    const uint FileFlagSequentialScan = 0x08000000;
    const uint FsctlGetNtfsVolumeData = 0x00090064;

    [StructLayout(LayoutKind.Sequential)]
    struct NtfsVolumeData
    {
        public long VolumeSerialNumber, NumberSectors, TotalClusters, FreeClusters, TotalReserved;
        public uint BytesPerSector, BytesPerCluster, BytesPerFileRecordSegment, ClustersPerFileRecordSegment;
        public long MftValidDataLength, MftStartLcn, Mft2StartLcn, MftZoneStart, MftZoneEnd;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, IntPtr lpInBuffer, int nInBufferSize, out NtfsVolumeData lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFilePointerEx(SafeFileHandle hFile, long liDistanceToMove, out long lpNewFilePointer, uint dwMoveMethod);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadFile(SafeFileHandle hFile, IntPtr lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

    public static bool IsNtfsDrive(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (string.IsNullOrEmpty(root)) return false;
            return string.Equals(new DriveInfo(root).DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    static List<char> LocalNtfsDrives()
    {
        var list = new List<char>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType is DriveType.Network or DriveType.CDRom) continue;
                if (!d.IsReady) continue;
                if (string.Equals(d.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
                    list.Add(char.ToUpperInvariant(d.Name[0]));
            }
            catch { }
        }
        return list;
    }

    public static bool TryScanAllElevated(CancellationToken ct)
    {
        if (IsElevated())
        {
            var sw = Stopwatch.StartNew();
            var drives = LocalNtfsDrives();
            int ok = 0;
            foreach (var letter in drives)
            {
                if (ct.IsCancellationRequested) return false;
                var (stats, _) = ScanDriveMft(letter);
                if (stats == null) continue;
                var dict = new Dictionary<string, DiskAnalyzer.DirStat>(stats.Count + 1, StringComparer.OrdinalIgnoreCase);
                foreach (var s in stats)
                    dict[s.Path.TrimEnd('\\', '/')] = new DiskAnalyzer.DirStat(s.Bytes, s.Files, s.Dirs, s.Modified);
                DiskAnalyzer.ImportDirStats(letter + ":\\", dict);
                ok++;
            }
            if (ok == 0) return false;
            LastTiming = $"MFT {ok} drive · {sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}d";
            return true;
        }

        var tmp = Path.Combine(Path.GetTempPath(), $"zaxlet-mft-{Guid.NewGuid():N}.bin");
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;
            using var p = Process.Start(new ProcessStartInfo(exe, $"--mft-scan ALL \"{tmp}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p == null) return false;
            while (!p.WaitForExit(100))
            {
                if (ct.IsCancellationRequested)
                {
                    try { p.Kill(); } catch { }
                    return false;
                }
            }
            if (p.ExitCode != 0 || !File.Exists(tmp)) return false;
            return TryLoadSnapshotIntoCache(tmp);
        }
        catch { return false; }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public static int RunHelper(string driveArg, string outFile)
    {
        try
        {
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
            if (string.IsNullOrWhiteSpace(driveArg) || !IsSafeOutFile(outFile)) return 1;

            var sw = Stopwatch.StartNew();
            var targets = driveArg.Equals("ALL", StringComparison.OrdinalIgnoreCase)
                ? LocalNtfsDrives()
                : new List<char> { char.ToUpperInvariant(driveArg[0]) };

            var all = new List<(string Root, List<(string Path, long Bytes, int Files, int Dirs, DateTime Modified)> Stats)>(targets.Count);
            foreach (var letter in targets)
            {
                var (stats, _) = ScanDriveMft(letter);
                if (stats != null) all.Add((letter + ":\\", stats));
            }
            if (all.Count == 0) return 1;

            var timing = $"MFT {all.Count} drive · {sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}d";
            using var fs = new FileStream(outFile + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
            using var bw = new BinaryWriter(fs, Encoding.UTF8);
            bw.Write(0x54464D5A);   // "ZMFT"
            bw.Write(3);
            bw.Write(timing);
            bw.Write(all.Count);
            foreach (var (root, stats) in all)
            {
                bw.Write(root);
                bw.Write(stats.Count);
                foreach (var s in stats)
                {
                    bw.Write(s.Path);
                    bw.Write(s.Bytes);
                    bw.Write(s.Files);
                    bw.Write(s.Dirs);
                    bw.Write(s.Modified.Ticks);
                }
            }
            bw.Flush();
            fs.Close();
            File.Move(outFile + ".tmp", outFile, false);
            return 0;
        }
        catch { return 1; }
    }

    static bool TryLoadSnapshotIntoCache(string snapFile)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            using var fs = new FileStream(snapFile, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            using var br = new BinaryReader(fs, Encoding.UTF8);
            if (br.ReadInt32() != 0x54464D5A) return false;
            int ver = br.ReadInt32();
            if (ver != 3) return false;
            LastTiming = br.ReadString();
            int driveCount = br.ReadInt32();
            for (int dIdx = 0; dIdx < driveCount; dIdx++)
            {
                string driveRoot = br.ReadString();
                int count = br.ReadInt32();
                var dict = new Dictionary<string, DiskAnalyzer.DirStat>(Math.Clamp(count + 1, 16, 1_000_000), StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < count; i++)
                {
                    var p = br.ReadString();
                    long b = br.ReadInt64();
                    int f = br.ReadInt32();
                    int d = br.ReadInt32();
                    long ticks = br.ReadInt64();
                    dict[p.TrimEnd('\\', '/')] = new DiskAnalyzer.DirStat(b, f, d, new DateTime(ticks));
                }
                DiskAnalyzer.ImportDirStats(driveRoot, dict);
            }
            LastTiming = LastTiming + "+" + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "d";
            return true;
        }
        catch { return false; }
    }

    static (List<(string Path, long Bytes, int Files, int Dirs, DateTime Modified)> Stats, string Timing) ScanDriveMft(char driveLetter)
    {
        var sw = Stopwatch.StartNew();
        using var handle = CreateFileW($@"\\.\{driveLetter}:", GenericRead, FileShareReadWrite, IntPtr.Zero, OpenExisting, FileFlagNoBuffering | FileFlagSequentialScan, IntPtr.Zero);
        if (handle.IsInvalid) return (null, null);

        if (!DeviceIoControl(handle, FsctlGetNtfsVolumeData, IntPtr.Zero, 0, out var vd, Marshal.SizeOf<NtfsVolumeData>(), out _, IntPtr.Zero))
            return (null, null);

        int recSize = (int)vd.BytesPerFileRecordSegment;
        int secSize = (int)vd.BytesPerSector;
        long clusSize = vd.BytesPerCluster;
        if (recSize < 512 || clusSize < 512 || secSize < 512) return (null, null);

        const int ChunkBytes = 4 * 1024 * 1024;
        var rawBuf = new byte[ChunkBytes + 4096];
        var pin = GCHandle.Alloc(rawBuf, GCHandleType.Pinned);
        try
        {
            long baseAddr = pin.AddrOfPinnedObject().ToInt64();
            long alignedAddr = (baseAddr + 4095) & ~4095L;
            IntPtr alignedPtr = new IntPtr(alignedAddr);
            int bufOff = (int)(alignedAddr - baseAddr);

            int rec0Read = Math.Max(4096, secSize);
            if (!SetFilePointerEx(handle, vd.MftStartLcn * clusSize, out _, 0)) return (null, null);
            if (!ReadFile(handle, alignedPtr, (uint)rec0Read, out uint got0, IntPtr.Zero) || got0 < recSize) return (null, null);

            var rec0Span = rawBuf.AsSpan(bufOff, recSize);
            if (!ApplyFixup(rec0Span, secSize)) return (null, null);

            List<(long Lcn, long Clusters)> runs = null;
            ushort firstAttr = BinaryPrimitives.ReadUInt16LittleEndian(rec0Span[20..]);
            int off = firstAttr;
            while (off + 8 <= recSize)
            {
                uint attrType = BinaryPrimitives.ReadUInt32LittleEndian(rec0Span[off..]);
                if (attrType == 0xFFFFFFFF) break;
                uint attrLen = BinaryPrimitives.ReadUInt32LittleEndian(rec0Span[(off + 4)..]);
                if (attrLen < 16 || off + attrLen > recSize) break;
                if (attrType == 0x80 && rec0Span[off + 8] == 1 && rec0Span[off + 9] == 0 && off + 34 <= recSize)
                {
                    ushort runsOff = BinaryPrimitives.ReadUInt16LittleEndian(rec0Span[(off + 32)..]);
                    runs = ParseDataRuns(rec0Span.Slice(off, (int)attrLen), runsOff);
                    break;
                }
                off += (int)attrLen;
            }

            if (runs == null || runs.Count == 0)
                runs = new List<(long, long)> { (vd.MftStartLcn, Math.Max(1, vd.MftValidDataLength / clusSize)) };

            int maxRec = (int)Math.Clamp(vd.MftValidDataLength / recSize + 4096, 4096, 8_000_000);
            var kind = new byte[maxRec];       // 0=unused, 1=file, 2=dir
            var parentOf = new uint[maxRec];
            var sizeOf = new long[maxRec];
            var dirMeta = new Dictionary<uint, (string Name, long ModTicks)>(65536);

            uint recIdx = 0;

            foreach (var (lcn, clusters) in runs)
            {
                long byteOffset = lcn * clusSize;
                long remaining = clusters * clusSize;
                if (!SetFilePointerEx(handle, byteOffset, out _, 0)) break;

                while (remaining > 0)
                {
                    int toRead = (int)Math.Min(ChunkBytes, remaining);
                    toRead -= toRead % secSize;
                    if (toRead < secSize) break;

                    if (!ReadFile(handle, alignedPtr, (uint)toRead, out uint got, IntPtr.Zero) || got < recSize) break;
                    int aligned = (int)(got - (got % (uint)recSize));
                    for (int pos = 0; pos < aligned; pos += recSize, recIdx++)
                    {
                        if (recIdx >= maxRec) break;
                        if (recIdx < 16 && recIdx != 5) continue;
                        var rec = rawBuf.AsSpan(bufOff + pos, recSize);
                        if (BinaryPrimitives.ReadUInt32LittleEndian(rec) != 0x454C4946) continue;
                        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(rec[22..]);
                        if ((flags & 1) == 0) continue;

                        if (!ApplyFixup(rec, secSize)) continue;

                        ulong baseRef = BinaryPrimitives.ReadUInt64LittleEndian(rec[32..]) & 0x0000FFFFFFFFFFFFUL;
                        if (baseRef != 0)
                        {
                            uint bId = (uint)baseRef;
                            if (bId < maxRec) sizeOf[bId] += ExtractDataSize(rec);
                            continue;
                        }

                        bool isDir = (flags & 2) != 0;
                        if (isDir)
                        {
                            if (ParseDirRecord(rec, out uint parent, out string name, out long modTicks))
                            {
                                kind[recIdx] = 2;
                                parentOf[recIdx] = parent;
                                dirMeta[recIdx] = (name, modTicks);
                            }
                        }
                        else
                        {
                            if (ParseFileRecord(rec, out uint parent, out long size))
                            {
                                kind[recIdx] = 1;
                                parentOf[recIdx] = parent;
                                sizeOf[recIdx] += size;
                            }
                        }
                    }
                    remaining -= got;
                }
            }

            double readSec = sw.Elapsed.TotalSeconds;
            sw.Restart();

            if (kind[5] != 2) return (null, null);

            int usedCount = (int)Math.Min(recIdx, (uint)maxRec);
            var dirBytes = new long[usedCount];
            var dirFiles = new int[usedCount];
            var dirDirs = new int[usedCount];
            var firstChild = new int[usedCount];
            var nextSib = new int[usedCount];
            Array.Fill(firstChild, -1);

            for (int i = 0; i < usedCount; i++)
            {
                byte k = kind[i];
                if (k == 0 || i == 5) continue;
                uint p = parentOf[i];
                if (p >= usedCount || kind[p] != 2) continue;

                if (k == 1)
                {
                    dirBytes[p] += sizeOf[i];
                    dirFiles[p]++;
                }
                else
                {
                    nextSib[i] = firstChild[p];
                    firstChild[p] = i;
                }
            }

            var fullPaths = new string[usedCount];
            fullPaths[5] = driveLetter + ":\\";
            var stack = new Stack<(int Id, bool Expanded)>(4096);
            var visited = new bool[usedCount];
            stack.Push((5, false));

            var result = new List<(string Path, long Bytes, int Files, int Dirs, DateTime Modified)>(dirMeta.Count);

            while (stack.Count > 0)
            {
                var (id, expanded) = stack.Pop();
                if (!expanded)
                {
                    if (visited[id]) continue;
                    visited[id] = true;
                    stack.Push((id, true));
                    var pPath = fullPaths[id];
                    for (int c = firstChild[id]; c != -1; c = nextSib[c])
                    {
                        if (dirMeta.TryGetValue((uint)c, out var dm) && !string.IsNullOrEmpty(dm.Name))
                        {
                            fullPaths[c] = Path.Combine(pPath, dm.Name);
                            stack.Push((c, false));
                        }
                    }
                }
                else
                {
                    for (int c = firstChild[id]; c != -1; c = nextSib[c])
                    {
                        dirBytes[id] += dirBytes[c];
                        dirFiles[id] += dirFiles[c];
                        dirDirs[id] += 1 + dirDirs[c];
                    }
                    if (fullPaths[id] is { } fp)
                    {
                        long ticks = dirMeta.TryGetValue((uint)id, out var dm) ? dm.ModTicks : 0;
                        var dt = ticks > 0 && ticks <= 2650467743999999999L ? DateTime.FromFileTime(ticks) : DateTime.MinValue;
                        result.Add((fp, dirBytes[id], dirFiles[id], dirDirs[id], dt));
                    }
                }
            }

            double aggSec = sw.Elapsed.TotalSeconds;
            var inv = CultureInfo.InvariantCulture;
            return (result, $"MFT {readSec.ToString("0.0", inv)}+{aggSec.ToString("0.0", inv)}d");
        }
        finally { pin.Free(); }
    }

    static long ExtractDataSize(ReadOnlySpan<byte> rec)
    {
        ushort off = BinaryPrimitives.ReadUInt16LittleEndian(rec[20..]);
        while (off + 8 <= rec.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(rec[off..]);
            if (type == 0xFFFFFFFF) break;
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(rec[(off + 4)..]);
            if (len < 16 || off + len > rec.Length) break;
            if (type == 0x80 && rec[off + 9] == 0)
            {
                if (rec[off + 8] == 0 && off + 20 <= rec.Length)
                    return BinaryPrimitives.ReadUInt32LittleEndian(rec[(off + 16)..]);
                if (rec[off + 8] == 1 && off + 56 <= rec.Length && BinaryPrimitives.ReadInt64LittleEndian(rec[(off + 16)..]) == 0)
                    return BinaryPrimitives.ReadInt64LittleEndian(rec[(off + 48)..]);
            }
            off += (ushort)len;
        }
        return 0;
    }

    static bool ParseFileRecord(ReadOnlySpan<byte> rec, out uint parent, out long size)
    {
        parent = 0;
        size = 0;
        bool hasParent = false, hasData = false;
        ushort off = BinaryPrimitives.ReadUInt16LittleEndian(rec[20..]);

        while (off + 8 <= rec.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(rec[off..]);
            if (type == 0xFFFFFFFF) break;
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(rec[(off + 4)..]);
            if (len < 16 || off + len > rec.Length) break;

            if (type == 0x30 && !hasParent && rec[off + 8] == 0 && off + 22 <= rec.Length)
            {
                uint vLen = BinaryPrimitives.ReadUInt32LittleEndian(rec[(off + 16)..]);
                ushort vOff = BinaryPrimitives.ReadUInt16LittleEndian(rec[(off + 20)..]);
                int start = off + vOff;
                if (vLen >= 56 && start + vLen <= off + len)
                {
                    parent = (uint)(BinaryPrimitives.ReadUInt64LittleEndian(rec[start..]) & 0x0000FFFFFFFFFFFFUL);
                    if (!hasData) size = BinaryPrimitives.ReadInt64LittleEndian(rec[(start + 48)..]);
                    hasParent = true;
                }
            }
            else if (type == 0x80 && rec[off + 9] == 0)
            {
                if (rec[off + 8] == 0 && off + 20 <= rec.Length)
                {
                    size = BinaryPrimitives.ReadUInt32LittleEndian(rec[(off + 16)..]);
                    hasData = true;
                }
                else if (rec[off + 8] == 1 && off + 56 <= rec.Length && BinaryPrimitives.ReadInt64LittleEndian(rec[(off + 16)..]) == 0)
                {
                    size = BinaryPrimitives.ReadInt64LittleEndian(rec[(off + 48)..]);
                    hasData = true;
                }
            }

            off += (ushort)len;
        }
        return hasParent;
    }

    static bool ParseDirRecord(ReadOnlySpan<byte> rec, out uint parent, out string name, out long modTicks)
    {
        parent = 0;
        name = null;
        modTicks = 0;
        bool hasWin32 = false;
        ushort off = BinaryPrimitives.ReadUInt16LittleEndian(rec[20..]);

        while (off + 8 <= rec.Length)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(rec[off..]);
            if (type == 0xFFFFFFFF) break;
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(rec[(off + 4)..]);
            if (len < 16 || off + len > rec.Length) break;

            if (type == 0x30 && rec[off + 8] == 0 && off + 22 <= rec.Length)
            {
                uint vLen = BinaryPrimitives.ReadUInt32LittleEndian(rec[(off + 16)..]);
                ushort vOff = BinaryPrimitives.ReadUInt16LittleEndian(rec[(off + 20)..]);
                int start = off + vOff;
                if (vLen >= 66 && start + vLen <= off + len)
                {
                    var fn = rec.Slice(start, (int)vLen);
                    byte nameLen = fn[64];
                    byte ns = fn[65];
                    if (66 + nameLen * 2 <= fn.Length && (name == null || (!hasWin32 && ns != 2)))
                    {
                        parent = (uint)(BinaryPrimitives.ReadUInt64LittleEndian(fn) & 0x0000FFFFFFFFFFFFUL);
                        modTicks = BinaryPrimitives.ReadInt64LittleEndian(fn[16..]);
                        name = Encoding.Unicode.GetString(fn.Slice(66, nameLen * 2));
                        hasWin32 = ns != 2;
                    }
                }
            }

            off += (ushort)len;
        }
        return name != null;
    }
#endif
}
