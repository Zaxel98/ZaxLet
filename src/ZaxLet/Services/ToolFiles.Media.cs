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
    // ---------- media (ffmpeg) ----------

    static string Ffmpeg(string src, string suffix, string ext, string[] before, params string[] after)
    {
        var exe = CaptureService.FindFfmpeg() ?? throw Bad("Butuh ffmpeg: pasang di Pengaturan, bagian Add-on");
        var target = Beside(src, suffix, ext);
        var psi = new ProcessStartInfo(exe) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in new[] { "-hide_banner", "-nostdin", "-n" }.Concat(before).Concat(new[] { "-i", src }).Concat(after).Append(target))
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        var log = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode == 0) return target;
        try { File.Delete(target); } catch (IOException) { }
        throw new FormatException(L.F("ffmpeg gagal: {0}", log.Trim().Split('\n').Last().Trim()));
    }

    static readonly string[] None = Array.Empty<string>();

    public static string ExtractAudio(string src) => Ffmpeg(src, "", ".mp3", None, "-vn", "-c:a", "libmp3lame", "-q:a", "2");

    public static string CompressVideo(string src, string level) => Ffmpeg(src, "_kecil", ".mp4", None,
        "-c:v", "libx264", "-crf", level switch { "Tinggi" => "23", "Kecil" => "32", _ => "28" }, "-preset", "medium", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k");

    public static string ToMp4(string src) => Ffmpeg(src, "", ".mp4", None, "-c:v", "libx264", "-crf", "21", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k");

    /// <summary>Cut without re-encoding, so it is fast but snaps to the nearest keyframe.</summary>
    public static string Trim(string src, string from, string to)
    {
        var before = new List<string>();
        if (!string.IsNullOrWhiteSpace(from)) before.AddRange(new[] { "-ss", from.Trim() });
        if (!string.IsNullOrWhiteSpace(to)) before.AddRange(new[] { "-to", to.Trim() });
        if (before.Count == 0) throw Bad("Isi waktu mulai atau selesai (contoh 0:15)");
        return Ffmpeg(src, "_potong", Path.GetExtension(src), before.ToArray(), "-c", "copy");
    }

    public static string ToGif(string src, string width) => Ffmpeg(src, "", ".gif", None,
        "-vf", $"fps=10,scale={ToolOps.Int(width, 100, 1920)}:-1:flags=lanczos");

    public static string ConvertAudio(string src, string format) => Ffmpeg(src, "", "." + format.ToLowerInvariant(), None, "-vn");
}
