using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>Optional whisper.cpp CLI + ggml-tiny multilingual model (~85 MB) for offline voice dictation.</summary>
public static class WhisperPack
{
    // Pinned: "releases/latest" is v1.9.6 with no binaries, so the last release that ships whisper-bin-x64.zip is used (digest from the GitHub API, model from the HF LFS hash).
    const string BinUrl = "https://github.com/ggml-org/whisper.cpp/releases/download/b5907/whisper-bin-x64.zip";
    const string BinSha256 = "ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b";
    const string ModelUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-tiny.bin";
    const string ModelSha256 = "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21";
    static readonly string[] AllowedHosts =
    {
        "github.com", "api.github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
        "huggingface.co", "cdn-lfs.hf.co", "cdn-lfs-us-1.hf.co", "cas-bridge.xethub.hf.co",
    };

    public static string Dir => Path.Combine(Settings.Dir, "whisper");
    public static string ExePath => File.Exists(Path.Combine(Dir, "whisper-cli.exe"))
        ? Path.Combine(Dir, "whisper-cli.exe")
        : Path.Combine(Dir, "main.exe");
    public static string ModelPath => Path.Combine(Dir, "ggml-tiny.bin");
    public static string Status = "";
    public static bool Installed => File.Exists(ExePath) && File.Exists(ModelPath) && new FileInfo(ModelPath).Length > 10_000_000;

    static bool IsAllowedHost(Uri uri) => uri != null && uri.Scheme == Uri.UriSchemeHttps
        && AllowedHosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    public static async Task DownloadAsync(Action progress)
    {
        var tmpZip = PackHash.TempFile(".zip");
        var tmpModel = PackHash.TempFile(".bin");
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ZaxLet/1.5");

            await DownloadFileAsync(http, BinUrl, tmpZip, "Mengunduh whisper.cpp… {0}%", progress);
            PackHash.Verify(tmpZip, BinSha256);

            Status = L.T("Memasang whisper.cpp…"); progress();
            Directory.CreateDirectory(Dir);
            using (var zip = ZipFile.OpenRead(tmpZip))
            {
                bool gotExe = false;
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var ext = Path.GetExtension(entry.Name).ToLowerInvariant();
                    if (entry.Name.Equals("whisper-cli.exe", StringComparison.OrdinalIgnoreCase)
                        || entry.Name.Equals("main.exe", StringComparison.OrdinalIgnoreCase)
                        || ext == ".dll")
                    {
                        entry.ExtractToFile(Path.Combine(Dir, entry.Name), true);
                        if (ext == ".exe") gotExe = true;
                    }
                }
                if (!gotExe) throw new FileNotFoundException("whisper-cli.exe tidak ditemukan di arsip.");
            }

            await DownloadFileAsync(http, ModelUrl, tmpModel, "Mengunduh model suara… {0}%", progress);
            if (new FileInfo(tmpModel).Length < 10_000_000)
                throw new InvalidDataException("Model suara tidak lengkap.");
            PackHash.Verify(tmpModel, ModelSha256);
            File.Move(tmpModel, ModelPath, true);
        }
        finally
        {
            Status = "";
            try { File.Delete(tmpZip); } catch { }
            try { File.Delete(tmpModel); } catch { }
        }
    }

    static async Task DownloadFileAsync(HttpClient http, string url, string dest, string fmt, Action progress)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        if (!IsAllowedHost(resp.RequestMessage?.RequestUri))
            throw new InvalidDataException("Host unduhan tidak diizinkan.");
        long total = resp.Content.Headers.ContentLength ?? 0, got = 0;
        int last = -1;
        using var s = await resp.Content.ReadAsStreamAsync();
        using var f = File.Create(dest);
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf)) > 0)
        {
            f.Write(buf, 0, n);
            got += n;
            int pct = total > 0 ? (int)(got * 100 / total) : 0;
            if (pct != last) { last = pct; Status = L.F(fmt, pct); progress(); }
        }
    }

    public static void Remove()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
        catch (Exception ex) { App.Log(ex); }
    }
}
