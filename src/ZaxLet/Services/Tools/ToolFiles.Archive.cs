using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using WinPdf = Windows.Data.Pdf;

namespace ZaxLet;

public static partial class ToolFiles
{
    // ---------- files ----------

    public static string Zip(string[] paths)
    {
        var first = Path.GetFullPath(paths[0]).TrimEnd('\\');
        var target = Free(Path.GetDirectoryName(first), Path.GetFileNameWithoutExtension(first), ".zip");
        try
        {
            using var zip = ZipFile.Open(target, ZipArchiveMode.Create);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var allEntries = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 };
            var flatEntries = new EnumerationOptions { AttributesToSkip = 0 };
            string Claim(string name)
            {
                var n = name;
                for (int i = 2; !used.Add(n); i++) n = $"{i}_{name}";
                return n;
            }
            void Add(string file, string name) => zip.CreateEntryFromFile(file, Claim(name));
            void AddEmptyDir(string dir, string root)
            {
                if (!Directory.EnumerateFileSystemEntries(dir, "*", flatEntries).Any())
                    zip.CreateEntry(Claim(Path.GetRelativePath(root, dir).Replace('\\', '/') + "/"));
            }
            foreach (var p in paths)
            {
                if (!Directory.Exists(p)) { Add(p, Path.GetFileName(p)); continue; }
                var fullDir = Path.GetFullPath(p).TrimEnd('\\');
                var root = Path.GetDirectoryName(fullDir) ?? fullDir;
                AddEmptyDir(fullDir, root);
                foreach (var d in Directory.EnumerateDirectories(fullDir, "*", allEntries))
                    AddEmptyDir(d, root);
                foreach (var f in Directory.EnumerateFiles(fullDir, "*", allEntries))
                    if (!Path.GetFullPath(f).Equals(target, StringComparison.OrdinalIgnoreCase)) Add(f, Path.GetRelativePath(root, f).Replace('\\', '/'));
            }
        }
        catch
        {
            try { if (File.Exists(target)) File.Delete(target); } catch { }
            throw;
        }
        return target;
    }

    public static string Unzip(string file)
    {
        var dir = Free(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileNameWithoutExtension(file), "");
        try { ZipFile.ExtractToDirectory(file, dir); }   // .NET rejects entries that would land outside dir
        catch (InvalidDataException) { TryDeleteDir(dir); throw Bad("Arsip zip rusak atau bukan zip"); }
        catch { TryDeleteDir(dir); throw; }
        return dir;
    }

    static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    public static string HashFiles(string[] files, string algorithm)
    {
        var o = new StringBuilder();
        foreach (var f in files)
        {
            using var h = ToolOps.Hasher(algorithm);
            using var fs = File.OpenRead(f);
            o.AppendLine($"{ToolOps.Hex(h.ComputeHash(fs))}  {Path.GetFileName(f)}");
        }
        return o.ToString();
    }

    public static string FileInfoText(string[] files) => string.Join(Environment.NewLine, files.Select(f =>
    {
        var i = new FileInfo(f);
        return $"{i.Name}{Environment.NewLine}  {FileCompress.FmtSize(i.Length)} ({i.Length:N0} byte){Environment.NewLine}  {L.F("Dibuat {0}, diubah {1}", i.CreationTime.ToString("yyyy-MM-dd HH:mm"), i.LastWriteTime.ToString("yyyy-MM-dd HH:mm"))}";
    }));

    /// <summary>New name: find/replace in the name, then prefix; "{n}" in the prefix is a counter. Preview unless <paramref name="apply"/>; existing files are never overwritten.</summary>
    public static string Rename(string[] files, string find, string with, string prefix, bool apply)
    {
        var o = new StringBuilder(apply ? "" : L.T("Pratinjau, belum ada yang diubah:") + Environment.NewLine);
        var items = new (string File, string Src, string Dst, bool Same)[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            var f = files[i];
            var src = Path.GetFullPath(f);
            var name = Path.GetFileNameWithoutExtension(f);
            if (!string.IsNullOrEmpty(find)) name = name.Replace(find, with ?? "");
            name = (prefix ?? "").Replace("{n}", (i + 1).ToString("000")) + name;
            var full = name + Path.GetExtension(f);
            if (name.Trim().Length == 0 || full.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw Bad("Nama hasil tidak valid");
            var dst = Path.Combine(Path.GetDirectoryName(src), full);
            items[i] = (f, src, dst, dst.Equals(src, StringComparison.Ordinal));
        }

        var clash = new bool[items.Length];
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Length; i++)
            if (items[i].Same) taken.Add(items[i].Dst);
        for (int i = 0; i < items.Length; i++)
            if (!items[i].Same && !taken.Add(items[i].Dst)) clash[i] = true;

        bool changed;
        do
        {
            changed = false;
            var vacated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Length; i++)
                if (!items[i].Same && !clash[i] && !items[i].Dst.Equals(items[i].Src, StringComparison.OrdinalIgnoreCase))
                    vacated.Add(items[i].Src);

            for (int i = 0; i < items.Length; i++)
            {
                if (items[i].Same || clash[i] || items[i].Dst.Equals(items[i].Src, StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(items[i].Dst) && !vacated.Contains(items[i].Dst))
                {
                    clash[i] = true;
                    changed = true;
                }
            }
        } while (changed);

        for (int i = 0; i < items.Length; i++)
            o.AppendLine($"{Path.GetFileName(items[i].File)}  →  {Path.GetFileName(items[i].Dst)}{(clash[i] ? "  " + L.T("(dilewati: nama sudah ada)") : "")}");

        if (apply)
        {
            var staged = new List<(string Tmp, string Src, string Dst)>();
            try
            {
                for (int i = 0; i < items.Length; i++)
                {
                    if (items[i].Same || clash[i]) continue;
                    var tmp = Free(Path.GetDirectoryName(items[i].Src), ".zaxtmp_" + Guid.NewGuid().ToString("N")[..8], Path.GetExtension(items[i].Src));
                    File.Move(items[i].Src, tmp);
                    staged.Add((tmp, items[i].Src, items[i].Dst));
                }
                foreach (var s in staged) File.Move(s.Tmp, s.Dst);
            }
            catch
            {
                foreach (var s in staged)
                {
                    try { if (File.Exists(s.Tmp) && !File.Exists(s.Src)) File.Move(s.Tmp, s.Src); } catch { }
                }
                throw;
            }
        }
        return o.ToString();
    }
}
