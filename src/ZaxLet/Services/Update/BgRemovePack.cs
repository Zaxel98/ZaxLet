using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>Optional U2-NetP ONNX model (~4.7 MB) for offline AI background removal.</summary>
public static class BgRemovePack
{
    const string Url = "https://github.com/danielgatis/rembg/releases/download/v0.0.0/u2netp.onnx";
    // Pinned from the file served on 2026-12-09 (the release publishes no digest).
    const string Sha256 = "309C8469258DDA742793DCE0EBEA8E6DD393174F89934733ECC8B14C76F4DDD8";
    static readonly string[] AllowedHosts = { "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com" };

    public static string Dir => Path.Combine(Settings.Dir, "bgremove");
    public static string ModelPath => Path.Combine(Dir, "u2netp.onnx");
    public static string Status = "";
    public static bool Installed => File.Exists(ModelPath) && new FileInfo(ModelPath).Length > 1_000_000;

    static bool IsAllowedHost(Uri uri) => uri != null && uri.Scheme == Uri.UriSchemeHttps
        && AllowedHosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    public static async Task DownloadAsync(Action progress)
    {
        var tmp = PackHash.TempFile(".onnx");
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(10) };
            Status = L.T("Mengunduh model AI…"); progress();
            using (var resp = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                if (!IsAllowedHost(resp.RequestMessage?.RequestUri))
                    throw new InvalidDataException("Host unduhan tidak diizinkan.");
                long total = resp.Content.Headers.ContentLength ?? 0, got = 0;
                int last = -1;
                using var s = await resp.Content.ReadAsStreamAsync();
                using var f = File.Create(tmp);
                var buf = new byte[81920];
                int n;
                while ((n = await s.ReadAsync(buf)) > 0)
                {
                    f.Write(buf, 0, n);
                    got += n;
                    int pct = total > 0 ? (int)(got * 100 / total) : 0;
                    if (pct != last) { last = pct; Status = L.F("Mengunduh model AI… {0}%", pct); progress(); }
                }
            }
            if (new FileInfo(tmp).Length < 1_000_000)
                throw new InvalidDataException("Berkas model tidak lengkap.");
            PackHash.Verify(tmp, Sha256);
            Directory.CreateDirectory(Dir);
            File.Move(tmp, ModelPath, true);
        }
        finally
        {
            Status = "";
            try { File.Delete(tmp); } catch { }
        }
    }

    public static void Remove()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
        catch (Exception ex) { App.Log(ex); }
    }
}
