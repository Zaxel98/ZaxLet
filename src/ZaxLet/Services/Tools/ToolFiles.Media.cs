using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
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
        throw Bad(FfmpegError(log));
    }

    static string FfmpegError(string log)
    {
        if (log.Contains("does not contain any stream", StringComparison.OrdinalIgnoreCase))
            return "Video tidak punya trek audio";
        var lines = log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (line == "Conversion failed!" ||
                line.StartsWith("Error opening input file", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Error opening output file", StringComparison.OrdinalIgnoreCase))
                continue;
            return L.F("ffmpeg gagal: {0}", line);
        }
        return L.F("ffmpeg gagal: {0}", lines.LastOrDefault() ?? "kesalahan tidak diketahui");
    }

    static readonly string[] None = Array.Empty<string>();
    const string EvenSize = "pad=ceil(iw/2)*2:ceil(ih/2)*2";

    public static string ExtractAudio(string src) => Ffmpeg(src, "", ".mp3", None, "-vn", "-c:a", "libmp3lame", "-q:a", "2");

    public static string CompressVideo(string src, string level) => Ffmpeg(src, "_kecil", ".mp4", None,
        "-vf", EvenSize, "-c:v", "libx264", "-crf", level switch { "Tinggi" => "23", "Kecil" => "32", _ => "28" }, "-preset", "medium", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k");

    public static string ToMp4(string src) => Ffmpeg(src, "", ".mp4", None, "-vf", EvenSize, "-c:v", "libx264", "-crf", "21", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k");

    /// <summary>Cut without re-encoding, so it is fast but snaps to the nearest keyframe.</summary>
    public static string Trim(string src, string from, string to)
    {
        var before = new List<string>();
        double? start = null, end = null;
        if (!string.IsNullOrWhiteSpace(from))
        {
            var s = from.Trim();
            if (!TryParseTime(s, out var sec)) throw Bad("Format waktu tidak valid (contoh 0:15 atau 1:02:03)");
            start = sec;
            before.AddRange(new[] { "-ss", s });
        }
        if (!string.IsNullOrWhiteSpace(to))
        {
            var s = to.Trim();
            if (!TryParseTime(s, out var sec)) throw Bad("Format waktu tidak valid (contoh 0:15 atau 1:02:03)");
            end = sec;
            before.AddRange(new[] { "-to", s });
        }
        if (before.Count == 0) throw Bad("Isi waktu mulai atau selesai (contoh 0:15)");
        if (start.HasValue && end.HasValue && start.Value >= end.Value)
            throw Bad("Waktu mulai harus lebih kecil dari waktu selesai");
        return Ffmpeg(src, "_potong", Path.GetExtension(src), before.ToArray(), "-c", "copy");
    }

    static bool TryParseTime(string s, out double seconds)
    {
        seconds = 0;
        var parts = s.Split(':');
        if (parts.Length > 3) return false;
        if (!double.TryParse(parts[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var sec) || sec < 0)
            return false;
        if (parts.Length == 1) { seconds = sec; return true; }
        if (sec >= 60 || !int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out var min) || min < 0)
            return false;
        if (parts.Length == 2) { seconds = min * 60 + sec; return true; }
        if (min >= 60 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hr) || hr < 0)
            return false;
        seconds = hr * 3600 + min * 60 + sec;
        return true;
    }

    public static string ToGif(string src, string width) => Ffmpeg(src, "", ".gif", None,
        "-vf", $"fps=10,scale={ToolOps.Int(width, 100, 1920)}:-1:flags=lanczos");

    public static string ConvertAudio(string src, string format) => Ffmpeg(src, "", "." + format.ToLowerInvariant(), None, "-vn");
}
