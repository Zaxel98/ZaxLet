using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualBasic.FileIO;

namespace ZaxLet;

/// <summary>Fast parallel disk space analyzer with in-memory folder tree cache and safe Recycle Bin helper.</summary>
public static class DiskAnalyzer
{
    public sealed record DiskEntry(string Path, string Name, long Bytes, bool IsDir, int Files, int Dirs, DateTime Modified, bool Pending = false);
    public readonly record struct DirStat(long Bytes, int Files, int Dirs, DateTime Modified);

    static readonly object _cacheLk = new();
    static readonly Dictionary<string, DirStat> _cache = new(StringComparer.OrdinalIgnoreCase);

    static readonly EnumerationOptions FastOpt = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
    };

    static string Norm(string p) => Path.GetFullPath(p).TrimEnd('\\', '/');

    static bool TryGetCache(string key, out DirStat st) { lock (_cacheLk) return _cache.TryGetValue(key, out st); }
    static void SetCache(string key, DirStat st) { lock (_cacheLk) _cache[key] = st; }
    static void ClearCache() { lock (_cacheLk) _cache.Clear(); }

    public static void InvalidateCache(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        ClearCache();
    }

    public static bool HasCachedDrive(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (string.IsNullOrEmpty(root)) return false;
            lock (_cacheLk) return _cache.ContainsKey(Norm(root));
        }
        catch { return false; }
    }

    public static void ImportDirStats(string driveRoot, Dictionary<string, DirStat> incoming)
    {
        if (incoming == null) return;
        lock (_cacheLk)
        {
            _cache.EnsureCapacity(_cache.Count + incoming.Count + 1);
            foreach (var (k, v) in incoming) _cache[k] = v;
            if (!string.IsNullOrWhiteSpace(driveRoot))
                _cache.TryAdd(driveRoot.TrimEnd('\\', '/'), default);
        }
    }

    static DirStat ScanTreeFast(string dir, CancellationToken ct)
    {
        var key = Norm(dir);
        if (TryGetCache(key, out var cached)) return cached;

        long bytes = 0;
        int files = 0, dirs = 0;

        var subDirs = new List<string>();
        try
        {
            var en = new FileSystemEnumerable<int>(dir, (ref FileSystemEntry e) =>
            {
                if (e.IsDirectory) subDirs.Add(e.ToFullPath());
                else { bytes += e.Length; files++; }
                return 0;
            }, FastOpt);
            foreach (var _ in en) ct.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        foreach (var sub in subDirs)
        {
            ct.ThrowIfCancellationRequested();
            var st = ScanTreeFast(sub, ct);
            bytes += st.Bytes;
            files += st.Files;
            dirs += 1 + st.Dirs;
        }

        var res = new DirStat(bytes, files, dirs, DateTime.MinValue);
        SetCache(key, res);
        return res;
    }

    public static void ScanProgressive(string rootDir, Action<List<DiskEntry>, long, int, int, bool> onUpdate, bool forceRescan = false, bool skipUncachedDirs = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
        {
            onUpdate?.Invoke(new List<DiskEntry>(), 0, 0, 0, true);
            return;
        }

        if (forceRescan) ClearCache();

        var list = new List<DiskEntry>();
        var dirIndices = new List<(int Index, string Path)>();

        try
        {
            var en = new FileSystemEnumerable<int>(rootDir, (ref FileSystemEntry e) =>
            {
                var full = e.ToFullPath();
                var name = e.FileName.ToString();
                var mod = e.LastWriteTimeUtc.LocalDateTime;
                if (e.IsDirectory)
                {
                    if (TryGetCache(Norm(full), out var st))
                    {
                        list.Add(new DiskEntry(full, name, st.Bytes, true, st.Files, st.Dirs, st.Modified != DateTime.MinValue ? st.Modified : mod, false));
                    }
                    else if (skipUncachedDirs)
                    {
                        list.Add(new DiskEntry(full, name, 0, true, 0, 0, mod, false));
                    }
                    else
                    {
                        dirIndices.Add((list.Count, full));
                        list.Add(new DiskEntry(full, name, 0, true, 0, 0, mod, true));
                    }
                }
                else
                {
                    list.Add(new DiskEntry(full, name, e.Length, false, 1, 0, mod, false));
                }
                return 0;
            }, FastOpt);
            foreach (var _ in en) ct.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) { throw; }
        catch { }

        void Emit(bool done)
        {
            List<DiskEntry> snap;
            long totalB = 0;
            int totalF = 0, totalD = 0;
            lock (list)
            {
                snap = list.OrderBy(x => x.Pending).ThenByDescending(x => x.Bytes).ToList();
                foreach (var x in snap)
                {
                    totalB += x.Bytes;
                    totalF += x.Files;
                    if (x.IsDir) totalD += 1 + x.Dirs;
                }
            }
            onUpdate?.Invoke(snap, totalB, totalF, totalD, done);
        }

        Emit(dirIndices.Count == 0);
        if (dirIndices.Count == 0) return;

        long lastTick = Environment.TickCount64;
        var opt = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 6), CancellationToken = ct };

        Parallel.ForEach(dirIndices, opt, pair =>
        {
            var st = ScanTreeFast(pair.Path, ct);
            lock (list)
            {
                var old = list[pair.Index];
                list[pair.Index] = old with { Bytes = st.Bytes, Files = st.Files, Dirs = st.Dirs, Pending = false };
            }
            long now = Environment.TickCount64;
            if (now - Interlocked.Read(ref lastTick) >= 350)
            {
                Interlocked.Exchange(ref lastTick, now);
                Emit(false);
            }
        });

        Emit(true);
    }

    public static (List<DiskEntry> Items, long Total) ScanTop(string rootDir, int maxItems = 40, CancellationToken ct = default)
    {
        List<DiskEntry> finalItems = new();
        long finalTotal = 0;
        ScanProgressive(rootDir, (items, total, _, _, done) =>
        {
            if (done) { finalItems = items; finalTotal = total; }
        }, forceRescan: true, ct: ct);
        return (finalItems.Take(Math.Max(1, maxItems)).ToList(), finalTotal);
    }

    public static string FormatSize(long bytes, string unit = "Auto")
    {
        if (bytes < 0) bytes = 0;
        var inv = CultureInfo.InvariantCulture;
        switch ((unit ?? "Auto").ToUpperInvariant())
        {
            case "KB": return Math.Round(bytes / 1024.0).ToString("0", inv) + " KB";
            case "MB": return Math.Round(bytes / (1024.0 * 1024)).ToString("0", inv) + " MB";
            case "GB": return (bytes / (1024.0 * 1024 * 1024)).ToString("0.00", inv) + " GB";
            case "TB": return (bytes / (1024.0 * 1024 * 1024 * 1024)).ToString("0.00", inv) + " TB";
        }
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0
            ? bytes.ToString(inv) + " B"
            : v.ToString(v >= 100 ? "0" : "0.0", inv) + " " + units[u];
    }

    public static (bool Ok, string Msg) DeleteToRecycleBin(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return (false, "Path kosong");
        try
        {
            var full = Path.GetFullPath(path);
            if (string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase))
                return (false, "Tidak bisa menghapus root drive");

            if (Directory.Exists(full))
            {
                FileSystem.DeleteDirectory(full, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                InvalidateCache(full);
                return (true, "Folder dipindah ke Recycle Bin");
            }
            if (File.Exists(full))
            {
                FileSystem.DeleteFile(full, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                InvalidateCache(full);
                return (true, "File dipindah ke Recycle Bin");
            }
            return (false, "File atau folder tidak ditemukan");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
