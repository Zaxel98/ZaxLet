using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>
/// Optional uBlock Origin Lite (MV3) browser extension for WebView2 (YouTube and Spotify windows).
/// Downloaded on user request from uBlockOrigin/uBOL-home releases into %LOCALAPPDATA%\ZaxLet\addons\ublock.
/// </summary>
public static class UBlockPack
{
    const string LatestApi = "https://api.github.com/repos/uBlockOrigin/uBOL-home/releases/latest";

    public static string Dir => Path.Combine(Settings.Dir, "addons", "ublock");
    static string Marker => Dir + ".remove";
    public static string Status = "";
    static int _busy;
    public static bool Busy => System.Threading.Volatile.Read(ref _busy) != 0;

    public static string FindManifestDir(string rootDir) => WebHosts.FindExtensionManifestDir(rootDir);

    public static bool Installed => !File.Exists(Marker) && FindManifestDir(Dir) != null;

    public static async Task DownloadAsync(Action progress)
    {
        if (System.Threading.Interlocked.Exchange(ref _busy, 1) != 0) return;
        var tmp = Path.Combine(Path.GetTempPath(), "zaxlet-ublock.zip");
        var stage = Dir + ".new";
        try
        {
            CleanPending();
            if (Directory.Exists(Dir))
            {
                if (FindManifestDir(Dir) != null) { if (File.Exists(Marker)) File.Delete(Marker); return; }
                Directory.Delete(Dir, true);
            }

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ZaxLet/1.5");
            Status = L.T("Mencari rilis uBlock..."); progress();
            using var relDoc = JsonDocument.Parse(await http.GetStringAsync(LatestApi));
            string assetUrl = null, fallbackUrl = null;
            if (relDoc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
                    if (!a.TryGetProperty("browser_download_url", out var dl) || dl.ValueKind != JsonValueKind.String) continue;
                    if (name.EndsWith(".edge.zip", StringComparison.OrdinalIgnoreCase)) { assetUrl = dl.GetString(); break; }
                    if (fallbackUrl == null && (name.EndsWith(".chromium.zip", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".chromium.mv3.zip", StringComparison.OrdinalIgnoreCase)))
                        fallbackUrl = dl.GetString();
                }
            }
            assetUrl ??= fallbackUrl;
            if (string.IsNullOrEmpty(assetUrl) || !Uri.TryCreate(assetUrl, UriKind.Absolute, out var au) || au.Scheme != Uri.UriSchemeHttps
                || (!au.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && !au.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException(L.T("Paket uBlock Origin Lite tidak ditemukan di rilis terbaru."));

            using (var resp = await http.GetAsync(assetUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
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
