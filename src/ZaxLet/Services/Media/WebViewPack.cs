using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace ZaxLet;

/// <summary>
/// The Microsoft.Web.WebView2 files behind the YouTube/Spotify window, taken from the official NuGet package (pinned version and SHA-256).
/// ZaxLet compiles against them but ships none: nothing is downloaded until the user asks (Settings > Addons, or the first press of the
/// YouTube/Spotify button). The browser itself is the Edge WebView2 runtime that Windows already has.
/// </summary>
public static class WebViewPack
{
    const string Ver = "1.0.4370.26";
    const string Url = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/" + Ver + "/microsoft.web.webview2." + Ver + ".nupkg";
    const string Sha256 = "1c0dacac84b70109b3fd42f90c53a0ba942abc3a87590d7a4e0ccd86e4a06cf4";

    public static string Dir => Path.Combine(Settings.Dir, "addons", "webview2");
    static string Marker => Dir + ".remove";   // files were in use when removing: deleted at the next start
    static string Loader => Path.Combine(Dir, "WebView2Loader.dll");
    public static string Status = "";
    public static bool Busy;

    static bool Complete() => File.Exists(Loader) && File.Exists(Path.Combine(Dir, "Microsoft.Web.WebView2.Core.dll")) && File.Exists(Path.Combine(Dir, "Microsoft.Web.WebView2.Wpf.dll"));
    public static bool Installed => !File.Exists(Marker) && Complete();

    static bool _hooked;

    /// <summary>Lets the runtime find the downloaded assemblies and the native loader. Call before the first use of a WebView2 type.</summary>
    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var n = new AssemblyName(e.Name).Name;
            var f = Path.Combine(Dir, n + ".dll");
            return n.StartsWith("Microsoft.Web.WebView2.", StringComparison.Ordinal) && File.Exists(f) ? Assembly.LoadFrom(f) : null;
        };
        NativeLibrary.Load(Loader);   // the managed DLL imports "WebView2Loader.dll" by name: a module that is already loaded wins
    }

    static string Arch => RuntimeInformation.ProcessArchitecture switch { Architecture.Arm64 => "win-arm64", Architecture.X86 => "win-x86", _ => "win-x64" };

    public static async Task DownloadAsync(Action progress)
    {
        if (Busy) return;
        Busy = true;
        var tmp = Path.Combine(Path.GetTempPath(), "zaxlet-webview2.nupkg");
        var stage = Dir + ".new";
        try
        {
            CleanPending();
            if (Directory.Exists(Dir))
            {
                // removed earlier in this session but the DLLs are still loaded: they are the pinned files, so just cancel the removal
                if (Complete()) { if (File.Exists(Marker)) File.Delete(Marker); return; }
                throw new IOException(L.T("Berkas WebView lama masih dipakai: mulai ulang ZaxLet lalu coba lagi"));
            }
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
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
                    if (pct != last) { last = pct; Status = L.F("Mengunduh WebView… {0}%", pct); progress(); }
                }
            }
            Status = L.T("Memeriksa berkas…"); progress();
            string have;
            using (var f = File.OpenRead(tmp)) have = Convert.ToHexString(await SHA256.HashDataAsync(f));
            if (!have.Equals(Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("Sidik jari WebView tidak cocok; unduhan dibatalkan."));

            Status = L.T("Memasang WebView…"); progress();
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            Directory.CreateDirectory(stage);
            using (var zip = ZipFile.OpenRead(tmp))
                foreach (var (entry, name) in new[]
                {
                    ("lib_manual/netcoreapp3.0/Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Core.dll"),
                    ("lib_manual/net5.0-windows10.0.17763.0/Microsoft.Web.WebView2.Wpf.dll", "Microsoft.Web.WebView2.Wpf.dll"),
                    ("runtimes/" + Arch + "/native/WebView2Loader.dll", "WebView2Loader.dll"),
                    ("LICENSE.txt", "LICENSE.txt"),
                })
                    (zip.GetEntry(entry) ?? throw new FileNotFoundException(entry)).ExtractToFile(Path.Combine(stage, name), true);
            Directory.Move(stage, Dir);
        }
        finally
        {
            Busy = false; Status = "";
            try { File.Delete(tmp); } catch { }
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
        }
    }

    public static void Remove()
    {
        try { Directory.Delete(Dir, true); }
        catch (Exception ex) { App.Log(ex); try { File.WriteAllText(Marker, ""); } catch { } }
    }

    /// <summary>Finishes a removal that had to wait because this session had the files loaded.</summary>
    public static void CleanPending()
    {
        if (!File.Exists(Marker)) return;
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); File.Delete(Marker); }
        catch (Exception ex) { App.Log(ex); }
    }
}

/// <summary>Entry point for the YouTube/Spotify buttons. Only this class is touched while the addon is missing: the WebView2 types stay unloaded.</summary>
public static class WebPlayer
{
    static bool _used;

    public static void Open(string site)
    {
        if (WebViewPack.Installed) { Show(site); return; }
        if (WebViewPack.Busy) return;
        IslandWindow.Instance?.Alert(L.T("WebView belum dipasang (±8 MB, sekali saja). Klik untuk memasang lalu membuka."), 12, () => _ = InstallAndOpen(site), false);
    }

    static async Task InstallAndOpen(string site)
    {
        try
        {
            IslandWindow.Instance?.Alert(L.T("Mengunduh WebView…"), 4, null, false);
            await WebViewPack.DownloadAsync(() => { });
            Show(site);
        }
        catch (Exception ex) { App.Log(ex); IslandWindow.Instance?.Alert(L.T("Gagal: ") + ex.Message, 8, null, false); }
    }

    // NoInlining keeps the WebView2 types out of any method that runs while the addon is missing.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Show(string site) { WebViewPack.Hook(); _used = true; WebPlayerWindow.Open(site); }

    public static void Close() { if (_used) CloseIt(); }

    /// <summary>True while that site's player window exists (also minimized to the tray). Touches no WebView2 type until a window was opened.</summary>
    public static bool IsOpen(string site) => _used && IsOpenIt(site);

    public static void Restore(string site) { if (_used) RestoreIt(site); }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool IsOpenIt(string site) => WebPlayerWindow.IsOpen(site);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RestoreIt(string site) => WebPlayerWindow.Restore(site);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CloseIt() => WebPlayerWindow.CloseIt();
}
