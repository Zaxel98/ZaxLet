using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZaxLet;

/// <summary>Extra island features: gestures, OSD popups, mic/camera indicators, completed downloads, network, clipboard history, adzan.</summary>
public partial class IslandWindow
{
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr RegisterDeviceNotification(IntPtr hRecipient, ref DEV_BROADCAST_DEVICEINTERFACE notificationFilter, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterDeviceNotification(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    struct DEV_BROADCAST_DEVICEINTERFACE { public int dbcc_size, dbcc_devicetype, dbcc_reserved; public Guid dbcc_classguid; public short dbcc_name; }

    static readonly Guid GUID_DEVINTERFACE_VOLUME = new("53f5630d-b6bf-11d0-94f2-00a0c91efb8b");

    static IslandWindow() { TabMeta["ctrl"] = ("", "Control Panel");}

    // ---------- themes, display mode, music in fullscreen ----------
    static readonly Dictionary<string, Brush> ThemeBrushes = BuildThemes();

    static Dictionary<string, Brush> BuildThemes()
    {
        static Brush G(Point a, Point b, params (string Hex, double At)[] stops)
        {
            var br = new LinearGradientBrush { StartPoint = a, EndPoint = b };
            foreach (var (hex, at) in stops) br.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(hex), at));
            br.Freeze();
            return br;
        }
        return new()
        {
            ["black"] = Brushes.Black, ["neon"] = Brushes.Black,
            ["aurora"] = G(new Point(0, 0), new Point(0, 1), ("#FF040A1C", 0), ("#FF0A2552", 1)),     // glass-like dark blue
            ["matcha"] = G(new Point(0, 0), new Point(0, 1), ("#FF0A150D", 0), ("#FF1D3A22", 1)),     // tea green
            ["senja"] = G(new Point(0, 0), new Point(1, 1), ("#FF1A0A30", 0), ("#FF4A1532", .6), ("#FF7A3A12", 1)),   // purple to orange
        };
    }

    Brush ThemeFill() => ThemeBrushes.GetValueOrDefault(Settings.Cur.Theme) ?? Brushes.Black;

    /// <summary>Base theme color, and neon border that follows the album art color (accent color when no song is playing).</summary>
    void ApplyTheme()
    {
        if (!_open) Shape.Fill = ThemeFill();
        for (int i = 0; i < _vizBars.Length; i++)
            if (_vizBars[i] != null && _vizBars[i].Fill != UI.Accent) _vizBars[i].Fill = UI.Accent;
        if (Settings.Cur.Theme != "neon") { if (Shape.Stroke != null) Shape.Stroke = null; return; }
        var ms = MediaService.I;
        var c = ms.HasSession && ms.CoverColor is { } cc ? cc : ((SolidColorBrush)UI.Accent).Color;
        if (Shape.Stroke is SolidColorBrush cur && cur.Color == c) return;
        var br = new SolidColorBrush(c); br.Freeze();
        Shape.Stroke = br; Shape.StrokeThickness = 1.5;
    }

    bool _fsApp, _hiddenByMode, _clickThru, _wasMini;
    (double W, double H) _idleFull = (200, 36);

    /// <summary>Mini clock pill: island yields because it covers another app's buttons (not true fullscreen), but still shows as a mini clock if allowed.</summary>
    bool MiniActive => _fs && !_fsApp && !_snooze && Settings.Cur.MiniClock != "off" && !FsMusicOn;   // true fullscreen: no clock (tried and reverted: not useful)

    /// <summary>Something is active on the island (music, notification, timer, meeting, focus, recording): used by "only when active" mode.</summary>
    bool HasActivity() => _open || MediaService.I.Playing || _rows.Count > 0 || _stickyAlerts.Count > 0 || _alert != null && DateTime.Now < _alertUntil
        || TimerService.I.Running || CaptureService.Recording || PcScreenStream.Active || PcAudioOut.Active;

    bool FsMusicOn => _fsApp && Settings.Cur.FsMusic && MediaService.I.Playing;

    /// <summary>"Hidden until opened from tray" uses the existing hide mechanism; "only when active" uses cursor peek at the top edge.</summary>
    void ApplyShowMode()
    {
        var mode = Settings.Cur.ShowMode;
        if (mode == "hidden" && !_snooze) { SetSnooze(true); _snoozeUntil = DateTime.MaxValue; _hiddenByMode = true; }
        else if (mode != "hidden" && _hiddenByMode) { _hiddenByMode = false; if (_snooze) SetSnooze(false); }
        if (mode == "activity") _peekT.Start(); else if (!_fs && !_snoozePeek) { _peekT.Stop(); _peek = false; }
        SyncVisible();
    }

    /// <summary>Window does not capture clicks (WS_EX_TRANSPARENT): games underneath are not interrupted.</summary>
    void SetClickThrough(bool on)
    {
        if (on == _clickThru) return;
        _clickThru = on;
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
        Native.SetWindowLong(h, Native.GWL_EXSTYLE, on ? ex | 0x20 : ex & ~0x20);
    }

    /// <summary>Open pill and select tab (from clicking a summary notification).</summary>
    public void OpenTab(string key) { OpenNow(); Select(key); }

    string _flashTitle = "";
    DispatcherTimer _flashT;

    /// <summary>Track changed: pill edge flashes once with album art color then fades. Only on island (not screen), not in fullscreen, and not in Neon theme (its border is already lit).</summary>
    void TrackFlash()
    {
        var ms = MediaService.I;
        if (ms.Title == _flashTitle) return;
        _flashTitle = ms.Title ?? "";
        if (_flashTitle.Length == 0 || !ms.Playing || !Settings.Cur.TrackFlash || Settings.Cur.Theme == "neon") return;
        _flashT ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };   // album art color arrives shortly after title
        _flashT.Tick -= DoFlash; _flashT.Tick += DoFlash;
        _flashT.Stop(); _flashT.Start();
    }

    void DoFlash(object s, EventArgs e)
    {
        _flashT.Stop();
        var ms = MediaService.I;
        if (_fs || _snooze || !ms.Playing) return;
        var br = new SolidColorBrush(ms.CoverColor ?? ((SolidColorBrush)UI.Accent).Color);
        Shape.Stroke = br; Shape.StrokeThickness = 2;
        var a = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(1100)) { EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn } };
        a.Completed += (_, _) => { if (Shape.Stroke == br) ApplyTheme(); };
        br.BeginAnimation(Brush.OpacityProperty, a);
    }

    DispatcherTimer _hkT;
    IntPtr _prevFg;   // active window before island was opened via shortcut; focus is restored when island closes

    void RestoreFocus()
    {
        var p = _prevFg; _prevFg = IntPtr.Zero;
        if (p != IntPtr.Zero && IsActive) Native.SetForegroundWindow(p);
    }

    /// <summary>Left/right arrows switch tabs, Esc closes. Inactive while typing in a text field.</summary>
    void KeyNav(object s, System.Windows.Input.KeyEventArgs e)
    {
        if (!_open || Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;
        if (e.Key is System.Windows.Input.Key.Left or System.Windows.Input.Key.Right)
        {
            var ks = TabOrder.Where(k => !Settings.Cur.HiddenTabs.Contains(k)).ToList();
            int i = ks.IndexOf(_cur?.Key), n = ks.Count, d = e.Key == System.Windows.Input.Key.Right ? 1 : -1;
            if (n > 0) Select(ks[((i < 0 ? 0 : i) + d + n) % n]);
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Escape) { KeepOpen(false); _closeT.Stop(); _hkT?.Stop(); Close_(); e.Handled = true; }
    }

    /// <summary>Keyboard shortcut: open island and keep it open (without cursor); press again to close. Auto-closes after 12 s if cursor is not over it and not typing.</summary>
    void ToggleOpenByKey()
    {
        if (_open) { KeepOpen(false); _closeT.Stop(); Close_(); _hkT?.Stop(); return; }
        _prevFg = Native.GetForegroundWindow();
        OpenNow(); KeepOpen(true);
        if (_open) Activate();   // explicit shortcut: island receives keyboard input (arrows switch tabs, Esc closes)
        _hkT ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _hkT.Tick -= HotkeyIdle; _hkT.Tick += HotkeyIdle;
        _hkT.Stop(); _hkT.Start();
    }

    void HotkeyIdle(object s, EventArgs e)
    {
        if (Pill.IsMouseOver || Keyboard.FocusedElement is System.Windows.Controls.TextBox) return;
        _hkT.Stop(); KeepOpen(false); RestoreFocus();
    }

    Action _alertAction;
    bool _dblSkip;
    readonly YieldService _yield = new();
    (int L, int T, int R, int B) _pillPx;   // written by UI thread, read by background thread: momentary torn read is harmless
    readonly DispatcherTimer _osdT = new() { Interval = TimeSpan.FromMilliseconds(300) };
    Timer _slowT;
    readonly BluetoothWatch _bt = new();
    readonly DownloadWatch _dl = new();
    readonly DispatcherTimer _btT = new() { Interval = TimeSpan.FromMinutes(10) };
    readonly HashSet<string> _btWarned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every 10 minutes: connected Bluetooth devices with battery below threshold are warned once (silent); must recover above threshold + 10 before warning again.</summary>
    void BtLowCheck()
    {
        var s = Settings.Cur;
        if (!s.BtBattery || _bt.Connected().Count == 0) return;
        var on = _bt.Connected();
        foreach (var (name, pct) in BtBattery.Read())
        {
            if (!on.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (pct > s.BtLowPct + 10) _btWarned.Remove(name);
            else if (pct <= s.BtLowPct && _btWarned.Add(name)) Alert(L.F("Baterai {0} tinggal {1}%", name, pct), 6, null, false);
        }
    }

    /// <summary>Battery of phone connected via the app: same pattern and threshold as Bluetooth (BtBattery, BtLowPct); silent while charging.</summary>
    void PhoneLowCheck()
    {
        var s = Settings.Cur;
        if (!s.BtBattery) return;
        foreach (var d in ShareServer.I.DevicesSnapshot().Where(x => x.BatPct >= 0 && ShareServer.I.HasApp(x.Id)))
        {
            var key = "hp:" + d.Id;
            if (d.BatCharging || d.BatPct > s.BtLowPct + 10) _btWarned.Remove(key);
            else if (d.BatPct <= s.BtLowPct && _btWarned.Add(key)) Alert(L.F("Baterai HP {0} tinggal {1}%", d.Name, d.BatPct), 6, null, false);
        }
    }

    /// <summary>Connected Bluetooth devices and their battery percent (null if not reporting): for Communication tab.</summary>
    public List<(string Name, int? Pct)> BtList()
    {
        var bat = BtBattery.Read();
        return _bt.Connected().Select(n => (n, bat.TryGetValue(n, out var p) ? (int?)p : null)).ToList();
    }

    /// <summary>Text for "bt" command: connected devices reporting battery.</summary>
    public string BtSummary()
    {
        var on = _bt.Connected();
        var l = BtBattery.Read().Where(k => on.Contains(k.Key, StringComparer.OrdinalIgnoreCase)).Select(k => $"{k.Key} {k.Value}%").ToList();
        return l.Count > 0 ? string.Join(" · ", l) : L.T("Tidak ada perangkat Bluetooth yang melaporkan baterai");
    }

    // last state for change detection (null = not yet read: first reading does not trigger a popup)
    float? _lastVol; bool? _lastMute, _lastMic; bool? _lastCaps; int? _lastBright;
    HashSet<string> _lastPrivacy = new();
    bool _netWarned;
    bool? _lastNetUp;
    DispatcherTimer _netDebounceT;
    bool _netClosed;

    void InitFeatures()
    {
        Pill.PreviewMouseWheel += OnWheel;
        Pill.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // double-click on idle pill = play/pause; second click must not also open the pill
            if (Settings.Cur.Gestures && e.ClickCount == 2 && !_open && MediaService.I.HasSession) { MediaService.I.PlayPause(); _dblSkip = true; e.Handled = true; }
        };
        _osdT.Tick += (_, _) => OsdPoll();
        _yield.Start(() => _pillPx);
    }

    bool _slowOn;

    /// <summary>Background timers only run while their features are enabled. Called at startup, when settings change, and when phone server starts/stops.</summary>
    void SyncTimers()
    {
        var s = Settings.Cur;
        if (s.AltGhost) _altT.Start();
        else if (_altT.IsEnabled) { _altT.Stop(); AltCheck(); }   // final AltCheck releases any pill currently in "ghost" mode
        if (s.OsdOn || s.YieldOn) _osdT.Start(); else _osdT.Stop();   // YieldOn: same poll fills pill rect for YieldService
        _yield.Enable(s.YieldOn);
        bool slow = s.OsdOn || s.PrivacyOn || ShareServer.I.On;
        if (slow != _slowOn && _slowT != null) { _slowOn = slow; _slowT.Change(slow ? 4000 : Timeout.Infinite, slow ? 2000 : Timeout.Infinite); }
        if (_isPrimary) NotifMirror.Sync(s.WinNotifMirror);
    }

    IntPtr _devNotify;
    DispatcherTimer _usbFallbackT;

    static void NotifyUsbArrival(char letter)
    {
        var drv = char.ToUpperInvariant(letter);
        if (UsbDrives.IsSeen(drv)) return;
        try
        {
            var di = new System.IO.DriveInfo(drv + ":\\");
            var dt = di.DriveType;
            if (dt is not (System.IO.DriveType.Removable or System.IO.DriveType.Fixed))
            {
                UsbDrives.NoteArrival(drv);
                return;
            }
            if (!di.IsReady) return;
            if (!UsbDrives.NoteArrival(drv)) return;
            if (!UsbDrives.IsRemovable(drv)) return;
            string label = "";
            try { label = di.VolumeLabel?.Trim() ?? ""; } catch { }
            string msg = L.F("Flashdisk {0}:", drv) + (label.Length > 0 ? $" · {label}" : "");
            Instance?.Alert(msg, 8, () => UsbDrives.OpenExplorer(drv));
        }
        catch (Exception ex) { App.Log(ex); }
    }

    static void ScanNewUsbDrives()
    {
        var present = UsbDrives.PresentDriveLetters();
        UsbDrives.PruneRemoved(present);
        foreach (var c in present) NotifyUsbArrival(c);
    }

    /// <summary>Called from window hook: Windows messages used by extra features.</summary>
    void HookFeatures(int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (msg == 0x031D) { ClipboardHistory.Capture(); handled = true; }   // WM_CLIPBOARDUPDATE
        else if (msg == 0x0219)   // WM_DEVICECHANGE
        {
            long ev = wp.ToInt64();
            if (ev == 0x8000 && lp != IntPtr.Zero)   // DBT_DEVICEARRIVAL
            {
                int devType = Marshal.ReadInt32(lp, 4);
                if (devType == 2 && (Marshal.ReadInt16(lp, 16) & 3) == 0)   // DBT_DEVTYP_VOLUME, not optical/network media
                {
                    uint mask = (uint)Marshal.ReadInt32(lp, 12);
                    foreach (var letter in UsbDrives.LettersFromMask(mask)) NotifyUsbArrival(letter);
                }
                else if (devType == 5)   // DBT_DEVTYP_DEVICEINTERFACE from RegisterDeviceNotification
                {
                    ScanNewUsbDrives();
                }
            }
            else if (ev == 0x8004 && lp != IntPtr.Zero)   // DBT_DEVICEREMOVECOMPLETE
            {
                int devType = Marshal.ReadInt32(lp, 4);
                if (devType == 2)
                {
                    uint mask = (uint)Marshal.ReadInt32(lp, 12);
                    foreach (var letter in UsbDrives.LettersFromMask(mask)) UsbDrives.NoteRemoval(letter);
                }
                else if (devType == 5)
                {
                    UsbDrives.PruneRemoved(UsbDrives.PresentDriveLetters());
                }
            }
        }
        else if (msg == 0x020E && Settings.Cur.Gestures && _open && Pill.IsMouseOver)   // WM_MOUSEHWHEEL: two-finger horizontal swipe
        {
            int delta = (short)((wp.ToInt64() >> 16) & 0xFFFF);
            if (delta != 0) { ShiftTab(delta > 0 ? 1 : -1); handled = true; }
        }
    }

    void StartFeatureListeners(IntPtr hwnd)
    {
        try { AddClipboardFormatListener(hwnd); } catch (Exception ex) { App.Log(ex); }
        try
        {
            foreach (var c in UsbDrives.PresentDriveLetters()) UsbDrives.NoteArrival(c);
            var filter = new DEV_BROADCAST_DEVICEINTERFACE
            {
                dbcc_size = Marshal.SizeOf<DEV_BROADCAST_DEVICEINTERFACE>(),
                dbcc_devicetype = 5,
                dbcc_classguid = GUID_DEVINTERFACE_VOLUME,
            };
            _devNotify = RegisterDeviceNotification(hwnd, ref filter, 0);
        }
        catch (Exception ex) { App.Log(ex); }
        _usbFallbackT = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _usbFallbackT.Tick += (_, _) => ScanNewUsbDrives();
        _usbFallbackT.Start();
        ReminderService.I.Start();
        _bt.Changed += (name, on) =>
        {
            if (!Settings.Cur.OsdOn) return;
            if (!on || !Settings.Cur.BtBattery) { Osd(L.F(on ? "Bluetooth tersambung: {0}" : "Bluetooth terputus: {0}", name)); return; }
            // battery is reported a few seconds after connecting: single popup, name + percent
            Dispatcher.InvokeAsync(async () =>
            {
                await System.Threading.Tasks.Task.Delay(2500);
                var pct = BtBattery.Read().TryGetValue(name, out var p) ? $" · {p}%" : "";
                Osd(L.F("Bluetooth tersambung: {0}", name) + pct);
            });
        };
        _bt.Start();
        _btT.Tick += (_, _) => { BtLowCheck(); PhoneLowCheck(); };
        _btT.Start();
        _dl.Finished += path =>
        {
            if (!Settings.Cur.DownloadAlert) return;
            Alert(L.F("Unduhan selesai: {0} · klik untuk menampilkan", System.IO.Path.GetFileName(path)), 8,
                () => { try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { } });
        };
        _dl.Start();
        // heavier reads (WMI, registry, network) on background thread every 2 s
        _slowT = new Timer(_ => SlowPoll(), null, Timeout.Infinite, Timeout.Infinite);
        ShareServer.I.RunChanged += () => Dispatcher.BeginInvoke(SyncTimers);
        SyncTimers();

        _lastNetUp = SysMon.DecideNetAlert(null, SysMon.DetectConnectionType() != "none").NextState;
        _netDebounceT = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _netDebounceT.Tick += (_, _) =>
        {
            _netDebounceT.Stop();
            if (_netClosed) return;
            var (next, alertOnline) = SysMon.DecideNetAlert(_lastNetUp, SysMon.DetectConnectionType() != "none");
            _lastNetUp = next;
            if (alertOnline is { } online && Settings.Cur.OsdOn)
                Alert(L.T(online ? "Internet tersambung lagi" : "Internet terputus"), 3, null, sound: false);
        };
        NetworkChange.NetworkAvailabilityChanged += OnNetAvailChanged;
        NetworkChange.NetworkAddressChanged += OnNetAddrChanged;
        Closed += (_, _) =>
        {
            _netClosed = true;
            _netDebounceT?.Stop();
            _usbFallbackT?.Stop();
            NotifMirror.Stop();
            if (_devNotify != IntPtr.Zero) { UnregisterDeviceNotification(_devNotify); _devNotify = IntPtr.Zero; }
            NetworkChange.NetworkAvailabilityChanged -= OnNetAvailChanged;
            NetworkChange.NetworkAddressChanged -= OnNetAddrChanged;
        };
    }

    void OnNetAvailChanged(object sender, NetworkAvailabilityEventArgs e) => ScheduleNetCheck();
    void OnNetAddrChanged(object sender, EventArgs e) => ScheduleNetCheck();
    void ScheduleNetCheck()
    {
        if (_netClosed) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_netClosed || _netDebounceT == null) return;
            _netDebounceT.Stop();
            _netDebounceT.Start();
        });
    }

    // ---------- clicks on pill ----------
    bool HandleClickAction()
    {
        if (_dblSkip) { _dblSkip = false; return true; }
        if (AdhanPlayer.Playing) { AdhanPlayer.Stop(); _alert = null; RefreshIdle(); return true; }
        if (_alert != null && DateTime.Now < _alertUntil && _alertAction != null)
        {
            var a = _alertAction;
            _alertAction = null; _alertUntil = DateTime.MinValue;
            RefreshIdle();
            try { a(); } catch (Exception ex) { App.Log(ex); }
            return true;
        }
        // only the sharing line disconnects: the rest of the pill still opens the island
        if (Row2.IsMouseOver && (_alert == null || DateTime.Now >= _alertUntil) && (PcScreenStream.Active || PcAudioOut.Active))
        {
            PcScreenStream.DisconnectAll();
            PcAudioOut.DisconnectAll();
            RefreshIdle();
            return true;
        }
        return false;
    }

    // ---------- gestures ----------
    static bool InScrollable(DependencyObject d)
    {
        for (; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ScrollViewer or TextBox or ComboBox or ListBox) return true;
        return false;
    }

    // scroll over island = volume (except over lists/text boxes that scroll themselves)
    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Settings.Cur.Gestures || OverNotifRows() || e.OriginalSource is DependencyObject d && InScrollable(d)) return;
        var v = AudioEndpoint.Volume();
        if (v == null) return;
        e.Handled = true;
        var nv = Math.Clamp(v.Value + Math.Sign(e.Delta) * 0.02f, 0f, 1f);
        AudioEndpoint.SetVolume(nv);
        _lastVol = nv; _lastMute = nv <= 0 ? (bool?)null : false;
        Osd(VolumeText(nv, false));
    }

    static string VolumeText(float v, bool muted)
    {
        int n = (int)Math.Round(v * 10);
        return $"{L.T("Volume")} {new string('█', n)}{new string('░', 10 - n)} {(muted ? L.T("bisu") : Math.Round(v * 100) + "%")}";
    }

    void ShiftTab(int d)
    {
        var keys = TabOrder.Where(k => !Settings.Cur.HiddenTabs.Contains(k)).ToList();
        int i = keys.IndexOf(_cur?.Key ?? "");
        if (i < 0) return;
        Select(keys[(i + d + keys.Count) % keys.Count]);
    }

    // ---------- OSD ----------
    void Osd(string text) => Alert(text, 1.8, null, sound: false);

    void OsdPoll()
    {
        {   // pill rect in screen pixels for YieldService
            double scale = Native.MonitorDpiScale(Scr.Bounds);
            // CLOSED pill size: an open panel covers many buttons, but that is the user's choice and must not make the island yield
            double w = _idleFull.W * Zoom * scale, h = _idleFull.H * Zoom * scale;
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            double x0, y0;
            if (hwnd != IntPtr.Zero && Native.GetWindowRect(hwnd, out var wr))
            {
                if (SideDock)
                {
                    x0 = Dock == "right" ? wr.Right - w : wr.Left;
                    y0 = wr.Top + (wr.Bottom - wr.Top - h) / 2.0;
                }
                else
                {
                    x0 = wr.Left + (wr.Right - wr.Left - w) / 2.0;
                    y0 = Dock == "bottom" ? wr.Bottom - h : wr.Top;
                }
            }
            else
            {
                x0 = Dock == "right" ? (Left + Width) * scale - w : Dock == "left" ? Left * scale : (Left + Width / 2.0) * scale - w / 2.0;
                y0 = Dock == "bottom" ? (Top + Height) * scale - h : SideDock ? (Top + Height / 2.0) * scale - h / 2.0 : Top * scale;
            }
            _pillPx = ((int)x0, (int)y0, (int)(x0 + w), (int)(y0 + h));
        }
        if (!_isPrimary || !Settings.Cur.OsdOn || _snooze) return;
        var v = AudioEndpoint.Volume();
        var m = AudioEndpoint.Muted();
        if (v != null && _lastVol != null && (Math.Abs(v.Value - _lastVol.Value) >= 0.005f || m != _lastMute) && m != null)
            Osd(VolumeText(v.Value, m == true));
        _lastVol = v ?? _lastVol; _lastMute = m ?? _lastMute;

        bool caps = (GetKeyState(0x14) & 1) != 0;
        if (_lastCaps != null && caps != _lastCaps) Osd(caps ? "Caps Lock ON" : "Caps Lock off");
        _lastCaps = caps;
    }

    // ---------- background reads ----------
    void SlowPoll()
    {
        try
        {
            var s = Settings.Cur;
            if (s.OsdOn)
            {
                var mic = AudioEndpoint.Muted(AudioEndpoint.Capture);
                if (mic != null && _lastMic != null && mic != _lastMic) Osd(mic == true ? L.T("Mikrofon dibisukan") : L.T("Mikrofon aktif"));
                if (mic != null) _lastMic = mic;
                var b = Brightness.Get();
                if (b != null && _lastBright != null && b != _lastBright) Osd($"{L.T("Kecerahan")} {b}%");
                if (b != null) _lastBright = b;
            }
            if (s.PrivacyOn)
            {
                var now = new HashSet<string>(PrivacyWatch.InUse("microphone").Select(a => "mic:" + a).Concat(PrivacyWatch.InUse("webcam").Select(a => "cam:" + a)));
                foreach (var n in now.Except(_lastPrivacy))
                    Alert(L.F(n.StartsWith("mic:") ? "Mikrofon dipakai: {0}" : "Kamera dipakai: {0}", n[4..]), 4, null, sound: false);
                _lastPrivacy = now;
            }
            if (ShareServer.I.On && !_netWarned)
            {
                var net = NetInfo.Current();
                if (net != null && net.Category == 0 && !NetInfo.FirewallOpenToPublic())
                {
                    _netWarned = true;
                    Alert(L.T("Wi-Fi ini Publik di Windows dan aturan firewall HP belum mencakupnya: HP tidak bisa masuk"), 12);
                }
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // ---------- time-of-day pill line ----------
    string _ctxLine; DateTime _ctxAt;

    /// <summary>Recalculated at most every 20 seconds (prayer schedule and calendar do not need per-second updates).</summary>
    string ContextLine()
    {
        if (DateTime.Now - _ctxAt < TimeSpan.FromSeconds(20)) return _ctxLine;
        _ctxAt = DateTime.Now;
        try
        {
            var s = Settings.Cur; var now = DateTime.Now;
            (string, DateTime)? prayer = null;
            if (s.Lat != 0 || s.Lon != 0)
            {
                foreach (var x in PrayerAlerts.For(now.Date).All) if (x.At > now) { prayer = (x.Name, x.At); break; }
                if (prayer == null) { var f = PrayerAlerts.For(now.Date.AddDays(1)).All[0]; prayer = (f.Name, f.At); }
            }
            var cal = CalendarService.I;
            var next = DateOnly.FromDateTime(now.Hour < 5 ? now : now.AddDays(1));   // past midnight "tomorrow" is still today
            string tomorrow = null;
            if (cal.Holidays.TryGetValue(next, out var hol)) tomorrow = L.T(now.Hour < 5 ? "Hari ini" : "Besok") + ": " + hol;
            else if (cal.On(next).Count(t => !t.Done) is var n and > 0) tomorrow = L.F(now.Hour < 5 ? "{0} tugas hari ini" : "{0} tugas besok", n);
            int tasks = cal.On(DateOnly.FromDateTime(now)).Count(t => !t.Done);
            int water = s.WaterOn ? Math.Max(0, HydrationService.I.Goal - HydrationService.I.Today) : 0;
            _ctxLine = IdleContext.Compose(now, WeatherService.I.Current == null ? null : WeatherService.I.Summary, prayer, water, tasks, tomorrow);
        }
        catch (Exception ex) { App.Log(ex); _ctxLine = null; }
        return _ctxLine;
    }
}
