using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ZaxLet;

/// <summary>
/// YouTube, Spotify, and WhatsApp Web, each in its own locked WebView2 window (the Windows Edge runtime, nothing shipped); multiple can be open at once.
/// The windows share one WebView2 environment, so one browser process group and one sign-in (<c>Settings.Dir\web</c>), and all the code below.
/// A WebView only exists while its window is open: the browser processes are children of ZaxLet and are gone when the last window closes.
/// Minimized = off to the tray: view hidden (no painting or video decoding), low memory target, periodic garbage collection.
/// </summary>
public sealed class WebPlayerWindow : Window
{
    static readonly System.Collections.Generic.Dictionary<string, WebPlayerWindow> Wins = new();
    static System.Threading.Tasks.Task<CoreWebView2Environment> _envTask;   // one environment for every window

    // Third-party ad hosts + YouTube ad-only endpoints (Brave Shields / EasyList noop rules).
    static readonly string[] AdHosts = { "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com" };
    static readonly string[] YtAdPaths = { "/pagead/", "/api/stats/ads", "/ptracking", "/get_midroll_info" };

    sealed record Snap(string Title, YtProgress.Reading R, DateTime At);
    volatile Snap _snap;

    readonly WebView2 _wv = new();
    readonly DispatcherTimer _posT = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer _gcT = new() { Interval = TimeSpan.FromSeconds(30) };
    CoreWebView2Environment _env;
    readonly string _site;
    bool _hidden, _closed;
    bool IsMedia => _site != "whatsapp";

    public static void CloseIt() { WebPlayerWindow[] list; lock (Wins) list = System.Linq.Enumerable.ToArray(Wins.Values); foreach (var w in list) w.Close(); }

    /// <summary>True while that site's window exists (shown, or minimized to the tray).</summary>
    public static bool IsOpen(string site) { lock (Wins) return Wins.ContainsKey(site); }

    public static void Open(string site)
    {
        UsageHook.Hit("web-" + site);
        lock (Wins) { if (!Wins.ContainsKey(site)) Wins[site] = new WebPlayerWindow(site); }
        Restore(site);
    }

    // The island reads the position of the playing window's player from here (Windows reports 0 for WebView2 media sessions).
    static YtProgress.Reading External(string title)
    {
        lock (Wins)
            foreach (var w in Wins.Values)
                if (w._snap is { } s && s.Title == title && DateTime.UtcNow - s.At < TimeSpan.FromSeconds(6)) return s.R;
        return null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    const int SW_HIDE = 0, SW_SHOWMAXIMIZED = 3, SW_RESTORE = 9;

    /// <summary>
    /// Brings the window back from the tray (minimizing hides it there). Used by the tray menu and the Media tab buttons.
    /// Plain Win32 on purpose: WPF's Hide()/Show() leaves its own window state out of step, so a second minimize raises no StateChanged.
    /// </summary>
    public static void Restore(string site)
    {
        WebPlayerWindow w;
        lock (Wins) if (!Wins.TryGetValue(site, out w)) return;
        var h = new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();
        if (!w.IsVisible) w.Show();   // first time only: WPF never shows it again once it has, the hide below is raw Win32
        ShowWindow(h, w._full ? SW_SHOWMAXIMIZED : SW_RESTORE);
        Native.SetForegroundWindow(h);
    }

    WebPlayerWindow(string site)
    {
        _site = site;
        Title = "ZaxLet · " + SiteName(site);
        Width = 1100; Height = Math.Min(740, SystemParameters.WorkArea.Height - 20); MinWidth = 640; MinHeight = 420;
        if (Wins.Count > 0)   // second window: offset from the first so they do not sit exactly on top of each other
        {
            var b = System.Linq.Enumerable.First(Wins.Values).RestoreBounds;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Math.Min(b.Left + 40, SystemParameters.WorkArea.Right - Width);
            Top = Math.Min(b.Top + 40, SystemParameters.WorkArea.Bottom - Height);
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UI.WinBg;
        Icon = SiteIcon(site);
        Content = _wv;
        _wv.DefaultBackgroundColor = System.Drawing.Color.Black;
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        Loaded += async (_, _) => await InitAsync();
        Closed += (_, _) => Cleanup();
        _posT.Tick += async (_, _) => await ReadPosAsync();
        _gcT.Tick += async (_, _) => { await CollectAsync(); await TrimRendererAsync(); };
        if (IsMedia) YtProgress.External = External;
    }

    // Title-bar and taskbar icon: the site's own logo.
    static System.Windows.Media.ImageSource SiteIcon(string site)
    {
        var logo = BrandIcons.Get(site);
        double k = 64 / Math.Max(logo.Width, logo.Height), w = logo.Width * k, h = logo.Height * k;
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawImage(logo, new Rect((64 - w) / 2, (64 - h) / 2, w, h));
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(64, 64, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    static string SiteName(string site) => site switch { "spotify" => "Spotify", "whatsapp" => "WhatsApp Web", _ => "YouTube" };
    static string Home(string site) => site switch { "spotify" => "https://open.spotify.com/", "whatsapp" => "https://web.whatsapp.com/", _ => "https://www.youtube.com/" };
    static string SiteHost(string site) => site switch { "spotify" => "spotify.com", "whatsapp" => "whatsapp.com", _ => "youtube.com" };

    static System.Threading.Tasks.Task<CoreWebView2Environment> SharedEnv()
    {
        var args = "--autoplay-policy=no-user-gesture-required --enable-low-end-device-mode --disable-background-networking --disable-sync "
            + "--disable-component-update --disable-default-apps "
            + "--disable-features=Translate,BackForwardCache,MediaRouter,OptimizationHints";
        var opts = new CoreWebView2EnvironmentOptions(args) { AreBrowserExtensionsEnabled = true };
        return _envTask ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Dir, "web"), opts);
    }

    async System.Threading.Tasks.Task InitAsync()
    {
        try
        {
            _env = await SharedEnv();
            if (IsMedia) await _wv.EnsureCoreWebView2Async(_env);
            else
            {
                var co = _env.CreateCoreWebView2ControllerOptions();
                co.ProfileName = "whatsapp";
                await _wv.EnsureCoreWebView2Async(_env, co);
            }
            if (_closed) return;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _envTask = null;   // do not cache a failed environment: the next press tries again
            IslandWindow.Instance?.Alert(L.T("WebView2 belum terpasang di Windows ini"), 6, null, false);
            Close();
            return;
        }
        if (_closed) return;
        var c = _wv.CoreWebView2;
        c.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
        c.MemoryUsageTargetLevel = _hidden ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        if (IsMedia && UBlockPack.FindManifestDir(UBlockPack.Dir) is { } extDir)
        {
            try
            {
                var existing = await c.Profile.GetBrowserExtensionsAsync();
                if (!System.Linq.Enumerable.Any(existing, x => x.Name.Contains("uBlock", StringComparison.OrdinalIgnoreCase)))
                    await c.Profile.AddBrowserExtensionAsync(extDir);
            }
            catch (Exception ex) { App.Log(ex); }
        }
        if (_closed) return;
        if (IsMedia)
        {
            await c.AddScriptToExecuteOnDocumentCreatedAsync(Script);
            if (_closed) return;

            foreach (var h in AdHosts) c.AddWebResourceRequestedFilter("*://*." + h + "/*", CoreWebView2WebResourceContext.All);
            foreach (var p in YtAdPaths) c.AddWebResourceRequestedFilter("*://*.youtube.com" + p + "*", CoreWebView2WebResourceContext.All);
            c.WebResourceRequested += (_, e) =>
            {
                var uri = e.Request.Uri;
                foreach (var p in YtAdPaths)
                    if (uri.Contains(p, StringComparison.Ordinal)) { e.Response = _env.CreateWebResourceResponse(Stream.Null, 200, "OK", "Content-Type: text/plain"); return; }
                foreach (var h in AdHosts)
                    if (uri.Contains(h, StringComparison.Ordinal)) { e.Response = _env.CreateWebResourceResponse(null, 403, "Blocked", ""); return; }
            };
        }
        else
        {
            await c.Profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Notifications, "https://web.whatsapp.com", CoreWebView2PermissionState.Allow);
            if (_closed) return;
            await c.AddScriptToExecuteOnDocumentCreatedAsync(WaNotifScript);
            if (_closed) return;
            c.WebMessageReceived += (_, e) => OnWaMessage(e.TryGetWebMessageAsString());
        }

        // Locked shell: no other sites, popups, downloads (except WhatsApp Web), permission prompts, menus or browser shortcuts.
        c.NavigationStarting += (_, e) => { if (!WebHosts.IsAllowed(e.Uri)) e.Cancel = true; };
        c.NewWindowRequested += (_, e) => { e.Handled = true; if (WebHosts.IsAllowed(e.Uri)) c.Navigate(e.Uri); };
        c.DownloadStarting += (_, e) => { if (IsMedia) e.Cancel = true; };
        c.ContainsFullScreenElementChanged += (_, _) => SetFullScreen(c.ContainsFullScreenElement);   // the page's fullscreen button covers the whole screen, not just this window
        c.PermissionRequested += (_, e) =>
        {
            if (!IsMedia && e.PermissionKind == CoreWebView2PermissionKind.Notifications)
            {
                e.State = CoreWebView2PermissionState.Allow;
                e.SavesInProfile = true;
                e.Handled = true;
            }
            else e.State = CoreWebView2PermissionState.Deny;
        };
        var s = c.Settings;
        s.AreDefaultContextMenusEnabled = false; s.AreBrowserAcceleratorKeysEnabled = false; s.IsZoomControlEnabled = false;
        s.AreDevToolsEnabled = false; s.IsStatusBarEnabled = false; s.IsPasswordAutosaveEnabled = false; s.IsGeneralAutofillEnabled = false;
        s.IsBuiltInErrorPageEnabled = false; s.IsSwipeNavigationEnabled = false; s.IsPinchZoomEnabled = false;

        c.Navigate(Home(_site));
        if (IsMedia) _posT.Start();
        if (_hidden) _gcT.Start();
    }

    WindowState _preState;
    bool _full;

    void SetFullScreen(bool on)
    {
        if (on == _full) return;
        _full = on;
        if (on)
        {
            _preState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true;
            WindowState = WindowState.Normal; WindowState = WindowState.Maximized;   // re-maximize so the borderless window takes the whole monitor, taskbar included
        }
        else
        {
            Topmost = false; ResizeMode = ResizeMode.CanResize; WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _preState;
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        SyncState();
    }

    // Minimize -> music mode and off to the tray (SW_HIDE removes the taskbar button too).
    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0005 && wParam == (IntPtr)1)   // WM_SIZE, SIZE_MINIMIZED
            Dispatcher.BeginInvoke(() => { if (!_closed && WindowState == WindowState.Minimized) ShowWindow(hwnd, SW_HIDE); });
        return IntPtr.Zero;
    }

    void SyncState()
    {
        bool min = WindowState == WindowState.Minimized;
        if (min == _hidden) return;
        _hidden = min;
        _wv.Visibility = min ? Visibility.Hidden : Visibility.Visible;
        if (_wv.CoreWebView2 != null)
            _wv.CoreWebView2.MemoryUsageTargetLevel = min ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        if (min) { _gcT.Start(); _ = TrimSoonAsync(); }
        else _gcT.Stop();
    }

    async System.Threading.Tasks.Task TrimSoonAsync()
    {
        await System.Threading.Tasks.Task.Delay(1000);
        if (_closed || !_hidden) return;
        await CollectAsync();
        await TrimRendererAsync();
        await System.Threading.Tasks.Task.Delay(7000);
        if (_closed || !_hidden) return;
        await TrimRendererAsync();
    }

    async System.Threading.Tasks.Task TrimRendererAsync()
    {
        if (_closed || !_hidden || _env == null) return;
        try
        {
            var host = SiteHost(_site);
            bool allHidden;
            lock (Wins) allHidden = System.Linq.Enumerable.All(Wins.Values, w => w._hidden);
            foreach (var p in await _env.GetProcessExtendedInfosAsync())
            {
                if (allHidden && p.ProcessInfo.Kind == CoreWebView2ProcessKind.Gpu)
                {
                    Native.TrimProcess(p.ProcessInfo.ProcessId);
                    continue;
                }
                if (p.ProcessInfo.Kind != CoreWebView2ProcessKind.Renderer) continue;
                if (System.Linq.Enumerable.Any(p.AssociatedFrameInfos, f => f.Source != null && f.Source.Contains(host, StringComparison.OrdinalIgnoreCase)))
                    Native.TrimProcess(p.ProcessInfo.ProcessId);
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // Only garbage collection is safe here: purging JavaScript memory stops playback.
    async System.Threading.Tasks.Task CollectAsync()
    {
        if (_closed) return;
        try
        {
            var c = _wv.CoreWebView2;
            if (c == null) return;
            await c.CallDevToolsProtocolMethodAsync("HeapProfiler.enable", "{}");
            await c.CallDevToolsProtocolMethodAsync("HeapProfiler.collectGarbage", "{}");
        }
        catch (Exception ex) { App.Log(ex); }
    }

    void OnWaMessage(string raw)
    {
        if (_closed || !Settings.Cur.NotifOn || (IsActive && !_hidden)) return;
        if ((DateTime.UtcNow - PhoneNotifs.LastWaAt).TotalSeconds < 6) return;
        try
        {
            using var d = JsonDocument.Parse(raw);
            var r = d.RootElement;
            var t = r.TryGetProperty("t", out var te) ? te.GetString()?.Trim() : "";
            var b = r.TryGetProperty("b", out var be) ? be.GetString()?.Trim() : "";
            if (!string.IsNullOrWhiteSpace(t) || !string.IsNullOrWhiteSpace(b))
                PhoneNotifs.PostWebWhatsApp(t, b);
        }
        catch { }
    }

    async System.Threading.Tasks.Task ReadPosAsync()
    {
        try
        {
            var c = _wv.CoreWebView2;
            if (c == null) return;
            var json = await c.ExecuteScriptAsync("window.__zxPos&&window.__zxPos()");
            using var d = JsonDocument.Parse(json);
            var a = d.RootElement;
            if (a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 3) return;
            double pos = a[1].GetDouble(), dur = a[2].GetDouble();
            if (dur < 5) return;
            _snap = new Snap(a[0].GetString()?.Trim() ?? "", new YtProgress.Reading(Math.Floor(pos), dur), DateTime.UtcNow);
        }
        catch (Exception) { /* page is navigating, the browser is busy or the window is closing: the next tick tries again */ }
    }

    void Cleanup()
    {
        _closed = true;
        _posT.Stop(); _gcT.Stop();
        lock (Wins)
        {
            if (Wins.TryGetValue(_site, out var me) && me == this) Wins.Remove(_site);
            if (Wins.Count == 0) { YtProgress.External = null; _envTask = null; }
        }
        _snap = null;
        _wv.Dispose();   // the last window to close ends the WebView2 browser processes: nothing of this stays under ZaxLet
    }

    const string WaNotifScript = """
(() => {
  if (window.__zxWa) return;
  window.__zxWa = true;
  const send = (t, b) => { try { window.chrome?.webview?.postMessage(JSON.stringify({ t: String(t || ''), b: String(b || '') })); } catch {} };
  const Orig = window.Notification;
  if (Orig) {
    class ZxNotif extends EventTarget {
      static get permission() { return Orig.permission; }
      static requestPermission(cb) { return Orig.requestPermission(cb); }
      constructor(title, opts = {}) {
        super();
        this.title = title || '';
        this.body = (opts && opts.body) || '';
        send(this.title, this.body);
      }
      close() {}
    }
    window.Notification = ZxNotif;
  }
  const sw = window.ServiceWorkerRegistration && ServiceWorkerRegistration.prototype;
  if (sw && sw.showNotification) {
    sw.showNotification = function (title, opts = {}) {
      send(title, opts && opts.body);
      return Promise.resolve();
    };
  }
})();
""";

    // Combined with uBlock Origin Lite DNR: YouTube JSON ad-pruning, cosmetic CSS hiding, 150ms fallback skipper, NonStop, and __zxPos().
    const string Script = """
(() => {
  if (window.__zx) return;
  const z = window.__zx = { inAd: false, wasMuted: false };
  const yt = /(^|\.)youtube\.com$/.test(location.hostname);
  const sp = /(^|\.)spotify\.com$/.test(location.hostname);
  const q = (s) => document.querySelector(s);
  if (yt) {
    const AD_KEYS = ['adPlacements', 'playerAds', 'adSlots', 'adBreakHeartbeatParams'];
    const prune = (o, depth = 0) => {
      if (!o || typeof o !== 'object' || depth > 4) return o;
      for (const k of AD_KEYS) if (k in o) delete o[k];
      if (o.auxiliaryUi?.messageRenderers?.enforcementMessageViewModel)
        delete o.auxiliaryUi.messageRenderers.enforcementMessageViewModel;
      if (o.playerResponse && typeof o.playerResponse === 'object') prune(o.playerResponse, depth + 1);
      return o;
    };
    const trapProp = (name) => {
      let val = prune(window[name]);
      try {
        Object.defineProperty(window, name, {
          configurable: true,
          get: () => val,
          set: (v) => { val = prune(v); }
        });
      } catch {}
    };
    trapProp('ytInitialPlayerResponse');
    trapProp('ytInitialData');
    const origParse = JSON.parse;
    JSON.parse = function () {
      const r = origParse.apply(this, arguments);
      if (r && typeof r === 'object' && ('adPlacements' in r || 'playerAds' in r || 'adSlots' in r || 'playerResponse' in r)) prune(r);
      return r;
    };
    const origResJson = Response.prototype.json;
    if (origResJson) {
      Response.prototype.json = async function () {
        const data = await origResJson.apply(this, arguments);
        return prune(data);
      };
    }
    const origFetch = window.fetch;
    if (origFetch) {
      window.fetch = async function (input) {
        const res = await origFetch.apply(this, arguments);
        try {
          const url = typeof input === 'string' ? input : (input && input.url) || '';
          if (url.includes('/youtubei/v1/player') || url.includes('/youtubei/v1/next') || url.includes('/youtubei/v1/reel/')) {
            const data = origParse(await res.clone().text());
            prune(data);
            return new Response(JSON.stringify(data), { status: res.status, statusText: res.statusText, headers: res.headers });
          }
        } catch {}
        return res;
      };
    }
    const st = document.createElement('style');
    st.textContent = '#masthead-ad,#player-ads,ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,ytd-banner-promo-renderer,'
      + 'ytd-statement-banner-renderer,ytd-display-ad-renderer,ytd-promoted-sparkles-web-renderer,ytd-companion-slot-renderer,'
      + 'ytd-action-companion-ad-renderer,ytd-promoted-video-renderer,ytd-enforcement-message-view-model,'
      + '.ytp-ad-overlay-container,.ytp-ad-text-overlay,.ytp-ad-module{display:none!important}';
    const addCss = () => (document.head || document.documentElement).appendChild(st);
    if (document.documentElement) addCss(); else document.addEventListener('DOMContentLoaded', addCss, { once: true });
    setInterval(() => {
      const enf = q('ytd-enforcement-message-view-model');
      if (enf) {
        (enf.closest('tp-yt-paper-dialog') || enf).remove();
        document.querySelectorAll('tp-yt-iron-overlay-backdrop').forEach(el => el.remove());
        if (document.body) document.body.style.overflow = '';
        const vid = q('video');
        if (vid && vid.paused) vid.play().catch(() => {});
      }
      const p = q('#movie_player') || q('.html5-video-player');
      const v = q('video');
      if (!p || !v) return;
      if (p.classList.contains('ad-showing') || p.classList.contains('ad-interrupting')) {
        if (!z.inAd) { z.inAd = true; z.wasMuted = v.muted; v.muted = true; }
        const b = q('.ytp-skip-ad-button,.ytp-ad-skip-button,.ytp-ad-skip-button-modern,.ytp-ad-skip-button-container button,.ytp-skip-ad-button__text');
        if (b) b.click();
        else if (isFinite(v.duration) && v.duration > 0) { v.playbackRate = 16; v.currentTime = Math.max(0, v.duration - 0.05); }
      } else if (z.inAd) { z.inAd = false; if (v.playbackRate === 16) v.playbackRate = 1; v.muted = z.wasMuted; }
    }, 150);
    setInterval(() => {
      window._lact = Date.now();
      const d = q('ytmusic-you-there-renderer') || q('yt-confirm-dialog-renderer');
      const b = d && d.querySelector('#confirm-button button,#confirm-button,button');
      if (b) b.click();
    }, 15000);
  }
  const clock = (s) => { const m = (s || '').trim().split(':').map(Number); return m.some(isNaN) ? 0 : m.reduce((a, x) => a * 60 + x, 0); };
  window.__zxPos = () => {
    const v = q('video') || q('audio');
    const m = navigator.mediaSession && navigator.mediaSession.metadata;
    const fromEl = (k) => v && isFinite(v[k]) && v[k] > 0 ? v[k] : 0;
    const pos = sp ? clock(q('[data-testid="playback-position"]')?.textContent) || fromEl('currentTime') : fromEl('currentTime') || clock(q('[data-testid="playback-position"]')?.textContent);
    const dur = sp ? clock(q('[data-testid="playback-duration"]')?.textContent) || fromEl('duration') : fromEl('duration') || clock(q('[data-testid="playback-duration"]')?.textContent);
    return [m ? m.title : document.title, pos, dur];
  };
})();
""";
}
