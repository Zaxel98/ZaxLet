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
        using var zip = ZipFile.Open(target, ZipArchiveMode.Create);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string file, string name)
        {
            var n = name;
            for (int i = 2; !used.Add(n); i++) n = $"{i}_{name}";
            zip.CreateEntryFromFile(file, n);
        }
        foreach (var p in paths)
        {
            if (!Directory.Exists(p)) { Add(p, Path.GetFileName(p)); continue; }
            var root = Path.GetDirectoryName(Path.GetFullPath(p).TrimEnd('\\'));
            foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                if (!Path.GetFullPath(f).Equals(target, StringComparison.OrdinalIgnoreCase)) Add(f, Path.GetRelativePath(root, f).Replace('\\', '/'));
        }
        return target;
    }

    public static string Unzip(string file)
    {
        var dir = Free(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileNameWithoutExtension(file), "");
        try { ZipFile.ExtractToDirectory(file, dir); }   // .NET rejects entries that would land outside dir
        catch (InvalidDataException) { throw Bad("Arsip zip rusak atau bukan zip"); }
        return dir;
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
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int n = 0;
        foreach (var f in files)
        {
            n++;
            var name = Path.GetFileNameWithoutExtension(f);
            if (!string.IsNullOrEmpty(find)) name = name.Replace(find, with ?? "");
            name = (prefix ?? "").Replace("{n}", n.ToString("000")) + name;
            var full = name + Path.GetExtension(f);
            if (name.Trim().Length == 0 || full.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw Bad("Nama hasil tidak valid");
            var target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f)), full);
            bool same = target.Equals(Path.GetFullPath(f), StringComparison.Ordinal);
            bool clash = !same && (!taken.Add(target) || File.Exists(target) && !target.Equals(Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase));
            o.AppendLine($"{Path.GetFileName(f)}  →  {full}{(clash ? "  " + L.T("(dilewati: nama sudah ada)") : "")}");
            if (apply && !same && !clash) File.Move(f, target);
        }
        return o.ToString();
    }
}
