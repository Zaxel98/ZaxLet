using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>
/// Optional features that require external downloads. Keeps the installer small: nothing is downloaded until the user clicks a button in
/// Settings > Addons. Every download has its checksum (SHA-256) verified before being installed to %LOCALAPPDATA%\ZaxLet.
/// </summary>
public sealed class Addon
{
    public string Id, Category, Name, Desc, Size;
    public Func<bool> Installed;
    public Func<string> Detail;                // extra detail (e.g. detected on PATH)
    public Func<Action, Task> Install;         // parameter: progress callback (background thread)
    public Action Remove;
    public Func<string> Progress = () => "";
    public bool Busy;
    public string Error = "";
}

public static class Addons
{
    public static readonly Addon[] All =
    {
        new Addon
        {
            Id = "romaji", Category = "Bahasa", Name = "Paket tulisan Latin (semua bahasa)", Size = "±15 MB",
            Desc = "Satu-satunya unduhan untuk tulisan Latin: kamus kanji Jepang (MeCab + IPAdic) dan tabel pinyin Mandarin. Kana, Korea, Rusia/Kiril, Yunani, dan Arab sudah ada di aplikasi tanpa unduhan.",
            Installed = () => RomajiPack.Installed,
            Install = async p => { await RomajiPack.DownloadAsync(p); IslandWindow.Instance?.Dispatcher.BeginInvoke(() => { Translit.ResetPinyin(); MediaService.I.RefreshRomaji(); }); },
            Remove = RomajiPack.Remove,
            Progress = () => RomajiPack.Status,
        },
        new Addon
        {
            Id = "webview", Category = "Media & Web", Name = "WebView + Adblock (YouTube, Spotify, WhatsApp)", Size = "±13 MB",
            Desc = "Membuka YouTube, Spotify, dan WhatsApp Web di jendela ZaxLet lengkap dengan pemblokir iklan uBlock Origin Lite (uBOLite MV3) untuk YouTube & Spotify. Memakai Edge WebView2 yang sudah ada di Windows; mati total selama jendelanya tertutup.",
            Installed = () => WebViewPack.Installed && UBlockPack.Installed,
            Install = async p =>
            {
                if (!WebViewPack.Installed) await WebViewPack.DownloadAsync(p);
                if (!UBlockPack.Installed) await UBlockPack.DownloadAsync(p);
            },
            Remove = () => { WebPlayer.Close(); UBlockPack.Remove(); WebViewPack.Remove(); },
            Progress = () => !string.IsNullOrEmpty(WebViewPack.Status) ? WebViewPack.Status : UBlockPack.Status,
        },
        new Addon
        {
            Id = "ffmpeg", Category = "Media & Web", Name = "ffmpeg (alat Media)", Size = "±100 MB",
            Desc = "Untuk alat Media (ambil audio, kompres video, ubah ke MP4, potong video, video ke GIF, ubah format audio). Rekam layar, termasuk dengan mikrofon, dan tangkapan layar tidak memerlukannya.",
            Installed = () => CaptureService.FindFfmpeg() != null,
            Detail = () => File.Exists(FfmpegPack.Exe) ? "" : CaptureService.FindFfmpeg() is { } p ? "terdeteksi: " + p : "",
            Install = FfmpegPack.DownloadAsync,
            Remove = FfmpegPack.Remove,
            Progress = () => FfmpegPack.Status,
        },
        new Addon
        {
            Id = "bgremove", Category = "AI Offline", Name = "Hapus latar AI (offline)", Size = "±5 MB",
            Desc = "Model AI lokal (u2netp.onnx) untuk menghapus latar belakang foto di Studio Gambar tanpa internet.",
            Installed = () => BgRemovePack.Installed,
            Install = BgRemovePack.DownloadAsync,
            Remove = BgRemovePack.Remove,
            Progress = () => BgRemovePack.Status,
        },
        new Addon
        {
            Id = "whisper", Category = "AI Offline", Name = "Dikte suara offline (Whisper)", Size = "±85 MB",
            Desc = "Transkripsi suara lokal (whisper.cpp + model tiny) untuk mengetik cepat ke kursor aktif lewat pintasan atau tab Tangkap.",
            Installed = () => WhisperPack.Installed,
            Install = WhisperPack.DownloadAsync,
            Remove = WhisperPack.Remove,
            Progress = () => WhisperPack.Status,
        },
    };
}

/// <summary>ffmpeg from gyan.dev ("essentials" build, also linked from the official ffmpeg.org site). Hash is read from the .sha256 file on the same server.</summary>
public static class FfmpegPack
{
    const string Url = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";
    public static string Exe => Path.Combine(Settings.Dir, "ffmpeg.exe");
    public static string Status = "";

    public static async Task DownloadAsync(Action progress)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "zaxlet-ffmpeg.zip");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
            Status = L.T("Mengambil sidik jari…"); progress();
            var want = (await http.GetStringAsync(Url + ".sha256")).Trim().Split(' ', '\n', '\r')[0];
            if (want.Length != 64) throw new InvalidDataException("Sidik jari ffmpeg tidak terbaca.");

            using (var resp = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead))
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
                    if (pct != last) { last = pct; Status = L.F("Mengunduh ffmpeg… {0}%", pct); progress(); }
                }
            }
            Status = L.T("Memeriksa berkas…"); progress();
            string have;
            using (var f = File.OpenRead(tmp)) have = Convert.ToHexString(await SHA256.HashDataAsync(f));
            if (!have.Equals(want, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Sidik jari ffmpeg tidak cocok; unduhan dibatalkan.");

            Status = L.T("Memasang ffmpeg…"); progress();
            using var zip = ZipFile.OpenRead(tmp);
            var e = zip.Entries.FirstOrDefault(x => x.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase)) ?? throw new FileNotFoundException("ffmpeg.exe tidak ada di arsip.");
            Directory.CreateDirectory(Settings.Dir);
            e.ExtractToFile(Exe, true);
        }
        finally
        {
            Status = "";
            try { File.Delete(tmp); } catch { }
        }
    }

    public static void Remove() { try { File.Delete(Exe); } catch (Exception ex) { App.Log(ex); } }
}
