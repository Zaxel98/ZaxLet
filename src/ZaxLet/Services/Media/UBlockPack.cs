using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>
/// Optional uBlock Origin Lite (MV3) browser extension for WebView2 (YouTube and Spotify windows).
/// Downloaded on user request from the latest uBlockOrigin/uBOL-home release into %LOCALAPPDATA%\ZaxLet\addons\ublock.
/// </summary>
public static class UBlockPack
{
    const string LatestApi = "https://api.github.com/repos/uBlockOrigin/uBOL-home/releases/latest";
    static readonly string[] AllowedHosts = { "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com" };

    public static string Dir => Path.Combine(Settings.Dir, "addons", "ublock");
    static string Marker => Dir + ".remove";
    public static string Status = "";
    static int _busy;
    public static bool Busy => System.Threading.Volatile.Read(ref _busy) != 0;

    public static string FindManifestDir(string rootDir) => WebHosts.FindExtensionManifestDir(rootDir);

    public static bool Installed => !File.Exists(Marker) && FindManifestDir(Dir) != null;

    static bool IsAllowedHost(Uri uri) => uri != null && uri.Scheme == Uri.UriSchemeHttps
        && AllowedHosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    // Latest release so the bundled filter lists stay current; the digest GitHub publishes for the asset is verified.
    static async Task<(string Url, string Sha256)> FindLatestAsync(HttpClient http)
    {
        using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestApi));
        var assets = doc.RootElement.GetProperty("assets").EnumerateArray().ToList();
        foreach (var suffix in new[] { ".edge.zip", ".chromium.zip", ".chromium.mv3.zip" })
            foreach (var a in assets)
            {
                if (!(a.GetProperty("name").GetString() ?? "").EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                var digest = a.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
                if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) continue;
                return (a.GetProperty("browser_download_url").GetString(), digest.Substring(7));
            }
        throw new InvalidDataException(L.T("Paket uBlock Origin Lite tidak ditemukan di rilis terbaru."));
    }

    public static async Task DownloadAsync(Action progress)
    {
        if (System.Threading.Interlocked.Exchange(ref _busy, 1) != 0) return;
        var tmp = PackHash.TempFile(".zip");
        var stage = Dir + ".new";
        try
        {
            CleanPending();
            if (Directory.Exists(Dir))
            {
                if (FindManifestDir(Dir) != null) { if (File.Exists(Marker)) File.Delete(Marker); return; }
                Directory.Delete(Dir, true);
            }

            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(3) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ZaxLet/1.6");
            Status = L.T("Mencari rilis uBlock..."); progress();
            var (url, sha256) = await FindLatestAsync(http);
            Status = L.T("Mengunduh uBlock…"); progress();

            var cur = new Uri(url);
            HttpResponseMessage resp = null;
            try
            {
                for (int hop = 0; hop < 5; hop++)
                {
                    if (!IsAllowedHost(cur)) throw new InvalidDataException(L.T("Host unduhan tidak diizinkan."));
                    resp = await http.GetAsync(cur, HttpCompletionOption.ResponseHeadersRead);
                    if ((int)resp.StatusCode is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is { } next)
                    {
                        cur = next.IsAbsoluteUri ? next : new Uri(cur, next);
                        resp.Dispose();
                        resp = null;
                        continue;
                    }
                    break;
                }
                if (resp == null) throw new InvalidDataException(L.T("Terlalu banyak pengalihan saat mengunduh uBlock."));
                resp.EnsureSuccessStatusCode();
                if (!IsAllowedHost(resp.RequestMessage?.RequestUri))
                    throw new InvalidDataException(L.T("Host unduhan tidak diizinkan."));
                long total = resp.Content.Headers.ContentLength ?? 0, got = 0;
                int last = -1;
                using var s = await resp.Content.ReadAsStreamAsync();
                using var f = File.Create(tmp);
                var buf = new byte[81920]; int n;
                while ((n = await s.ReadAsync(buf)) > 0)
                {
                    f.Write(buf, 0, n); got += n;
                    int pct = total > 0 ? (int)(got * 100 / total) : 0;
                    if (pct != last) { last = pct; Status = L.F("Mengunduh uBlock… {0}%", pct); progress(); }
                }
            }
            finally { resp?.Dispose(); }

            PackHash.Verify(tmp, sha256);

            Status = L.T("Memasang uBlock…"); progress();
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            Directory.CreateDirectory(stage);
            ZipFile.ExtractToDirectory(tmp, stage, true);
            if (FindManifestDir(stage) == null) throw new InvalidDataException(L.T("Arsip uBlock tidak memuat manifest.json."));
            Directory.Move(stage, Dir);
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _busy, 0); Status = "";
            try { File.Delete(tmp); } catch { }
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
        }
    }

    public static void Remove()
    {
        try { Directory.Delete(Dir, true); }
        catch (Exception ex) { App.Log(ex); try { File.WriteAllText(Marker, ""); } catch { } }
    }

    public static void CleanPending()
    {
        if (!File.Exists(Marker)) return;
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); File.Delete(Marker); }
        catch (Exception ex) { App.Log(ex); }
    }
}
