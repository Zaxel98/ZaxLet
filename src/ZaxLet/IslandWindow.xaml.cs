using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace ZaxLet;

public partial class IslandWindow : Window
{
    public static IslandWindow Instance;
    public bool Dragging;

    public static readonly Dictionary<string, (string Glyph, string Label)> TabMeta = new()
    {
        ["music"] = ("", "Media"), ["usage"] = ("", "AI"), ["monitor"] = ("", "Monitor"),
        ["calendar"] = ("", "Hari ini"), ["prayer"] = ("", "Langit"), ["shelf"] = ("", "Shelf"),
        ["tools"] = ("", "Tangkap"), ["timer"] = ("", "Timer"),
        ["toolbox"] = ("\uE71D", "Tools"),
        ["settings"] = ("", "Atur"),
        ["water"] = ("\uEB42", "Minum"), ["apps"] = ("", "Komunikasi"),
    };
    public static readonly string[] DefaultOrder = { "music", "usage", "monitor", "calendar", "prayer", "water", "apps", "ctrl", "shelf", "tools", "timer" };
    /// <summary>Tab bar buttons that open their own window instead of showing a tab in the island.</summary>
    public static bool OpensWindow(string key) => key is "settings" or "toolbox";
    /// <summary>Order of the hideable tabs per user preference; unsaved (new) tabs follow the default order. Tools and Settings are not listed: they are pinned to the bar corners.</summary>
    public static string[] TabOrder
    {
        get
        {
            var saved = Settings.Cur.TabOrder.Where(k => DefaultOrder.Contains(k)).Distinct().ToList();
            saved.AddRange(DefaultOrder.Where(k => !saved.Contains(k)));
            return saved.ToArray();
        }
    }
    public bool Fullscreen => _fs;
    public FrameworkElement PillElement => Pill;

    const double OpenW = 640, TabH = 200, TabBarH = 46, Flare = 12, IdleH = 36;   // TabH is the same for all tabs
    double LiveExtra => _liveBar.Visibility == Visibility.Visible ? 28 : 0;
    double StickyOpenExtra => _stickyAlerts.Count > 0 ? _stickyAlerts.Count * StickyRowH + 4 : 0;
    double TabExtra => _cur?.ExtraH ?? 0;
    double OpenHeight => (SideDock ? TabH + 24 : TabH + TabBarH) + LiveExtra + StickyOpenExtra + TabExtra;

    /// <summary>Resizes the open island after the current tab changed its <see cref="TabView.ExtraH"/>.</summary>
    public void Refit()
    {
        if (_open) SetSize(SideDock ? OpenW + TabBarH : OpenW, OpenHeight);
    }
    static readonly Brush BattGreen = UI.B("#FF22D35A"), ArrowBlue = UI.B("#FF3B82F6"), UpTeal = UI.B("#FF2DD4BF"), ClaudeCol = UI.B("#FFE8967A"), CodexCol = UI.B("#FF86EFAC"), AgyCol = UI.B("#FF8AB4F8");

    readonly Dictionary<string, Func<TabView>> _make = new();
    readonly Dictionary<string, TabView> _views = new();
    readonly Dictionary<string, (Border Box, TextBlock Label, TextBlock Icon)> _tabBtns = new();
    readonly DispatcherTimer _closeT = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _peekT = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly DispatcherTimer _altT = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly ScaleTransform _pillScale = new(1, 1), _userScale = new(1, 1);   // _userScale: user-chosen island size
    readonly TranslateTransform _pillMove = new();
    bool _ghost;   // Alt held over pill: pill hides temporarily so whatever is behind it can be clicked
    readonly DispatcherTimer _trimOpenT = new() { Interval = TimeSpan.FromSeconds(4) };
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmFlush();

    TabView _cur;
    bool _open, _pinned, _curShown, _waveOn, _fs, _peek, _capturing;
    readonly bool _isPrimary;
    int _monitorOverride;
    readonly List<IslandWindow> _secondaries = new();
    Action _onMedia, _onUsage, _onDiscord, _onShareDev, _onPhoneChanged;
    Action<PhoneNotif> _onPhonePosted;
    EventHandler _onDisplay;
    PowerModeChangedEventHandler _onPower;
    readonly DispatcherTimer _displaySettleT = new() { Interval = TimeSpan.FromMilliseconds(600) };
    System.Drawing.Rectangle _lastScrBounds;
    readonly Border _pinBtn;
    readonly TextBlock _pinIcon = UI.Icon("\uE718", 11, UI.Dim);
    readonly Queue<(string Text, double Seconds, Action OnClick, bool Sound, bool Sticky)> _pendingAlerts = new();
    readonly List<(string Id, string Text)> _stickyAlerts = new();
    string _alert, _idleKey = "", _stickySig = "";
    DateTime _alertUntil, _quotaAt = DateTime.MinValue;
    (double W, double H) _idle = (200, IdleH);
    int _batTick = 999;

    // idle widgets
    readonly TextBlock _batText = new() { FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
    readonly Canvas _batIcon = new() { Width = 27, Height = 14, VerticalAlignment = VerticalAlignment.Center };
    readonly System.Windows.Shapes.Ellipse _phoneDot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    readonly System.Windows.Shapes.Ellipse _voiceDot = new() { Width = 9, Height = 9, Fill = UI.B("#FF22D35A"), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, ToolTip = L.T("Sedang di voice channel Discord") };
    readonly System.Windows.Shapes.Ellipse _liveDot = new() { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
    readonly TextBlock _liveText = new() { FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _liveChip = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 2, 7, 2), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Cursor = Cursors.Hand };
    readonly System.Windows.Shapes.Ellipse _liveBarDot = new() { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
    readonly TextBlock _liveBarText = new() { FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 };
    readonly Border _liveBar = new() { CornerRadius = new CornerRadius(10), Background = UI.B("#EB121418"), BorderThickness = new Thickness(1), Padding = new Thickness(9, 3, 5, 3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 6, 14, 0), Visibility = Visibility.Collapsed };
    readonly Marquee Row2 = new() { Foreground = UI.B("#A6FFFFFF") };
    // phone notifications currently shown in pill: one row per notification (unique key), newest on top
    sealed class NotifRow { public PhoneNotif N; public DateTime Until; public int Count = 1; }   // Count: consecutive distinct notifications from the same app
    readonly List<NotifRow> _rows = new();
    string _rowsSig = "";
    bool _snooze, _shown = true;      // _snooze: temporarily hidden by user; _shown: window is currently shown
    DateTime _snoozeUntil = DateTime.MaxValue;
    const double RowH = 22, StickyRowH = 30;
    const int HideHotkeyId = 0x151A, CapHotkeyId = 0x151B, OpenHotkeyId = 0x151C, QuickHotkeyId = 0x151D, DictateHotkeyId = 0x151E;
    readonly TextBlock TimeText = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(7, 0, 7, 0) };
    readonly StackPanel _batBox = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly UsageChip _chipC = new("C", ClaudeCol), _chipX = new("X", CodexCol), _chipA = new("A", AgyCol);
    readonly StackPanel _usageBox = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _speed = Pct();
    readonly StackPanel _wave = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 0, 7, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    readonly List<Border> _bars = new();
    const double VizMinH = 3, VizMaxH = 15;
    readonly StackPanel _viz = new() { Orientation = Orientation.Horizontal, Height = 16, Margin = new Thickness(7, 0, 7, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    readonly System.Windows.Shapes.Rectangle[] _vizBars = new System.Windows.Shapes.Rectangle[AudioViz.Bands];
    bool _vizOn;
    readonly object _vizLk = new();
    readonly float[] _vizLevels = new float[AudioViz.Bands];
    long _vizLastTap;
    DispatcherTimer _vizTimer;

    static TextBlock Pct() => new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) };

    public IslandWindow() : this(true, -1) { }

    public IslandWindow(bool isPrimary, int monitorOverride)
    {
        _isPrimary = isPrimary;
        _monitorOverride = monitorOverride;
        InitializeComponent();
        if (_isPrimary) Instance = this;
        PreviewKeyDown += KeyNav;

        _make["music"] = () => new MusicView();
        _make["usage"] = () => new UsageView();
        _make["monitor"] = () => new MonitorView();
        _make["calendar"] = () => new CalendarView();
        _make["prayer"] = () => new PrayerView();
        _make["shelf"] = () => new ShelfView();
        _make["tools"] = () => new ToolsView();
        _make["timer"] = () => new TimerView();
        _make["water"] = () => new WaterView();
        _make["apps"] = () => new AppsView();
        _make["ctrl"] = () => new ControlView();
        BuildTabBar();
        BuildIdleWidgets();
        _pinBtn = UI.Btn(_pinIcon, TogglePin, Brushes.Transparent, 7, new Thickness(5, 4, 5, 4));
        _pinBtn.HorizontalAlignment = HorizontalAlignment.Left;
        _pinBtn.VerticalAlignment = VerticalAlignment.Top;
        _pinBtn.Margin = new Thickness(5, 5, 0, 0);
        Panel.SetZIndex(_pinBtn, 10);
        OpenLayer.Children.Add(_pinBtn);
        var liveBarRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        liveBarRow.Children.Add(_liveBarDot);
        liveBarRow.Children.Add(_liveBarText);
        var liveClose = UI.Btn(UI.T("×", 12, UI.Dim, true), () => { if (LiveActivity.Current() is { } cur) LiveActivity.Clear(cur.Id); }, Brushes.Transparent, 7, new Thickness(5, 0, 5, 1));
        liveClose.Margin = new Thickness(4, 0, 0, 0);
        liveClose.ToolTip = L.T("Tutup");
        liveBarRow.Children.Add(liveClose);
        _liveBar.Child = liveBarRow;
        Grid.SetRow(_liveBar, 0);
        HostWrap.Children.Add(_liveBar);
        UpdatePinButton();
        _closeT.Interval = TimeSpan.FromMilliseconds(Math.Clamp(Settings.Cur.CloseDelayMs, 50, 600000));

        Pill.SizeChanged += (_, _) => BuildShape();
        // cursor entering over the notification list does not open the pill, so the list can be scrolled with the mouse wheel
        Pill.MouseEnter += (_, _) => { if (_capturing) return; _closeT.Stop(); if (Settings.Cur.HoverOpen && !OverNotifRows() && !OverStickyRows() && !(Settings.Cur.AltGhost && Native.AltDown())) Open(); };
        Pill.MouseLeave += (_, _) => { if (_open && !_pinned) _closeT.Start(); };
        Point? dragPt = null; bool draggedDock = false;
        Pill.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragPt = !_open && e.ClickCount == 1 ? e.GetPosition(this) : null;
            draggedDock = false;
        };
        Pill.PreviewMouseMove += (_, e) =>
        {
            if (dragPt is { } p && e.LeftButton == MouseButtonState.Pressed && !_open)
            {
                var cur = e.GetPosition(this);
                if (Math.Abs(cur.X - p.X) > 16 || Math.Abs(cur.Y - p.Y) > 16)
                {
                    draggedDock = true;
                    if (!Pill.IsMouseCaptured) Pill.CaptureMouse();
                }
            }
        };
        Pill.LostMouseCapture += (_, _) => { dragPt = null; draggedDock = false; };
        Pill.MouseLeftButtonUp += (_, e) =>
        {
            if (Pill.IsMouseCaptured) Pill.ReleaseMouseCapture();
            if (draggedDock)
            {
                dragPt = null; draggedDock = false; e.Handled = true;
                if (Native.GetCursorPos(out var pt))
                {
                    var wa = Scr.WorkingArea;
                    var snap = IslandLayout.SnapDockEdge(pt.X, pt.Y, wa.Left, wa.Top, wa.Right, wa.Bottom);
                    if (snap != null && snap != Settings.Cur.IslandDock)
                    {
                        Settings.Cur.IslandDock = snap;
                        Settings.Apply();
                    }
                }
                return;
            }
            dragPt = null;
            if (_open || HandleClickAction()) return;
            Open();
        };
        // right-click = hide mode like in fullscreen (restored via shortcut, tray menu, or automatically after a delay); text boxes and items handling their own right-click are skipped
        Pill.MouseRightButtonUp += (_, e) =>
        {
            if (e.Handled || !Settings.Cur.RightClickHide || e.OriginalSource is DependencyObject src && InTextBox(src)) return;
            e.Handled = true;
            // alternating right-click: normal -> hidden (with peek); currently peeking (hidden or fullscreen auto-hide) -> always show
            if (_snooze) SetSnooze(false);
            else if (_fs) { _fsForceShow = true; CheckFullscreen(); }
            else SetSnooze(true, peek: true);
        };
        Pill.RenderTransformOrigin = new Point(.5, 0);
        Pill.RenderTransform = new TransformGroup { Children = { _userScale, _pillScale, _pillMove } };
        _altT.Tick += (_, _) => AltCheck();   // run by SyncTimers only when AltGhost is enabled
        InitFeatures();
        _closeT.Tick += (_, _) =>
        {
            // stay open while pinned, dragging, typing in a text box, or while cursor is still over the pill
            bool tbFocused = Keyboard.FocusedElement is TextBox tb && Pill.IsAncestorOf(tb);
            if (!PillVisibility.ShouldAutoClose(_pinned, Dragging, Pill.IsMouseOver, tbFocused)) return;
            _closeT.Stop();
            Close_();
        };
        Deactivated += (_, _) => { if (_open && !_pinned && !Dragging) Close_(); };

        Pill.DragEnter += (_, e) =>
        {
            _closeT.Stop();
            e.Handled = true;
            // text dragged out of the clipboard section passes through here too: only files switch to the File section
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; return; }
            if (PillVisibility.ShouldSwitchTabForFileDrag(_open, _cur?.Key, Settings.Cur.ShelfClip))
            {
                Settings.Cur.ShelfClip = false;
                if (!_open) Open("shelf");
                else if (_cur?.Key != "shelf") Select("shelf");
                else if (_cur is ShelfView sv) sv.ShowFiles();
            }
            e.Effects = DragDropEffects.Copy;
        };
        Pill.DragOver += (_, e) => { _closeT.Stop(); e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Pill.DragLeave += (_, _) => { if (_open && !_pinned) _closeT.Start(); };
        Pill.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) foreach (var f in files) Shelf.Add(f);
            e.Handled = true;
        };

        _tick.Tick += (_, _) => Tick();
        _peekT.Tick += (_, _) => Peek();
        // a few seconds after a tab opens, return unused pages (shared graphics driver DLLs) to the OS
        _trimOpenT.Tick += (_, _) => { _trimOpenT.Stop(); Native.EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); };
        _onMedia = () => { ApplyTint(); ApplyTheme(); ExtraThemeApplied(); RefreshIdle(); TrackFlash(); if (_isPrimary) PlayLog.Update(MediaService.I.HasSession && !MediaService.I.IsAd ? MediaService.I.Title : "", MediaService.I.Artist, MediaService.I.Playing); };
        _onUsage = () => Dispatcher.BeginInvoke(RefreshIdle);
        _onDisplay = (_, _) => Dispatcher.BeginInvoke(ScheduleDisplayResync);
        _onPower = (_, e) => { if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(ScheduleDisplayResync); };
        _displaySettleT.Tick += (_, _) => { _displaySettleT.Stop(); ResyncDisplay(); };
        MediaService.I.Changed += _onMedia;
        TimerService.I.Tick += RefreshIdle;
        UsageService.I.Changed += _onUsage;
        PcScreenStream.Changed += _onUsage;
        PcAudioOut.Changed += _onUsage;
        LiveActivity.Changed += _onUsage;
        Settings.Applied += OnSettingsApplied;
        SystemEvents.DisplaySettingsChanged += _onDisplay;
        SystemEvents.PowerModeChanged += _onPower;

        DispatcherTimer trim = null;
        if (_isPrimary)
        {
            // while closed, return unused memory pages to the OS (RAM shown in Task Manager drops accordingly)
            trim = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };   // full GC + EmptyWorkingSet forces pages to reload: don't run too often
            trim.Tick += (_, _) =>
            {
                if (_open) return;
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                Native.EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
            };
            trim.Start();
        }
        Loaded += (_, _) =>
        {
            ApplyDock(); ApplyScale(); ApplyTheme(); ApplyShowMode();
            if (_isPrimary) SyncMonitors();
            Tick(); _tick.Start();
            if (_isPrimary)
            {
                var warm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                warm.Tick += (_, _) => { warm.Stop(); Prewarm(); };
                warm.Start();
                // WPF loads d3d9 and graphics drivers (Intel igc64, media_bin, etc.: ~100 MB shared pages) at startup even with software rendering;
                // first trim 12 s after startup instead of waiting 45 s, so initial RAM doesn't stay at 180 MB for long
                var early = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
                early.Tick += (_, _) => { early.Stop(); GC.Collect(2, GCCollectionMode.Forced, true, true); Native.EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); };
                early.Start();
            }
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _yield.Stop();
            _tick.Stop(); _peekT.Stop(); _altT.Stop(); _closeT.Stop(); _trimOpenT.Stop(); _osdT.Stop(); _displaySettleT.Stop();
            SetViz(false);
            trim?.Stop();
            MediaService.I.Changed -= _onMedia;
            TimerService.I.Tick -= RefreshIdle;
            UsageService.I.Changed -= _onUsage;
            PcScreenStream.Changed -= _onUsage;
            PcAudioOut.Changed -= _onUsage;
            LiveActivity.Changed -= _onUsage;
            Settings.Applied -= OnSettingsApplied;
            SystemEvents.DisplaySettingsChanged -= _onDisplay;
            SystemEvents.PowerModeChanged -= _onPower;
            if (_onDiscord != null) DiscordRpc.I.Changed -= _onDiscord;
            if (_onShareDev != null) ShareServer.I.DevicesChanged -= _onShareDev;
            if (_onPhonePosted != null) PhoneNotifs.Posted -= _onPhonePosted;
            if (_onPhoneChanged != null) PhoneNotifs.Changed -= _onPhoneChanged;
            IslandWindow[] secs;
            lock (_secondaries) { secs = _secondaries.ToArray(); _secondaries.Clear(); }
            foreach (var sec in secs) try { sec.Close(); } catch { }
            ExtraClosed();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW);
        PositionTop();
        HwndSource.FromHwnd(h)?.AddHook((IntPtr _, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (_isPrimary && msg == 0x0312 && wp.ToInt32() == HideHotkeyId) { ToggleHidden(); handled = true; }   // WM_HOTKEY
            else if (_isPrimary && msg == 0x0312 && wp.ToInt32() == CapHotkeyId) { CaptureService.Area(); handled = true; }
            else if (_isPrimary && msg == 0x0312 && wp.ToInt32() == OpenHotkeyId) { ToggleOpenByKey(); handled = true; }
            else if (_isPrimary && msg == 0x0312 && wp.ToInt32() == QuickHotkeyId) { QuickWindow.Toggle(); handled = true; }
            else if (_isPrimary && msg == 0x0312 && wp.ToInt32() == DictateHotkeyId) { VoiceDictation.Toggle(); handled = true; }
            else HookFeatures(msg, wp, lp, ref handled);
            return IntPtr.Zero;
        });
        if (_isPrimary)
        {
            RegisterKeys(h);
            StartFeatureListeners(h);
        }
    }

    /// <summary>Register all global shortcuts; empty ones are unregistered, failed ones (conflict / typo) show a warning in the pill.</summary>
    void RegisterKeys(IntPtr h)
    {
        var s = Settings.Cur;
        var bad = new List<string>();
        foreach (var (id, key) in new[] { (HideHotkeyId, s.HideKey), (CapHotkeyId, s.CapKey), (OpenHotkeyId, s.OpenKey), (QuickHotkeyId, s.QuickKey), (DictateHotkeyId, s.DictateKey) })
        {
            if (string.IsNullOrWhiteSpace(key)) Hotkey.Unregister(h, id);
            else if (!Hotkey.Register(h, id, key)) bad.Add(key);
        }
        if (bad.Count > 0) Dispatcher.BeginInvoke(() => Alert(L.F("Pintasan tidak bisa dipakai (bentrok atau salah ketik): {0}", string.Join(", ", bad)), 8, null, false));
    }

    static bool InTextBox(DependencyObject d)
    {
        for (; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is System.Windows.Controls.Primitives.TextBoxBase) return true;
        return false;
    }

    /// <summary>Temporarily hide the pill (or show it again). New notifications still show it briefly.</summary>
    public void ToggleHidden()
    {
        SetSnooze(!_snooze);
        if (_isPrimary) foreach (var s in _secondaries) s.SetSnooze(_snooze);
    }

    /// <param name="peek">Hidden via right-click: pill reappears (clock and battery only) when cursor moves to the top edge, just like in fullscreen.</param>
    void SetSnooze(bool on, bool peek = false)
    {
        _snooze = on;
        _snoozePeek = on && peek;
        _snoozeUntil = on && Settings.Cur.SnoozeMin > 0 ? DateTime.Now.AddMinutes(Settings.Cur.SnoozeMin) : DateTime.MaxValue;
        if (on) { _closeT.Stop(); Close_(); }
        if (_snoozePeek) { _peek = false; _peekT.Start(); }
        else if (!_fs) { _peekT.Stop(); _peek = false; }
        _idleKey = "";
        RefreshIdle();
    }

    bool _snoozePeek, _fsForceShow;

    // Window is visible unless: fullscreen or hidden by user (both without cursor peek); active notifications force it visible.
    void SyncVisible()
    {
        if (_capturing) return;
        bool fsMusic = FsMusicOn;
        bool want = PillVisibility.Want(_fs, _snooze, _snoozePeek, _peek, MiniActive, _ghost,
            Settings.Cur.NotifFullscreen && _rows.Count > 0 || _stickyAlerts.Count > 0, fsMusic, Settings.Cur.ShowMode == "activity" && !HasActivity());
        SetClickThrough(fsMusic && want && _stickyAlerts.Count == 0);
        if (want == _shown)
        {
            if (want && !IsVisible) { Show(); Pop(true); EnsureTopmost(); }
            return;
        }
        _shown = want;
        if (want) { Show(); EnsureTopmost(); }
        Pop(want);
        SyncViz();
    }

    // minimize-like animation: pill shrinks to the docked edge while fading, then window is hidden; shown again with the reverse motion
    void Pop(bool show)
    {
        var ease = new QuinticEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };
        var d = TimeSpan.FromMilliseconds(show ? 280 : 220);
        double sx = SideDock ? .1 : .45;
        double sy = SideDock ? .45 : .1;
        double mx = Dock == "left" ? -6 : Dock == "right" ? 6 : 0;
        double my = Dock == "top" ? -6 : Dock == "bottom" ? 6 : 0;
        _pillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(show ? 1 : sx, d) { EasingFunction = ease });
        _pillScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(show ? 1 : sy, d) { EasingFunction = ease });
        _pillMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(show ? 0 : mx, d) { EasingFunction = ease });
        _pillMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(show ? 0 : my, d) { EasingFunction = ease });
        var fade = new DoubleAnimation(show ? 1 : 0, d);
        if (!show) fade.Completed += (_, _) => { if (!_shown) Hide(); };
        Pill.BeginAnimation(OpacityProperty, fade);
    }

    // Alt held + cursor over pill area (including its shoulders) = pill hidden; Alt released or cursor leaves = shown again as usual
    void AltCheck()
    {
        bool want = false;
        if (Settings.Cur.AltGhost && Native.AltDown() && Native.GetCursorPos(out var pt))
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            double scale = Native.MonitorDpiScale(Scr.Bounds);
            if (hwnd != IntPtr.Zero && Native.GetWindowRect(hwnd, out var wr))
            {
                double winW = wr.Right - wr.Left, winH = wr.Bottom - wr.Top;
                double pillW = Pill.ActualWidth * Zoom * scale, pillH = Pill.ActualHeight * Zoom * scale;
                double flarePx = Flare * Zoom * scale;
                if (SideDock)
                {
                    double x0 = Dock == "right" ? wr.Right - pillW : wr.Left;
                    double y0 = wr.Top + (winH - pillH) / 2.0 - flarePx;
                    want = pt.X >= x0 && pt.X <= x0 + pillW && pt.Y >= y0 && pt.Y <= y0 + pillH + 2 * flarePx;
                }
                else
                {
                    double x0 = wr.Left + (winW - pillW) / 2.0 - flarePx;
                    double y0 = Dock == "bottom" ? wr.Bottom - pillH : wr.Top;
                    want = pt.X >= x0 && pt.X <= x0 + pillW + 2 * flarePx && pt.Y >= y0 && pt.Y <= y0 + pillH;
                }
            }
        }
        if (want == _ghost) return;
        _ghost = want;
        if (want && _open) { _closeT.Stop(); Close_(); }   // an already-open pill also collapses
        SyncVisible();
    }

    bool OverNotifRows() => NotifHost.IsVisible && new Rect(0, 0, NotifHost.ActualWidth, NotifHost.ActualHeight).Contains(Mouse.GetPosition(NotifHost));
    bool OverStickyRows() => StickyIdleRows.IsVisible && new Rect(0, 0, StickyIdleRows.ActualWidth, StickyIdleRows.ActualHeight).Contains(Mouse.GetPosition(StickyIdleRows));

    /// <summary>Monitor where the island is placed: user choice, or primary monitor if that index no longer exists.</summary>
    WF.Screen Scr
    {
        get
        {
            var a = WF.Screen.AllScreens;
            int i = _monitorOverride >= 0 ? _monitorOverride : Settings.Cur.MonitorIdx;
            return i >= 0 && i < a.Length ? a[i] : WF.Screen.PrimaryScreen;
        }
    }

    void SyncMonitors()
    {
        if (!_isPrimary) return;
        var a = WF.Screen.AllScreens;
        int monIdx = Settings.Cur.MonitorIdx;
        int primaryIdx = monIdx >= 0 && monIdx < a.Length ? monIdx : Array.IndexOf(a, WF.Screen.PrimaryScreen);
        if (primaryIdx < 0) primaryIdx = 0;
        var want = new HashSet<int>(IslandLayout.SecondaryMonitorIndices(a.Length, primaryIdx, Settings.Cur.AllMonitors));

        for (int i = _secondaries.Count - 1; i >= 0; i--)
        {
            var sec = _secondaries[i];
            if (!want.Contains(sec._monitorOverride))
            {
                lock (_secondaries) _secondaries.RemoveAt(i);
                try { sec.Close(); } catch { }
            }
        }
        foreach (var idx in want)
        {
            if (_secondaries.Any(s => s._monitorOverride == idx)) continue;
            var sec = new IslandWindow(false, idx);
            lock (_secondaries) _secondaries.Add(sec);
            sec.Show();
        }
    }

    double Zoom => _userScale.ScaleX;
    bool _inDpiChange;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_inDpiChange) return;
        _inDpiChange = true;
        try { ApplyScale(); BuildShape(); }
        finally { _inDpiChange = false; }
    }

    string Dock => string.IsNullOrEmpty(Settings.Cur.IslandDock) ? "top" : Settings.Cur.IslandDock.ToLowerInvariant();
    bool SideDock => Dock is "left" or "right";

    void ApplyDock()
    {
        var dock = Dock;
        bool side = SideDock;
        Pill.HorizontalAlignment = dock == "left" ? HorizontalAlignment.Left : dock == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        Pill.VerticalAlignment = dock == "bottom" ? VerticalAlignment.Bottom : side ? VerticalAlignment.Center : VerticalAlignment.Top;
        Pill.RenderTransformOrigin = dock switch
        {
            "bottom" => new Point(.5, 1),
            "left" => new Point(0, .5),
            "right" => new Point(1, .5),
            _ => new Point(.5, 0),
        };

        if (side)
        {
            OpenLayer.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            OpenLayer.RowDefinitions[1].Height = GridLength.Auto;
            OpenLayer.ColumnDefinitions[0].Width = dock == "left" ? new GridLength(TabBarH) : new GridLength(1, GridUnitType.Star);
            OpenLayer.ColumnDefinitions[1].Width = dock == "left" ? new GridLength(1, GridUnitType.Star) : new GridLength(TabBarH);

            Grid.SetRow(HostWrap, 0); Grid.SetRowSpan(HostWrap, 2);
            Grid.SetColumn(HostWrap, dock == "left" ? 1 : 0); Grid.SetColumnSpan(HostWrap, 1);
            HostWrap.Margin = new Thickness(dock == "left" ? 10 : 14, 0, 0, 0);

            Grid.SetRow(TabBarBorder, 0); Grid.SetRowSpan(TabBarBorder, 2);
            Grid.SetColumn(TabBarBorder, dock == "left" ? 0 : 1); Grid.SetColumnSpan(TabBarBorder, 1);
            TabBarBorder.BorderThickness = dock == "left" ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0);
            TabBarBorder.Margin = new Thickness(0, 10, 0, 10);

            TabBarGrid.VerticalAlignment = VerticalAlignment.Stretch;
            TabBarGrid.HorizontalAlignment = HorizontalAlignment.Center;
            TabBarGrid.ColumnDefinitions[0].Width = GridLength.Auto; TabBarGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star); TabBarGrid.ColumnDefinitions[2].Width = GridLength.Auto;
            TabBarGrid.RowDefinitions[0].Height = GridLength.Auto; TabBarGrid.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star); TabBarGrid.RowDefinitions[2].Height = GridLength.Auto;
            TabBarLeft.Orientation = TabBar.Orientation = TabBarRight.Orientation = Orientation.Vertical;
            Grid.SetRow(TabBarLeft, 0); Grid.SetColumn(TabBarLeft, 0);
            Grid.SetRow(TabBarView, 1); Grid.SetColumn(TabBarView, 0);
            Grid.SetRow(TabBarRight, 2); Grid.SetColumn(TabBarRight, 0);
        }
        else
        {
            bool bottom = dock == "bottom";
            OpenLayer.RowDefinitions[0].Height = bottom ? new GridLength(TabBarH) : new GridLength(1, GridUnitType.Star);
            OpenLayer.RowDefinitions[1].Height = bottom ? new GridLength(1, GridUnitType.Star) : new GridLength(TabBarH);
            OpenLayer.ColumnDefinitions[0].Width = GridLength.Auto;
            OpenLayer.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);

            Grid.SetRow(HostWrap, bottom ? 1 : 0); Grid.SetRowSpan(HostWrap, 1);
            Grid.SetColumn(HostWrap, 0); Grid.SetColumnSpan(HostWrap, 2);
            HostWrap.Margin = new Thickness(14, 0, 0, 0);

            Grid.SetRow(TabBarBorder, bottom ? 0 : 1); Grid.SetRowSpan(TabBarBorder, 1);
            Grid.SetColumn(TabBarBorder, 0); Grid.SetColumnSpan(TabBarBorder, 2);
            TabBarBorder.BorderThickness = bottom ? new Thickness(0, 0, 0, 1) : new Thickness(0, 1, 0, 0);
            TabBarBorder.Margin = new Thickness(14, 0, 14, 0);

            TabBarGrid.VerticalAlignment = VerticalAlignment.Center;
            TabBarGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
            TabBarGrid.ColumnDefinitions[0].Width = GridLength.Auto; TabBarGrid.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star); TabBarGrid.ColumnDefinitions[2].Width = GridLength.Auto;
            TabBarGrid.RowDefinitions[0].Height = GridLength.Auto; TabBarGrid.RowDefinitions[1].Height = GridLength.Auto; TabBarGrid.RowDefinitions[2].Height = GridLength.Auto;
            TabBarLeft.Orientation = TabBar.Orientation = TabBarRight.Orientation = Orientation.Horizontal;
            Grid.SetRow(TabBarLeft, 0); Grid.SetColumn(TabBarLeft, 0);
            Grid.SetRow(TabBarView, 0); Grid.SetColumn(TabBarView, 1);
            Grid.SetRow(TabBarRight, 0); Grid.SetColumn(TabBarRight, 2);
        }
    }

    /// <summary>Island size: user-chosen percent, or automatic by screen width (1536 DIP = 100%). Window is widened enough so the open panel isn't clipped.</summary>
    void ApplyScale() => PositionTop();

    void ScheduleDisplayResync()
    {
        ResyncDisplay();
        _displaySettleT.Stop();
        _displaySettleT.Start();
    }

    void ResyncDisplay()
    {
        ExtraDisplayChanged();
        ApplyScale();
        if (_isPrimary) SyncMonitors();
        if (_shown && !_capturing) EnsureTopmost();
    }

    void EnsureTopmost()
    {
        if (!Topmost) Topmost = true;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    void PositionTop(double? pillW = null, double? pillH = null)
    {
        var b = Scr.Bounds;
        var wa = Scr.WorkingArea;
        _lastScrBounds = b;
        double scale = Native.MonitorDpiScale(b);
        double openW = SideDock ? OpenW + TabBarH : OpenW;
        double openH = OpenHeight;
        double pw = pillW ?? (_open ? openW : (_idle.W > 0 ? _idle.W : Pill.Width));
        double ph = pillH ?? (_open ? openH : (_idle.H > 0 ? _idle.H : Pill.Height));
        var rect = IslandLayout.ComputeDockedRect(
            Dock, b.Left, b.Top, b.Width, b.Height, wa.Left, wa.Top, wa.Right, wa.Bottom, scale,
            Settings.Cur.IslandScale, Settings.Cur.IslandOffsetX, pw, ph,
            Settings.Cur.IslandShape != "pill", OpenW, TabH + LiveExtra + TabExtra, TabBarH, Flare);
        _userScale.ScaleX = _userScale.ScaleY = rect.Zoom;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Width = rect.DipWidth;
            Height = rect.DipHeight;
            Native.SetWindowPos(hwnd, _shown ? Native.HWND_TOPMOST : IntPtr.Zero, rect.PxLeft, rect.PxTop, rect.PxWidth, rect.PxHeight,
                (_shown ? 0u : Native.SWP_NOZORDER) | Native.SWP_NOACTIVATE);
        }
        else
        {
            Width = rect.DipWidth;
            Height = rect.DipHeight;
            Left = rect.PxLeft / scale;
            Top = rect.PxTop / scale;
        }
    }

    // ---------- pill shape: concave shoulders at docked edge like a notch ----------
    void BuildShape()
    {
        double w = Pill.ActualWidth, h = Pill.ActualHeight;
        if (w < 10 || h < 10) return;
        double R = Flare, r = Settings.Cur.PillRadius >= 8 ? Math.Min(Settings.Cur.PillRadius, Math.Min(w, h) / 2) : Math.Clamp(Math.Min(w, h) / 2, 14, 28);
        if (Settings.Cur.IslandShape == "pill")   // Dynamic style: rounded capsule without concave shoulders
        {
            Shape.Margin = new Thickness(0);
            var rg = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
            rg.Freeze();
            Shape.Data = rg;
            return;
        }
        var g = new StreamGeometry();
        if (Dock == "bottom")
        {
            Shape.Margin = new Thickness(-12, 0, -12, 0);
            using var c = g.Open();
            c.BeginFigure(new Point(0, h), true, true);
            c.LineTo(new Point(w + 2 * R, h), true, false);
            c.ArcTo(new Point(w + R, h - R), new Size(R, R), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(w + R, r), true, false);
            c.ArcTo(new Point(w + R - r, 0), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(R + r, 0), true, false);
            c.ArcTo(new Point(R, r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(R, h - R), true, false);
            c.ArcTo(new Point(0, h), new Size(R, R), 0, false, SweepDirection.Clockwise, true, false);
        }
        else if (Dock == "left")
        {
            Shape.Margin = new Thickness(0, -12, 0, -12);
            using var c = g.Open();
            c.BeginFigure(new Point(0, 0), true, true);
            c.LineTo(new Point(0, h + 2 * R), true, false);
            c.ArcTo(new Point(R, h + R), new Size(R, R), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(w - r, h + R), true, false);
            c.ArcTo(new Point(w, h + R - r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(w, R + r), true, false);
            c.ArcTo(new Point(w - r, R), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(R, R), true, false);
            c.ArcTo(new Point(0, 0), new Size(R, R), 0, false, SweepDirection.Clockwise, true, false);
        }
        else if (Dock == "right")
        {
            Shape.Margin = new Thickness(0, -12, 0, -12);
            using var c = g.Open();
            c.BeginFigure(new Point(w, 0), true, true);
            c.LineTo(new Point(w, h + 2 * R), true, false);
            c.ArcTo(new Point(w - R, h + R), new Size(R, R), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(r, h + R), true, false);
            c.ArcTo(new Point(0, h + R - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(0, R + r), true, false);
            c.ArcTo(new Point(r, R), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(w - R, R), true, false);
            c.ArcTo(new Point(w, 0), new Size(R, R), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        else
        {
            Shape.Margin = new Thickness(-12, 0, -12, 0);   // Notch style: concave shoulders flare out on both sides
            using var c = g.Open();
            c.BeginFigure(new Point(0, 0), true, true);
            c.LineTo(new Point(w + 2 * R, 0), true, false);
            c.ArcTo(new Point(w + R, R), new Size(R, R), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(w + R, h - r), true, false);
            c.ArcTo(new Point(w + R - r, h), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(R + r, h), true, false);
            c.ArcTo(new Point(R, h - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            c.LineTo(new Point(R, R), true, false);
            c.ArcTo(new Point(0, 0), new Size(R, R), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        g.Freeze();
        Shape.Data = g;
    }

    // ---------- tab bar ----------
    void BuildTabBar()
    {
        TabBarLeft.Children.Clear();
        TabBar.Children.Clear();
        TabBarRight.Children.Clear();
        _tabBtns.Clear();
        AddTabButton("toolbox", TabBarLeft);
        foreach (var key in TabOrder)
            if (!Settings.Cur.HiddenTabs.Contains(key)) AddTabButton(key, TabBar);
        AddTabButton("settings", TabBarRight);
        Highlight();
    }

    void AddTabButton(string key, Panel bar)
    {
        var label = UI.T(TabMeta[key].Label, 12.5, UI.Fg, true);
        label.Margin = new Thickness(6, 0, 2, 0);
        label.Visibility = Visibility.Collapsed;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = UI.Icon(TabMeta[key].Glyph, 16, UI.TabIcon(key));
        row.Children.Add(icon);
        row.Children.Add(label);
        var box = UI.Btn(row, () => Select(key), Brushes.Transparent, 14, new Thickness(10, 6, 10, 6));
        box.Margin = new Thickness(1, 0, 1, 0);
        box.ToolTip = L.T(TabMeta[key].Label);   // icon-only without label: tooltip also serves as screen reader name
        bar.Children.Add(box);
        _tabBtns[key] = (box, label, icon);
    }

    void Highlight()
    {
        foreach (var (k, b) in _tabBtns)
        {
            bool on = k == _cur?.Key;
            bool styled = false;
            ExtraHighlight(b.Box, b.Label, b.Icon, on, ref styled);
            if (styled) continue;
            b.Box.Background = on ? UI.CardOn : Brushes.Transparent;
            b.Box.BorderBrush = on ? UI.Hairline : Brushes.Transparent;
            b.Label.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            b.Icon.Foreground = on && k == "music" ? TabAccent() : UI.TabIcon(k);
            b.Icon.Opacity = on ? 1.0 : 0.78;
        }
    }

    // Optional parts that are compiled only when present (see ZaxLet.csproj); without them these calls vanish.
    partial void ExtraThemeApplied();
    partial void ExtraClosed();
    partial void ExtraDisplayChanged();
    partial void ExtraHighlight(Border box, TextBlock label, TextBlock icon, bool on, ref bool styled);
    partial void ExtraTint(ref bool tinted);
    partial void ExtraPinStyle();
    partial void ExtraLeave();

    /// <summary>Active tab icon follows the playing song's album art color (same as neon border); without a song it uses the accent color.</summary>
    Brush TabAccent()
    {
        var ms = MediaService.I;
        if (!Settings.Cur.TintCover || !ms.HasSession || ms.CoverColor is not { } c) return UI.Accent;
        var br = new SolidColorBrush(c); br.Freeze();
        return br;
    }

    // ---------- open / close ----------
    public void OpenNow()
    {
        if (_capturing) return;
        if (_snooze) SetSnooze(false);
        if (_fs) { _fsForceShow = true; CheckFullscreen(); }
        if (!_shown || !IsVisible) { _shown = true; Show(); Pop(true); }
        PositionTop();
        EnsureTopmost();
        Open();
        _closeT.Start();
    }

    /// <summary>Open island directly on a specific tab ("open monitor" command in Quick Actions).</summary>
    public void GoTab(string key) { OpenNow(); if (_open) Select(key); }

    void Open(string tabKey = null)
    {
        if (_capturing || _open || _fs || _snooze) return;   // in fullscreen the pill only shows clock and battery
        _open = true;
        SyncViz();
        OpenLayer.Visibility = Visibility.Visible;
        Fade(IdleLayer, 0, 90, () => { if (_open) IdleLayer.Visibility = Visibility.Collapsed; });
        Fade(OpenLayer, 1, 200, null, 70);
        var key = tabKey ?? (Settings.Cur.OpenTab != "last" && !OpensWindow(Settings.Cur.OpenTab) && TabMeta.ContainsKey(Settings.Cur.OpenTab)
            ? Settings.Cur.OpenTab
            : Settings.Cur.LastTab == "settings" ? "music" : Settings.Cur.LastTab);
        try { Select(key); }
        catch (Exception ex) { App.Log(ex); Close_(); }
    }

    void TogglePin()
    {
        _pinned = !_pinned;
        UpdatePinButton();
        if (_pinned) _closeT.Stop();
        else if (_open && !Pill.IsMouseOver) _closeT.Start();
    }

    void UpdatePinButton()
    {
        var tip = L.T(_pinned ? "Lepas sematan island" : "Sematkan island");
        _pinIcon.Text = _pinned ? "\uE840" : "\uE718";
        _pinIcon.Foreground = _pinned ? UI.Accent : UI.Dim;
        _pinBtn.Background = _pinned ? UI.AccentBg : Brushes.Transparent;
        _pinBtn.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(_pinBtn, tip);
        ExtraPinStyle();
    }

    void Close_()
    {
        if (!_open) return;
        ExtraLeave();
        _open = false;
        SyncViz();
        _curShown = false;
        _pinned = false;
        UpdatePinButton();
        _cur?.OnHide();
        Keyboard.ClearFocus();
        Settings.Save();
        Shape.Fill = ThemeFill();
        IdleLayer.Visibility = Visibility.Visible;
        Fade(OpenLayer, 0, 90, () => { if (!_open) OpenLayer.Visibility = Visibility.Collapsed; });
        Fade(IdleLayer, 1, 180, null, 60);
        RefreshIdle();
        SetSize(_idle.W, _idle.H);
        RestoreFocus();
    }

    /// <summary>New tab (not the one in the pill); used for preview in the settings window.</summary>
    public TabView MakeView(string key)
    {
        var v = _make[key]();
        // all tabs have the same height: short tabs are centered, others fill the height
        foreach (UIElement c in v.Children)
            if (c is FrameworkElement fe) fe.VerticalAlignment = v.CenterV ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        return v;
    }

    /// <summary>Build the monitor tab early and take its first sample so it is already populated when opened (one-time startup spike).</summary>
    public void Prewarm()
    {
        if (!_views.TryGetValue("monitor", out var v)) _views["monitor"] = v = MakeView("monitor");
        ((MonitorView)v).Warm();
    }

    void Select(string key)
    {
        if (key == "settings") { SettingsWindow.ShowIt(); return; }
        if (key == "toolbox") { ToolboxWindow.ShowIt(); return; }
        if (!_make.ContainsKey(key) || Settings.Cur.HiddenTabs.Contains(key))
            key = TabOrder.First(k => !Settings.Cur.HiddenTabs.Contains(k));
        if (PillVisibility.ShouldSkipSelect(_curShown, _cur?.Key, key) && Host.Children.Contains(_cur)) return;
        if (_cur != null && _cur.Key == key && Host.Children.Contains(_cur))
        {
            Highlight();
            try { _cur.OnShow(); }
            catch (Exception ex) { App.Log(ex); }
            SetSize(SideDock ? OpenW + TabBarH : OpenW, OpenHeight);
            ApplyTint();
            _trimOpenT.Stop();
            _trimOpenT.Start();
            _curShown = true;
            return;
        }
        var prevKey = _cur?.Key;
        if (key != "usage") ExtraLeave();
        if (_cur != null) { _cur.OnHide(); Host.Children.Clear(); }
        if (!_views.TryGetValue(key, out var v)) _views[key] = v = MakeView(key);
        _cur = v;
        Settings.Cur.LastTab = key;
        UsageHook.Hit("tab:" + key);
        Host.Children.Add(v);
        // transition: new tab fades in while sliding from the target tab's direction (right if index is larger)
        int dir = prevKey == null || prevKey == key ? 0 : Array.IndexOf(TabOrder, key) > Array.IndexOf(TabOrder, prevKey) ? 1 : -1;
        var slide = new TranslateTransform(dir * 22, dir == 0 ? 8 : 0);
        v.RenderTransform = slide;
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        slide.BeginAnimation(TranslateTransform.XProperty, Fast(new DoubleAnimation(dir * 22, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease }));
        slide.BeginAnimation(TranslateTransform.YProperty, Fast(new DoubleAnimation(dir == 0 ? 8 : 0, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease }));
        v.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        Highlight();
        try { v.OnShow(); }
        catch (Exception ex) { App.Log(ex); }
        SetSize(SideDock ? OpenW + TabBarH : OpenW, OpenHeight);
        ApplyTint();
        _trimOpenT.Stop();
        _trimOpenT.Start();
        _curShown = true;
    }

    void SetSize(double w, double h)
    {
        PositionTop(w, h);
        var e = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var d = TimeSpan.FromMilliseconds(300);
        Pill.BeginAnimation(WidthProperty, Fast(new DoubleAnimation(w, d) { EasingFunction = e }));
        Pill.BeginAnimation(HeightProperty, Fast(new DoubleAnimation(h, d) { EasingFunction = e }));
    }

    /// <summary>Interactive animations (open/close, switch tab) stay at 60 fps; the rest follow the 30 fps default (App.OnStartup).</summary>
    static T Fast<T>(T a) where T : Timeline { Timeline.SetDesiredFrameRate(a, 60); return a; }

    static void Fade(UIElement el, double to, int ms, Action done, int delay = 0)
    {
        var a = Fast(new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delay) });
        if (done != null) a.Completed += (_, _) => done();
        el.BeginAnimation(OpacityProperty, a);
    }

    void ApplyTint()
    {
        if (!_open) return;
        bool tinted = false;
        ExtraTint(ref tinted);
        if (tinted) return;
        Highlight();
        if (Settings.Cur.Theme is not ("black" or "neon")) { Shape.Fill = ThemeFill(); return; }
        var c = MediaService.I.CoverColor;
        if (_cur?.Key != "music" || c == null || !MediaService.I.HasSession || !Settings.Cur.TintCover)
        {
            Shape.Fill = _cur != null ? TabScenes.Get(_cur.Key) : ThemeFill();
            return;
        }
        var t = Color.FromRgb((byte)(c.Value.R * .6), (byte)(c.Value.G * .6), (byte)(c.Value.B * .6));
        var br = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        br.GradientStops.Add(new GradientStop(Colors.Black, .45));
        br.GradientStops.Add(new GradientStop(t, 1));
        Shape.Fill = br;
    }

    bool _closed;

    void OnSettingsApplied()
    {
        if (_closed) return;   // Applied still calls a secondary island that the primary closed during this same invocation
        _closeT.Interval = TimeSpan.FromMilliseconds(Math.Clamp(Settings.Cur.CloseDelayMs, 50, 600000));
        BuildTabBar();
        _idleKey = "";
        PowerSaver.Reset();
        _quotaAt = DateTime.MinValue;
        UsageService.I.InvalidateNext();
        ApplyDock(); ApplyScale(); ApplyTheme(); ApplyShowMode(); BuildShape();
        if (_isPrimary)
        {
            PerfOverlay.Refresh();
            RegisterKeys(new WindowInteropHelper(this).Handle);
            SyncMonitors();
        }
        SyncTimers();
        Arrange();
        OrderUsageChips();
        FixWidths();
        UpdateBattery();
        RefreshIdle();
        ApplyTint();
    }

    // ---------- auto-hide in fullscreen ----------
    void CheckFullscreen()
    {
        // "real": there is a reason to hide the pill (fullscreen app, or foreground window has buttons covered by the island)
        bool fsRaw = Native.ForegroundFullscreenOnPrimary(Scr.Bounds);
        if (_isPrimary) PerfOverlay.Sync(fsRaw);   // performance overlay follows fullscreen even if "hide in fullscreen" is off
        bool fsApp = Settings.Cur.AutoHideFullscreen && fsRaw;
        bool real = fsApp || (Settings.Cur.YieldOn && _yield.Blocked && !_open);   // pill currently opened by user does not yield
        if (!real) _fsForceShow = false;
        _fsApp = fsApp && !_fsForceShow;   // "always show" choice lasts while the same fullscreen app is running
        bool fs = real && !_fsForceShow;
        if (fs == _fs) return;
        _fs = fs;
        if (fs)
        {
            _closeT.Stop();
            Close_();
            _peek = false;
            _peekT.Start();
        }
        else
        {
            if (!_snoozePeek) _peekT.Stop();   // right-click hide still uses cursor peek
            _peek = false;
        }
        _idleKey = "";
        RefreshIdle();   // calls SyncVisible
    }

    void Peek()
    {
        if (_capturing) return;
        Native.GetCursorPos(out var pt);
        double scale = Native.MonitorDpiScale(Scr.Bounds);
        var sb = Scr.Bounds;
        var wa = Scr.WorkingArea;
        int thr = (int)Math.Ceiling(2 * scale);
        var hwnd = new WindowInteropHelper(this).Handle;
        double cx = sb.Left + sb.Width / 2.0, cy = sb.Top + sb.Height / 2.0;
        if (hwnd != IntPtr.Zero && Native.GetWindowRect(hwnd, out var wr)) { cx = (wr.Left + wr.Right) / 2.0; cy = (wr.Top + wr.Bottom) / 2.0; }
        if (SideDock)
        {
            double halfH = _peek ? Pill.ActualHeight * Zoom * scale / 2.0 + 8 * scale : 100 * scale;
            bool inY = Math.Abs(pt.Y - cy) <= halfH;
            bool atEdge = IslandLayout.IsCursorAtDockEdge(Dock, pt.X, pt.Y, sb.Left, sb.Top, sb.Right, sb.Bottom, wa.Bottom, thr);
            double edgeDist = Dock == "left" ? pt.X - sb.Left : sb.Right - pt.X;
            if (!_peek && atEdge && inY) { _peek = true; SyncVisible(); RefreshIdle(); }
            else if (_peek && !(inY && edgeDist <= (Pill.ActualWidth * Zoom + 8) * scale)) { _peek = false; SyncVisible(); }
        }
        else
        {
            double halfW = _peek ? Pill.ActualWidth * Zoom * scale / 2.0 + 8 * scale : 100 * scale;
            bool inX = Math.Abs(pt.X - cx) <= halfW;
            bool atEdge = IslandLayout.IsCursorAtDockEdge(Dock, pt.X, pt.Y, sb.Left, sb.Top, sb.Right, sb.Bottom, wa.Bottom, thr);
            double edgeDist = Dock == "bottom" ? wa.Bottom - pt.Y : pt.Y - sb.Top;
            if (!_peek && atEdge && inX) { _peek = true; SyncVisible(); RefreshIdle(); }
            else if (_peek && !(inX && edgeDist <= (Pill.ActualHeight * Zoom + 8) * scale)) { _peek = false; SyncVisible(); }
        }
    }

    // ---------- idle ----------
    /// <param name="onClick">Runs if the pill is clicked while the message is shown (e.g. open downloaded file, update).</param>
    /// <param name="sound">False for OSD popups that do not need a sound.</param>
    /// <param name="sticky">True to keep a dismissible banner visible until the user closes it.</param>
    public void Alert(string text, double seconds = 7, Action onClick = null, bool sound = true, bool sticky = false)
    {
        if (_isPrimary)
        {
            IslandWindow[] secs;
            lock (_secondaries) secs = _secondaries.Count > 0 ? _secondaries.ToArray() : null;
            if (secs != null)
            {
                var mp = WF.Control.MousePosition;
                var target = secs.FirstOrDefault(w => { try { return w.Scr.Bounds.Contains(mp); } catch { return false; } });
                if (target != null) { target.Alert(text, seconds, onClick, sound, sticky); return; }
            }
        }
        Dispatcher.BeginInvoke(() =>
        {
            if (_capturing)
            {
                _pendingAlerts.Enqueue((text, seconds, onClick, sound, sticky));
                return;
            }
            if (sticky)
            {
                _stickyAlerts.Add((Guid.NewGuid().ToString("N"), text));
                _idleKey = "";
                RefreshIdle();
                if (sound) SystemSounds.Asterisk.Play();
                return;
            }
            _alert = text;
            _alertAction = onClick;
            _alertUntil = DateTime.Now.AddSeconds(seconds);
            RefreshIdle();
            if (sound) SystemSounds.Asterisk.Play();
        });
    }

    void Tick()
    {
        if (_isPrimary) ExplorerLockWatch.Poll();
        if (_snooze && DateTime.Now >= _snoozeUntil) SetSnooze(false);
        CheckFullscreen();
        var s = Settings.Cur;
        var ms = MediaService.I;
        var fast = !_fs && ms.Playing && ms.Lyrics.Count > 0 && Settings.Cur.MusicLyrics && Settings.Cur.IdleLyrics;
        var want = TimeSpan.FromMilliseconds(fast ? 250 : 1000);
        if (_tick.Interval != want) _tick.Interval = want;
        if (++_batTick * _tick.Interval.TotalSeconds > 30) { _batTick = 0; UpdateBattery(); }
        // no _fs check: quota is also read while a fullscreen app is active (usage cache is used by Middleman worker); just one lightweight GET per UsageRefreshSec
        if (_isPrimary && s.IdleUsage && DateTime.Now >= _quotaAt)
        {
            _quotaAt = DateTime.Now.AddSeconds(Math.Max(1, s.UsageRefreshSec));
            _ = System.Threading.Tasks.Task.Run(() => UsageService.I.RefreshQuotaAsync());
        }
        RefreshIdle();
        RecoverIslandIfLost();
    }

    void RecoverIslandIfLost()
    {
        if (!_shown || _capturing) return;
        if (!IsVisible) { Show(); Pop(true); EnsureTopmost(); }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var sb = Scr.Bounds;
        bool drifted = sb != _lastScrBounds || (Native.GetWindowRect(hwnd, out var wr) && (wr.Right <= sb.Left || wr.Left >= sb.Right || wr.Bottom <= sb.Top || wr.Top >= sb.Bottom));
        if (drifted) PositionTop();
        else if ((Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) == 0) EnsureTopmost();
    }

    string ClockText()
    {
        var s = Settings.Cur;
        var now = DateTime.Now;
        var inv = CultureInfo.InvariantCulture;
        return s.ClockStyle switch
        {
            "colon" => now.ToString(s.ClockSeconds ? "HH:mm:ss" : "HH:mm", inv),
            "12h" => now.ToString(s.ClockSeconds ? "h:mm:ss tt" : "h:mm tt", inv),
            _ => now.ToString(s.ClockSeconds ? "HH.mm.ss" : "HH.mm", inv),
        };
    }

    void RefreshIdle()
    {
        var s = Settings.Cur;
        var ms = MediaService.I;
        bool full = !_fs;
        bool mini = MiniActive;
        if (mini != _wasMini) { _wasMini = mini; FixWidths(); UpdateBattery(); }   // entering/leaving mini clock pill: adjust clock and battery widths
        if (mini) { TimeText.Width = double.NaN; _batBox.Visibility = Visibility.Collapsed; }

        var clock = ClockText();
        if (mini && Settings.Cur.MiniClock == "date") clock += "  " + DateTime.Now.ToString("ddd d MMM", CultureInfo.CurrentUICulture);
        if (TimeText.Text != clock) TimeText.Text = clock;

        // center: AI usage, downloads, waveform
        var ip = s.IdleUsageProviders;
        bool c = _chipC.Update(UsageService.I.Claude, full && s.IdleUsage && s.UsesProvider("claude") && (ip == "both" || ip == "claude"));
        bool x = _chipX.Update(UsageService.I.Codex, full && s.IdleUsage && s.UsesProvider("codex") && (ip == "both" || ip == "codex"));
        bool a = _chipA.Update(UsageService.I.Agy, full && s.IdleUsage && s.UsesProvider("antigravity") && (ip == "both" || ip == "antigravity"));
        _usageBox.Visibility = c || x || a ? Visibility.Visible : Visibility.Collapsed;
        _voiceDot.Visibility = full && DiscordRpc.I.InVoice ? Visibility.Visible : Visibility.Collapsed;   // green dot: currently in voice channel
        UpdatePhoneDot(full);
        var live = full && !mini ? LiveActivity.Current() : null;
        string liveBadge = live == null ? "" : LiveActivity.Badge(live);
        bool liveVisChanged = (_liveBar.Visibility == Visibility.Visible) != (live != null);
        if (live != null)
        {
            _liveDot.Fill = UI.Accent;
            _liveChip.Background = UI.AccentBg;
            if (_liveText.Text != liveBadge) _liveText.Text = liveBadge;
            var tip = LiveActivity.Format(live) + "\n" + L.T("Klik kanan untuk tutup");
            if ((string)_liveChip.ToolTip != tip) _liveChip.ToolTip = tip;
            _liveChip.Visibility = Visibility.Visible;
            _liveBarDot.Fill = UI.Accent;
            _liveBar.BorderBrush = UI.Accent;
            var fullLive = LiveActivity.Format(live);
            if (_liveBarText.Text != fullLive) _liveBarText.Text = fullLive;
            _liveBar.Visibility = Visibility.Visible;
        }
        else { _liveChip.Visibility = Visibility.Collapsed; _liveBar.Visibility = Visibility.Collapsed; }
        bool stickyVisChanged = UpdateStickyRows();
        if (_open && (liveVisChanged || stickyVisChanged)) SetSize(SideDock ? OpenW + TabBarH : OpenW, OpenHeight);
        bool sp = full && s.IdleSpeed;
        if (sp) { NetMeter.Sample(); SetSpeed(NetMeter.Fmt(NetMeter.DownKb), s.IdleSpeedStyle == "both" ? NetMeter.Fmt(NetMeter.UpKb) : null); }
        _speed.Visibility = sp ? Visibility.Visible : Visibility.Collapsed;
        SetWave(full && s.IdleWave && !s.PillAudioViz && ms.HasSession && ms.Playing);
        SyncViz();

        // phone notification list: per-row expiry (paused while hovered so user has time to scroll/click)
        if (!OverNotifRows()) _rows.RemoveAll(r => DateTime.Now >= r.Until);
        const int maxRows = 1;
        int shownRows = Math.Min(_rows.Count, maxRows);
        UpdateNotifRows(maxRows);

        // line below notifications: warning > timer > lyrics (remains even when notifications stack)
        string text = null;
        double pace = 0;   // >0 for lyrics only: marquee follows line duration and stops at the end
        Brush br = UI.Dim;
        if (_alert != null)
        {
            if (DateTime.Now < _alertUntil) { text = _alert; br = UI.Accent; }
            else _alert = null;
        }
        string shareText = (PcScreenStream.Active, PcAudioOut.Active) switch
        {
            (true, true) => L.T("Layar & audio PC dibagikan · klik untuk putus"),
            (true, false) => L.T("Layar PC dibagikan · klik untuk putus"),
            (false, true) => L.T("Audio PC dibagikan · klik untuk putus"),
            _ => null,
        };
        if (text == null && shareText != null) { text = shareText; br = UI.Accent; }
        if ((_fs && !FsMusicOn && shareText == null) || (text == null && shownRows > 0)) text = null;   // notifications replace timer/lyrics: idle stays single-line
        else if (text == null && TimerService.I.Running)
            text = (TimerService.I.Mode == TMode.Stopwatch ? "Stopwatch " : "Timer ") + UI.Clock(TimerService.I.Value);
        if ((!_fs || FsMusicOn) && text == null && shownRows == 0 && s.MusicLyrics && s.IdleLyrics && ms.Playing && ms.Lyrics.Count > 0)   // lyrics turned off = idle lyrics off too
        {
            var l = ms.CurrentLine();
            text = string.IsNullOrWhiteSpace(l) ? "♪" : s.IdleRomaji ? Translit.Of(l) ?? l : l;
            pace = ms.CurrentLineSpan();
        }
        if (FsMusicOn && text == null && shownRows == 0 && !string.IsNullOrWhiteSpace(ms.Title)) text = "♪ " + ms.Title;   // fullscreen without lyrics: song title only
        if (!_fs && !mini && text == null && shownRows == 0 && s.IdleContext) text = ContextLine();   // lowest priority: yields to warning, timer, lyrics, and notifications
        Row2.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        Row2.PaceSeconds = pace;
        if (Row2.Text != (text ?? "")) Row2.Text = text ?? "";
        Row2.Foreground = br;

        var key = $"{clock.Length}|{c}|{x}|{a}|{sp}|{_chipC.Key}|{_chipX.Key}|{_chipA.Key}|{_speed.Tag}|{_batText.Text}|{_batText.Visibility}|{_waveOn}|{_vizOn}|{text != null}|{shownRows}|{_stickyAlerts.Count}|{_phoneDot.Visibility}|{_voiceDot.Visibility}|{liveBadge}|{mini}|{clock}";
        if (key != _idleKey)
        {
            _idleKey = key;
            double w = IdleWidth();
            int lines = shownRows + (text != null ? 1 : 0);
            double stickyH = _stickyAlerts.Count * StickyRowH;
            _idle = lines > 0 || _stickyAlerts.Count > 0
                ? (Math.Max(w, _stickyAlerts.Count > 0 ? 380 : 340), IdleH + 2 + RowH * lines + stickyH)
                : (w, IdleH);
            if (!_open) SetSize(_idle.W, _idle.H);
        }
        if (full) _idleFull = _idle;   // stable full pill size for YieldService (size shrinks while yielding and must not shift the decision)
        SyncVisible();
    }

    bool UpdateStickyRows()
    {
        var sig = string.Join("¦", _stickyAlerts.Select(a => a.Id + "|" + a.Text));
        if (sig == _stickySig) return false;
        _stickySig = sig;
        StickyIdleRows.Children.Clear();
        StickyOpenRows.Children.Clear();
        bool has = _stickyAlerts.Count > 0;
        StickyIdleRows.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        StickyOpenRows.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        foreach (var a in _stickyAlerts)
        {
            StickyIdleRows.Children.Add(BuildStickyRow(a.Id, a.Text));
            StickyOpenRows.Children.Add(BuildStickyRow(a.Id, a.Text));
        }
        return true;
    }

    Border BuildStickyRow(string id, string text)
    {
        var row = UI.Cols(0, -1, 0);
        var icon = UI.Icon("\uEA8F", 12, UI.Accent);
        icon.Margin = new Thickness(0, 0, 6, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var label = new TextBlock
        {
            Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text,
        };
        var close = UI.Btn(UI.T("Tutup", 11, UI.Fg, true), () => DismissStickyAlert(id), UI.CardOn, 6, new Thickness(7, 1, 7, 2));
        close.Margin = new Thickness(8, 0, 0, 0);
        close.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon.At(0, 0));
        row.Children.Add(label.At(0, 1));
        row.Children.Add(close.At(0, 2));
        var box = new Border
        {
            Height = 26, Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(8, 2, 4, 2),
            CornerRadius = new CornerRadius(8), Background = UI.AccentBg, BorderBrush = UI.Accent, BorderThickness = new Thickness(1),
            Child = row,
        };
        box.MouseRightButtonUp += (_, e) => { e.Handled = true; DismissStickyAlert(id); };
        return box;
    }

    void DismissStickyAlert(string id)
    {
        if (_stickyAlerts.RemoveAll(a => a.Id == id) > 0)
        {
            _idleKey = "";
            RefreshIdle();
        }
    }

    // rebuild rows only when contents change (Marquee runs its own animation)
    void UpdateNotifRows(int maxRows)
    {
        var sig = string.Join("¦", _rows.Select(r => r.N.Key + "|" + r.N.Title + "|" + r.N.Text + "|" + r.Count)) + "#" + maxRows;
        if (sig == _rowsSig) return;
        _rowsSig = sig;
        NotifRows.Children.Clear();
        NotifHost.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NotifScroll.MaxHeight = RowH * maxRows;
        bool more = _rows.Count > maxRows;
        NotifMore.Text = more ? "↕ " + _rows.Count : "";
        NotifScroll.Margin = new Thickness(0, 0, more ? 28 : 0, 0);
        foreach (var r in _rows)
        {
            var n = r.N;
            var g = new Grid { Height = RowH, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new Image { Width = 16, Height = 16, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Top, Source = PhoneNotifs.IconOf(n.Pkg) });
            var m = new Marquee { Foreground = Brushes.White, Text = (string.IsNullOrWhiteSpace(n.Title) ? "" : n.Title + ": ") + n.Text + (r.Count > 1 ? "   (+" + (r.Count - 1) + ")" : "") };
            Grid.SetColumn(m, 1);
            g.Children.Add(m);
            if (Settings.Cur.NotifOtp && Otp.Find(n.Title, n.Text) is { } code)
            {
                // OTP code: Copy button at the right end of the row; the code does not enter clipboard history
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var chip = UI.Btn(UI.T(L.T("Salin") + " " + code, 11.5, UI.Fg, true), () =>
                {
                    _rows.Remove(r); RefreshIdle();
                    Alert(L.T(ClipboardHistory.CopySecret(code) ? "Kode disalin" : "Gagal menyalin, coba lagi"), 2, null, false);
                }, UI.AccentBg, 9, new Thickness(9, 1, 9, 2));
                chip.Margin = new Thickness(8, 0, 0, 0); chip.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(chip, 2);
                g.Children.Add(chip);
            }
            g.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenRow(r); };   // click: open conversation (can reply) or close row
            g.MouseRightButtonUp += (_, e) => { e.Handled = true; _rows.Remove(r); RefreshIdle(); };
            NotifRows.Children.Add(g);
        }
        if (_rows.Count > 0) NotifScroll.ScrollToTop();
    }

    void OpenRow(NotifRow r)
    {
        _rows.Remove(r);
        if (r.N.Key.StartsWith("webwa:", StringComparison.Ordinal)) WebPlayer.Restore("whatsapp");
        else if (PhoneNotifs.Listed(r.N) && !_fs && !_snooze) { AppsView.WantPkg = r.N.Pkg; Open(); Select("apps"); }
        RefreshIdle();
    }

    // Idle pill width follows content. When center zone is non-empty, left and right match the wider side so center content
    // is truly centered; when empty, a 56 px gap (camera area) remains and left/right share width per their content.
    double IdleWidth()
    {
        var inf = new Size(double.PositiveInfinity, double.PositiveInfinity);
        ZoneL.Measure(inf); ZoneC.Measure(inf); ZoneR.Measure(inf);
        double l = ZoneL.DesiredSize.Width, c = ZoneC.DesiredSize.Width, r = ZoneR.DesiredSize.Width;
        var s = Settings.Cur;
        bool exact = s.IdleExactCenter && c > 0;   // center component dead-center in pill (= screen center); shorter side pads the difference
        var cols = IdleRow.ColumnDefinitions;
        cols[0].Width = cols[2].Width = exact ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        IdleRow.HorizontalAlignment = exact ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        double ex = Math.Clamp(s.IdleExtra, 0, 160);
        return ex + (exact ? Math.Max(120, c + 2 * Math.Max(l, r) + 28) : Math.Max(120, l + c + r + 28));   // spacing between components is fixed: Settings.IdleGap
    }

    // phone status dot, only two states: lit (filled) = phone connected; empty (ring only) = not connected, regardless of reason
    void UpdatePhoneDot(bool full)
    {
        if (!full || !Settings.Cur.IdlePhoneDot) { _phoneDot.Visibility = Visibility.Collapsed; return; }
        bool on = ShareServer.I.On && ShareServer.I.AppCount > 0;
        var c = UI.B("#FF38BDF8");
        _phoneDot.Fill = on ? c : Brushes.Transparent;
        _phoneDot.Stroke = on ? c : UI.B("#99FFFFFF");
        _phoneDot.StrokeThickness = 1.4;
        var bat = on ? ShareServer.I.DevicesSnapshot().FirstOrDefault(x => x.BatPct >= 0 && ShareServer.I.HasApp(x.Id)) : null;
        var tip = L.T(on ? "HP tersambung" : "HP tidak tersambung") + (bat == null ? "" : $" · {bat.BatPct}%" + (bat.BatCharging ? " ⚡" : ""));
        if ((string)_phoneDot.ToolTip != tip) _phoneDot.ToolTip = tip;
        _phoneDot.Visibility = Visibility.Visible;
    }

    void SetSpeed(string down, string up)
    {
        var tag = up == null ? down : down + "|" + up;
        if ((string)_speed.Tag == tag) return;
        _speed.Tag = tag;
        _speed.Inlines.Clear();
        _speed.Inlines.Add(new System.Windows.Documents.Run("↓ ") { Foreground = ArrowBlue, FontWeight = FontWeights.Bold });
        _speed.Inlines.Add(new System.Windows.Documents.Run(down));
        if (up == null) return;
        _speed.Inlines.Add(new System.Windows.Documents.Run("  ↑ ") { Foreground = UpTeal, FontWeight = FontWeights.Bold });
        _speed.Inlines.Add(new System.Windows.Documents.Run(up));
    }

    // place each item in the user's chosen zone; order within a zone is fixed
    void Arrange()
    {
        var s = Settings.Cur;
        ZoneL.Children.Clear(); ZoneC.Children.Clear(); ZoneR.Children.Clear();
        void Put(string pos, UIElement e) => (pos switch { "left" => ZoneL, "right" => ZoneR, _ => ZoneC }).Children.Add(e);
        Put(s.PosWave, _wave); Put(s.PosWave, _viz); Put(s.PosUsage, _usageBox); Put(s.PosSpeed, _speed); Put(s.PosClock, TimeText); Put(s.PosBattery, _batBox); Put(s.PosVoice, _voiceDot); Put(s.PosPhone, _phoneDot);
        ZoneR.Children.Add(_liveChip);
    }

    // All components have equal margin: gap between any two components = IdleGap, no extra empty space.
    void ApplyGap()
    {
        var m = new Thickness(Settings.Cur.IdleGap / 2.0, 0, Settings.Cur.IdleGap / 2.0, 0);
        TimeText.Margin = _batBox.Margin = _speed.Margin = _wave.Margin = _viz.Margin = _chipC.Margin = _chipX.Margin = _chipA.Margin = _voiceDot.Margin = _phoneDot.Margin = _liveChip.Margin = m;
        _usageBox.Margin = new Thickness(0);
    }

    // Fixed width for changing text (clock, speed, percent) so other components don't shift.
    void FixWidths()
    {
        ApplyGap();
        var s = Settings.Cur;
        string[] clocks = s.ClockStyle switch
        {
            "colon" => s.ClockSeconds ? new[] { "88:88:88", "00:00:00" } : new[] { "88:88", "00:00" },
            "12h" => s.ClockSeconds ? new[] { "88:88:88 PM", "00:00:00 PM" } : new[] { "88:88 PM", "00:00 PM" },
            _ => s.ClockSeconds ? new[] { "88.88.88", "00.00.00" } : new[] { "88.88", "00.00" },
        };
        TimeText.TextAlignment = TextAlignment.Center;
        TimeText.Width = clocks.Max(c => UI.TextWidth(c, 17, FontWeights.Bold)) + 2;
        // widest values Fmt can produce: "1023K" (just below the switch to M) and "99.9M"; so the box never grows into hundreds
        bool both = s.IdleSpeedStyle == "both";
        _speed.MinWidth = new[] { "↓ 8888K", "↓ 88.8M" }.Max(d => UI.TextWidth(both ? d + "  ↑ " + d.Substring(2) : d, 13, FontWeights.SemiBold));
        _batText.MinWidth = UI.TextWidth("88%", 14, FontWeights.Bold);   // 2 digits: fixed width without extra space; "100%" only shifts once
        _batText.TextAlignment = TextAlignment.Right;
        _chipC.Fix(); _chipX.Fix(); _chipA.Fix();
    }

    void BuildIdleWidgets()
    {
        Grid.SetColumn(Row2, 1);
        Row2Host.Children.Add(Row2);
        _onDiscord = () => { _idleKey = ""; RefreshIdle(); };
        _onShareDev = () => { _idleKey = ""; RefreshIdle(); };
        _onPhonePosted = n =>
        {
            // idle is single-line: newest notification replaces the old one (full conversations are in the Communication tab)
            // another notification from the same app while the old one is still shown is merged: one row with "(+n)" badge, not a constantly flipping row
            int count = _rows.Count > 0 && _rows[0].N.Pkg == n.Pkg && _rows[0].N.Key != n.Key && DateTime.Now < _rows[0].Until ? _rows[0].Count + 1 : _rows.Count > 0 && _rows[0].N.Key == n.Key ? _rows[0].Count : 1;
            _rows.Clear();
            _rows.Add(new NotifRow { N = n, Count = count, Until = DateTime.Now.AddSeconds(Math.Max(2, Settings.Cur.NotifShowSec)) });
            _idleKey = ""; RefreshIdle();
        };
        _onPhoneChanged = () => { _rows.RemoveAll(r => !r.N.Key.StartsWith("test") && !r.N.Key.StartsWith("webwa:", StringComparison.Ordinal) && !PhoneNotifs.IsActive(r.N.Key)); RefreshIdle(); };
        DiscordRpc.I.Changed += _onDiscord;
        ShareServer.I.DevicesChanged += _onShareDev;
        PhoneNotifs.Posted += _onPhonePosted;
        PhoneNotifs.Changed += _onPhoneChanged;
        OrderUsageChips();
        _speed.Margin = new Thickness(7, 0, 7, 0);
        for (int i = 0; i < 4; i++)
        {
            var b = new Border { Width = 3, Height = 4, Margin = new Thickness(1, 0, 0, 0), CornerRadius = new CornerRadius(1.5), Background = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            _bars.Add(b);
            _wave.Children.Add(b);
        }
        for (int i = 0; i < AudioViz.Bands; i++)
        {
            var r = new System.Windows.Shapes.Rectangle
            {
                Width = 2.5, Height = VizMinH, RadiusX = 1.2, RadiusY = 1.2,
                Margin = new Thickness(1, 0, 1, 0), Fill = UI.Accent,
                VerticalAlignment = VerticalAlignment.Center
            };
            _vizBars[i] = r;
            _viz.Children.Add(r);
        }
        _batBox.Children.Add(_batText);
        _batBox.Children.Add(_batIcon);
        var liveRow = new StackPanel { Orientation = Orientation.Horizontal };
        liveRow.Children.Add(_liveDot);
        liveRow.Children.Add(_liveText);
        _liveChip.Child = liveRow;
        _liveChip.MouseRightButtonUp += (_, e) => { e.Handled = true; if (LiveActivity.Current() is { } cur) LiveActivity.Clear(cur.Id); };
        Arrange();
        FixWidths();
        UpdateBattery();
    }

    void OrderUsageChips()
    {
        var s = Settings.Cur;
        UsageChip Chip(string k) => k switch { "claude" => _chipC, "antigravity" => _chipA, "codex" => _chipX, _ => null };
        var order = new List<UsageChip>();
        foreach (var k in new[] { s.EffectiveSlot1, s.EffectiveSlot2, "claude", "antigravity", "codex" })
        {
            var ch = Chip(k);
            if (ch != null && !order.Contains(ch)) order.Add(ch);
        }
        _usageBox.Children.Clear();
        foreach (var ch in order) _usageBox.Children.Add(ch);
    }

    void SetWave(bool on)
    {
        if (on == _waveOn) return;
        _waveOn = on;
        _wave.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < _bars.Count; i++)
        {
            if (on)
            {
                var a = new DoubleAnimation(4, 14, TimeSpan.FromMilliseconds(380 + i * 110)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(a, 20);
                _bars[i].BeginAnimation(HeightProperty, a);
            }
            else { _bars[i].BeginAnimation(HeightProperty, null); _bars[i].Height = 4; }
        }
    }

    void SyncViz()
    {
        var s = Settings.Cur;
        var ms = MediaService.I;
        bool want = _shown && !_open && !_capturing && !_fs && !MiniActive
            && s.PillAudioViz && ms.HasSession && ms.Playing;
        SetViz(want);
    }

    void SetViz(bool on)
    {
        if (on == _vizOn) return;
        _vizOn = on;
        if (on)
        {
            lock (_vizLk) { Array.Clear(_vizLevels); _vizLastTap = 0; }
            for (int i = 0; i < AudioViz.Bands; i++)
            {
                _vizBars[i].Fill = UI.Accent;
                _vizBars[i].Height = VizMinH;
            }
            _viz.Visibility = Visibility.Visible;
            _vizTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(66) };
            _vizTimer.Tick -= OnVizTick;
            _vizTimer.Tick += OnVizTick;
            _vizTimer.Start();
            AudioFlow.I.Tap += OnVizTap;
            AudioFlow.I.Acquire();
        }
        else
        {
            _vizTimer?.Stop();
            AudioFlow.I.Tap -= OnVizTap;
            AudioFlow.I.Release();
            _viz.Visibility = Visibility.Collapsed;
            for (int i = 0; i < AudioViz.Bands; i++) _vizBars[i].Height = VizMinH;
        }
    }

    void OnVizTap(float[] frame, int sampleRate)
    {
        var bands = AudioViz.BandLevels(frame, sampleRate);
        lock (_vizLk)
        {
            AudioViz.Smooth(_vizLevels, bands);
            _vizLastTap = System.Diagnostics.Stopwatch.GetTimestamp();
        }
    }

    void OnVizTick(object s, EventArgs e)
    {
        if (!_vizOn) return;
        float[] snap = new float[AudioViz.Bands];
        lock (_vizLk)
        {
            bool silent = System.Diagnostics.Stopwatch.GetTimestamp() - _vizLastTap > System.Diagnostics.Stopwatch.Frequency / 8;
            if (silent)
            {
                for (int i = 0; i < AudioViz.Bands; i++)
                    _vizLevels[i] = _vizLevels[i] < 0.01f ? 0f : _vizLevels[i] * 0.7f;
            }
            Array.Copy(_vizLevels, snap, AudioViz.Bands);
        }
        for (int i = 0; i < AudioViz.Bands; i++)
            _vizBars[i].Height = VizMinH + snap[i] * (VizMaxH - VizMinH);
    }

    // ReyLand-style battery icon: "80%" + accented body with green fill that scales with percentage
    void UpdateBattery()
    {
        _batIcon.Children.Clear();
        var ps = WF.SystemInformation.PowerStatus;
        bool none = (ps.BatteryChargeStatus & WF.BatteryChargeStatus.NoSystemBattery) != 0;
        var vis = none || !Settings.Cur.IdleBattery ? Visibility.Collapsed : Visibility.Visible;
        _batBox.Visibility = _batText.Visibility = _batIcon.Visibility = vis;
        if (vis != Visibility.Visible) return;
        double p = Math.Clamp(ps.BatteryLifePercent, 0, 1);
        _batText.Text = Math.Round(p * 100) + "%";
        _batText.Visibility = Settings.Cur.IdleBatteryPct ? Visibility.Visible : Visibility.Collapsed;
        Brush fill = p <= .2 && ps.PowerLineStatus != WF.PowerLineStatus.Online ? UI.Bad : BattGreen;
        var body = new Border { Width = 24, Height = 14, CornerRadius = new CornerRadius(4), BorderBrush = UI.B("#D9FFFFFF"), BorderThickness = new Thickness(1.4) };
        var bar = new Border { Width = Math.Max(2.5, 17.5 * p), Height = 8, CornerRadius = new CornerRadius(2), Background = fill };
        Canvas.SetLeft(bar, 3); Canvas.SetTop(bar, 3);
        var nub = new Border { Width = 2.4, Height = 6, CornerRadius = new CornerRadius(0, 2, 2, 0), Background = UI.B("#D9FFFFFF") };
        Canvas.SetLeft(nub, 24.6); Canvas.SetTop(nub, 4);
        _batIcon.Children.Add(body);
        _batIcon.Children.Add(bar);
        _batIcon.Children.Add(nub);
    }

    // used by ShelfView for drag-out so the pill does not close
    public void KeepOpen(bool on) { Dragging = on; if (!on && _open) _closeT.Start(); }

    // used by ToolsView: hide pill before capturing screen
    public void HideForCapture(Action capture, int delayMs = 200)
    {
        if (_capturing) return;
        _capturing = true;
        _closeT.Stop();
        Close_();
        OpenLayer.BeginAnimation(OpacityProperty, null);
        OpenLayer.Visibility = Visibility.Collapsed;
        IdleLayer.BeginAnimation(OpacityProperty, null);
        Pill.BeginAnimation(OpacityProperty, null);
        _pillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _pillScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _pillMove.BeginAnimation(TranslateTransform.XProperty, null);
        _pillMove.BeginAnimation(TranslateTransform.YProperty, null);
        _shown = false;
        SyncViz();
        Hide(); // Windows activates the window underneath, so "Window" mode captures the last app
        if (_isPrimary) foreach (var s in _secondaries) { s._capturing = true; s._shown = false; s.Hide(); }
        try { DwmFlush(); } catch { }
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMs) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                try { capture(); }
                catch (Exception ex) { App.Log(ex); }
                finally
                {
                    _capturing = false;
                    SyncVisible();
                    if (_isPrimary) foreach (var s in _secondaries) { s._capturing = false; s.SyncVisible(); }
                    while (_pendingAlerts.Count > 0)
                    {
                        var a = _pendingAlerts.Dequeue();
                        Alert(a.Text, a.Seconds, a.OnClick, a.Sound, a.Sticky);
                    }
                }
            };
            t.Start();
        });
    }
}
