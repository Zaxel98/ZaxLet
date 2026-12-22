using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZaxLet;

/// <summary>Control panel: container for all controls. Currently holds the per-app volume mixer (Spotify, Discord, games separately).</summary>
public sealed class ControlView : TabView
{
    public override string Key => "ctrl";
    public override string Glyph => "";
    public override string Label => "Control Panel";
    public override bool CenterV => false;

    static readonly Style FocusRing = MakeFocusRing();
    static Style MakeFocusRing()
    {
        var r = new FrameworkElementFactory(typeof(System.Windows.Shapes.Rectangle));
        r.SetValue(System.Windows.Shapes.Shape.StrokeProperty, Brushes.White);
        r.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.5);
        r.SetValue(System.Windows.Shapes.Rectangle.RadiusXProperty, 5.0);
        r.SetValue(System.Windows.Shapes.Rectangle.RadiusYProperty, 5.0);
        var st = new Style();
        st.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate { VisualTree = r }));
        return st;
    }

    sealed class VolumeSlider : Grid
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer : FrameworkElementAutomationPeer
        {
            public Peer(VolumeSlider o) : base(o) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
            protected override string GetClassNameCore() => "Slider";
        }
    }

    sealed class RowUI
    {
        public Bar Bar;
        public TextBlock Pct;
        public float Vol;
        public bool Mute;

        public void Update(float vol, bool mute)
        {
            Vol = vol;
            Mute = mute;
            Bar.Set(mute ? 0 : vol);
            Pct.Text = mute ? L.T("Bisu") : Math.Round(vol * 100) + "%";
        }
    }

    sealed class BrightRowUI
    {
        public MonitorBrightness.Entry Entry;
        public Bar Bar;
        public TextBlock Pct;
        public int LastReadPct;
        public int CurrentPct;
        public bool HasPendingWrite;
        public bool IsContrast;
        public DateTime LastWriteUtc = DateTime.MinValue;
        public CancellationTokenSource DebounceCts;
        public int Value => IsContrast ? Entry.Contrast : Entry.Percent;

        public void SetVisual(int pct)
        {
            CurrentPct = Math.Clamp(pct, 0, 100);
            Bar.Set(CurrentPct / 100.0);
            Pct.Text = CurrentPct + "%";
        }
    }

    readonly StackPanel _devices = new();
    readonly TextBlock _devErr = UI.T("", 11, UI.Bad);
    readonly StackPanel _list = new();
    readonly StackPanel _brightnessSection = new();
    readonly TextBlock _brightEmpty = UI.T("Membaca layar...", 11.5, UI.Dim);
    readonly Grid _brightPanel = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _brightnessList = new();
    readonly Grid _audioPanel = new();
    readonly Grid _netPanel = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _netInfo = new();
    readonly StackPanel _netDnsBtns = new();
    readonly TextBlock _netStatus = UI.T("", 11, UI.Dim);
    readonly Dictionary<string, (bool Ok, int LatencyMs)> _probeCache = new();
    readonly Dictionary<string, TextBlock> _probeLabels = new();
    Border _tabAudio, _tabNet, _tabBright;
    string _mode = "audio";
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    readonly List<RowUI> _rowUIs = new();
    readonly List<BrightRowUI> _brightRows = new();
    List<AudioOutput.Device> _lastDevs;
    List<AppMixer.Row> _lastRows;
    NetDns.NetState _lastNetState;
    AppMixer.DragHandle _dragHandle;
    CancellationTokenSource _probeCts;
    DateTime _lastProbeUtc = DateTime.MinValue;
    DateTime _lastBrightReadUtc = DateTime.MinValue;
    bool _brightReading;
    bool _drag;
    bool _visible;
    bool _netApplying;

    public ControlView()
    {
        _devErr.Visibility = Visibility.Collapsed;
        _devErr.TextWrapping = TextWrapping.Wrap;

        var devScroll = UI.Scroll(_devices, new Thickness(0, 6, 0, 0));

        var left = UI.Rows(0, 0, -1);
        left.Margin = new Thickness(0, 0, 12, 0);
        left.Children.Add(UI.T("Perangkat keluaran", 13, null, true));
        left.Children.Add(_devErr.At(1));
        left.Children.Add(UI.Fade(devScroll).At(2));

        _brightEmpty.TextWrapping = TextWrapping.Wrap;
        _brightnessSection.Children.Add(_brightEmpty);
        _brightnessSection.Children.Add(_brightnessList);
        _brightPanel.Children.Add(UI.Fade(UI.Scroll(_brightnessSection, new Thickness(0, 0, 0, 0))));

        var rightContent = new StackPanel();
        rightContent.Children.Add(UI.T("Volume aplikasi", 13, null, true));
        rightContent.Children.Add(UI.T("Mengikuti perangkat keluaran utama", 11, UI.Dim));
        _list.Margin = new Thickness(0, 6, 0, 0);
        rightContent.Children.Add(_list);

        var right = UI.Rows(-1);
        right.Children.Add(UI.Fade(UI.Scroll(rightContent, new Thickness(0, 0, 0, 0))));

        _audioPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _audioPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        _audioPanel.Children.Add(left.At(0, 0));
        _audioPanel.Children.Add(right.At(0, 1));

        var netLeft = UI.Rows(0, -1);
        netLeft.Margin = new Thickness(0, 0, 14, 0);
        netLeft.Children.Add(UI.T("Jaringan aktif", 12.5, null, true));
        netLeft.Children.Add(UI.Fade(UI.Scroll(_netInfo, new Thickness(0, 4, 0, 0))).At(1));
        var netRight = UI.Rows(0, 0, -1);
        netRight.Children.Add(UI.T("Ganti DNS cepat", 12.5, null, true));
        _netStatus.Margin = new Thickness(0, 2, 0, 6);
        _netStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        netRight.Children.Add(_netStatus.At(1));
        netRight.Children.Add(_netDnsBtns.At(2));
        _netPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        _netPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.85, GridUnitType.Star) });
        _netPanel.Children.Add(netLeft.At(0, 0));
        _netPanel.Children.Add(netRight.At(0, 1));

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        _tabAudio = UI.Btn(UI.T("Audio", 12, UI.Fg, true), () => SetMode("audio"), UI.CardOn, 10, new Thickness(10, 4, 10, 4));
        _tabNet = UI.Btn(UI.T("Jaringan & DNS", 12, UI.Dim, true), () => SetMode("net"), UI.Card, 10, new Thickness(10, 4, 10, 4));
        _tabNet.Margin = new Thickness(6, 0, 0, 0);
        _tabBright = UI.Btn(UI.T("Kecerahan", 12, UI.Dim, true), () => SetMode("bright"), UI.Card, 10, new Thickness(10, 4, 10, 4));
        _tabBright.Margin = new Thickness(6, 0, 0, 0);
        bar.Children.Add(_tabAudio);
        bar.Children.Add(_tabBright);
        bar.Children.Add(_tabNet);

        var root = UI.Rows(0, -1);
        root.Children.Add(bar);
        root.Children.Add(_audioPanel.At(1));
        root.Children.Add(_brightPanel.At(1));
        root.Children.Add(_netPanel.At(1));
        Children.Add(root);
        _t.Tick += (_, _) =>
        {
            if (_drag) return;
            if (_mode == "audio")
            {
                RenderDevices();
                Render();
            }
            else if (_mode == "bright")
            {
                if ((DateTime.UtcNow - _lastBrightReadUtc).TotalSeconds >= 6)
                    TriggerBrightnessRead();
            }
            else { RenderNet(); StartProbeIfNeeded(false); }
        };   // periodic refresh: devices or apps appear/disappear, volume/default changed from elsewhere
    }

    void SetMode(string m)
    {
        _mode = m;
        _audioPanel.Visibility = m == "audio" ? Visibility.Visible : Visibility.Collapsed;
        _brightPanel.Visibility = m == "bright" ? Visibility.Visible : Visibility.Collapsed;
        _netPanel.Visibility = m == "net" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (tab, key) in new[] { (_tabAudio, "audio"), (_tabBright, "bright"), (_tabNet, "net") })
        {
            tab.Background = m == key ? UI.CardOn : UI.Card;
            ((TextBlock)tab.Child).Foreground = m == key ? UI.Fg : UI.Dim;
        }
        if (m != "net") CancelProbe();
        if (m == "net") { RenderNet(force: true); StartProbeIfNeeded(true); }
        else if (m == "bright") TriggerBrightnessRead();
        else { RenderDevices(); Render(); }
    }

    void RenderNet(bool force = false)
    {
        var st = NetDns.Read();
        if (!force && st == _lastNetState && _netInfo.Children.Count > 0 && _netDnsBtns.Children.Count > 0)
            return;
        _lastNetState = st;

        _netInfo.Children.Clear();
        _netDnsBtns.Children.Clear();
        _probeLabels.Clear();

        void InfoRow(string k, string v, bool copy = false)
        {
            if (string.IsNullOrEmpty(v)) return;
            var row = UI.Cols(72, -1);
            row.Margin = new Thickness(0, 0, 0, 5);
            row.Children.Add(UI.T(k, 10.5, UI.Dim));
            if (copy)
            {
                var vt = UI.T(v, 11.5, UI.Fg, true);
                int copySeq = 0;
                var b = UI.Btn(vt, async () =>
                {
                    int seq = ++copySeq;
                    try
                    {
                        Clipboard.SetText(v);
                        vt.Text = L.T("Disalin ✓");
                        await Task.Delay(1500);
                        if (seq == copySeq) vt.Text = v;
                    }
                    catch { }
                }, UI.Card, 7, new Thickness(7, 2, 7, 2));
                b.HorizontalAlignment = HorizontalAlignment.Left;
                b.ToolTip = L.T("Klik untuk salin");
                row.Children.Add(b.At(0, 1));
            }
            else
            {
                var vt = UI.T(v, 11.5, UI.Fg, true);
                vt.ToolTip = v;
                row.Children.Add(vt.At(0, 1));
            }
            _netInfo.Children.Add(row);
        }

        if (string.IsNullOrEmpty(st.Adapter))
            _netInfo.Children.Add(UI.T("Tidak ada jaringan aktif.", 12, UI.Dim));
        else
        {
            InfoRow("Adaptor", st.Adapter);
            InfoRow("IP Lokal", st.LocalIp, true);
            InfoRow("IP Tailscale", st.TailscaleIp, true);
            InfoRow("DNS Saat Ini", st.DnsText);
        }

        var presetGrid = UI.Cols(-1, -1, -1);
        presetGrid.Margin = new Thickness(0, 0, 0, 6);
        int col = 0;
        foreach (var (lbl, p1, p2) in NetDns.Presets)
        {
            if (string.IsNullOrEmpty(p1)) continue;
            var (label, a, b) = (lbl, p1, p2);
            bool active = !st.IsDhcp
                && string.Equals(st.PrimaryDns, a, StringComparison.OrdinalIgnoreCase)
                && string.Equals(st.SecondaryDns, b, StringComparison.OrdinalIgnoreCase);

            var card = new StackPanel();
            var top = UI.Cols(-1, 0);
            top.Children.Add(UI.T(label, 11.5, active ? UI.Fg : UI.Dim, active));
            if (active)
            {
                var mark = UI.Icon("\uE73E", 10, UI.Accent);
                mark.Margin = new Thickness(4, 0, 0, 0);
                top.Children.Add(mark.At(0, 1));
            }
            card.Children.Add(top);
            card.Children.Add(UI.T(a, 10, UI.Dim));
            var probe = UI.T("", 10, UI.Dim);
            probe.Margin = new Thickness(0, 2, 0, 0);
            UpdateProbeLabel(probe, a);
            _probeLabels[a] = probe;
            card.Children.Add(probe);

            var btn = UI.Btn(card, () => _ = ApplyDnsAction(label, a, b), active ? UI.AccentBg : UI.Card, 8, new Thickness(8, 5, 8, 5));
            btn.Margin = new Thickness(col > 0 ? 5 : 0, 0, 0, 0);
            presetGrid.Children.Add(btn.At(0, col));
            col++;
        }
        _netDnsBtns.Children.Add(presetGrid);

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        bool dhcpActive = st.IsDhcp && !string.IsNullOrEmpty(st.Adapter);
        var dhcpInner = new StackPanel { Orientation = Orientation.Horizontal };
        if (dhcpActive)
        {
            var mark = UI.Icon("\uE73E", 10, UI.Accent);
            mark.Margin = new Thickness(0, 0, 5, 0);
            dhcpInner.Children.Add(mark);
        }
        dhcpInner.Children.Add(UI.T("Otomatis (DHCP)", 11.5, dhcpActive ? UI.Fg : UI.Dim, dhcpActive));
        var dhcpBtn = UI.Btn(dhcpInner, () => _ = ApplyDnsAction(L.T("Otomatis (DHCP)"), "", ""), dhcpActive ? UI.AccentBg : UI.Card, 8, new Thickness(10, 5, 10, 5));
        dhcpBtn.ToolTip = L.T("Kembalikan pengaturan DNS otomatis dari router (DHCP)");
        actions.Children.Add(dhcpBtn);

        var flushBtn = UI.Btn(UI.T("Flush DNS", 11.5, UI.Dim), () => _ = FlushDnsAction(), UI.Card, 8, new Thickness(10, 5, 10, 5));
        flushBtn.Margin = new Thickness(6, 0, 0, 0);
        actions.Children.Add(flushBtn);

        _netDnsBtns.Children.Add(actions);
    }

    void UpdateProbeLabel(TextBlock tb, string ip)
    {
        if (_probeCache.TryGetValue(ip, out var res))
        {
            tb.Foreground = res.Ok ? UI.Good : UI.Bad;
            tb.Text = res.Ok ? $"● {res.LatencyMs} ms" : L.T("● Tidak merespons");
        }
        else
        {
            tb.Foreground = UI.Dim;
            tb.Text = L.T("Memeriksa…");
        }
    }

    void CancelProbe()
    {
        _probeCts?.Cancel();
        _probeCts?.Dispose();
        _probeCts = null;
    }

    void StartProbeIfNeeded(bool force)
    {
        if (!_visible || _mode != "net") return;
        if (!force && (DateTime.UtcNow - _lastProbeUtc).TotalSeconds < 10) return;

        CancelProbe();
        _lastProbeUtc = DateTime.UtcNow;
        var cts = _probeCts = new CancellationTokenSource();
        var ct = cts.Token;

        foreach (var (_, p1, _) in NetDns.Presets)
        {
            if (string.IsNullOrEmpty(p1)) continue;
            string ip = p1;
            _ = Task.Run(async () =>
            {
                var res = await NetDns.ProbeDnsAsync(ip, 1500, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (ct.IsCancellationRequested || !_visible || _mode != "net") return;
                    _probeCache[ip] = res;
                    if (_probeLabels.TryGetValue(ip, out var tb))
                        UpdateProbeLabel(tb, ip);
                });
            }, ct);
        }
    }

    async Task ApplyDnsAction(string label, string p1, string p2)
    {
        if (_netApplying) return;
        var st = NetDns.Read();
        if (string.IsNullOrEmpty(st.Adapter))
        {
            _netStatus.Foreground = UI.Bad;
            _netStatus.Text = L.T("Tidak ada jaringan aktif.");
            _netStatus.ToolTip = _netStatus.Text;
            return;
        }

        _netApplying = true;
        try
        {
            _netStatus.Foreground = UI.Dim;
            _netStatus.Text = string.IsNullOrEmpty(p1)
                ? L.T("Mengembalikan DNS otomatis (DHCP)…")
                : L.F("Menerapkan DNS {0}…", label);
            _netStatus.ToolTip = _netStatus.Text;

            var res = await NetDns.ApplyDnsAsync(st.Adapter, p1, p2);
            _netStatus.Foreground = res.Ok ? UI.Good : UI.Bad;
            _netStatus.Text = res.Message;
            _netStatus.ToolTip = res.Message;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _netStatus.Foreground = UI.Bad;
            _netStatus.Text = ex.Message;
            _netStatus.ToolTip = ex.Message;
        }
        finally
        {
            _netApplying = false;
            RenderNet(force: true);
            if (_visible && _mode == "net") StartProbeIfNeeded(true);
        }
    }

    async Task FlushDnsAction()
    {
        if (_netApplying) return;
        _netApplying = true;
        try
        {
            _netStatus.Foreground = UI.Dim;
            _netStatus.Text = L.T("Membersihkan cache DNS…");
            _netStatus.ToolTip = _netStatus.Text;

            var res = await NetDns.FlushDnsAsync();
            _netStatus.Foreground = res.Ok ? UI.Good : UI.Bad;
            _netStatus.Text = res.Message;
            _netStatus.ToolTip = res.Message;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _netStatus.Foreground = UI.Bad;
            _netStatus.Text = ex.Message;
            _netStatus.ToolTip = ex.Message;
        }
        finally
        {
            _netApplying = false;
        }
    }

    public override void OnShow()
    {
        _visible = true;
        _devErr.Text = "";
        _devErr.Visibility = Visibility.Collapsed;
        _lastDevs = null;
        if (_mode == "net")
        {
            RenderNet(force: true);
            StartProbeIfNeeded(true);
        }
        else if (_mode == "bright") TriggerBrightnessRead();
        else
        {
            RenderDevices();
            Render();
        }
        _t.Start();
    }
    public override void OnHide() { _visible = false; CancelProbe(); _t.Stop(); EndDrag(); }

    static bool SameDevices(List<AudioOutput.Device> a, List<AudioOutput.Device> b)
    {
        if (a == null || b == null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    void RenderDevices()
    {
        if (!AudioOutput.TryList(out var devs))
        {
            _devErr.Text = L.T("Gagal membaca perangkat");
            _devErr.Visibility = Visibility.Visible;
            if (_devices.Children.Count == 0)
            {
                var msg = UI.T("Tidak ada perangkat keluaran aktif.", 11.5, UI.Dim);
                msg.TextWrapping = TextWrapping.Wrap;
                _devices.Children.Add(msg);
            }
            _lastDevs = null;
            return;
        }

        if (_devErr.Visibility == Visibility.Visible && _devErr.Text == L.T("Gagal membaca perangkat"))
        {
            _devErr.Text = "";
            _devErr.Visibility = Visibility.Collapsed;
        }

        if (SameDevices(_lastDevs, devs) && _devices.Children.Count > 0)
            return;

        _lastDevs = devs;
        _devices.Children.Clear();
        if (devs.Count == 0)
        {
            var msg = UI.T("Tidak ada perangkat keluaran aktif.", 11.5, UI.Dim);
            msg.TextWrapping = TextWrapping.Wrap;
            _devices.Children.Add(msg);
            return;
        }
        foreach (var d in devs)
        {
            Grid inner;
            FrameworkElement label;
            int paren = d.Name.IndexOf('(');
            if (paren > 0)
            {
                var main = d.Name[..paren].Trim();
                var sub = d.Name[paren..].Trim();
                if (sub.StartsWith('(') && sub.EndsWith(')') && sub.Length > 2) sub = sub[1..^1].Trim();
                var sp = new StackPanel();
                var l1 = UI.T(main, 11.5, d.IsDefault ? UI.Fg : UI.Dim, d.IsDefault);
                l1.TextTrimming = TextTrimming.CharacterEllipsis;
                var l2 = UI.T(sub, 10, d.IsDefault ? UI.Dim : UI.Faint);
                l2.TextTrimming = TextTrimming.CharacterEllipsis;
                sp.Children.Add(l1);
                sp.Children.Add(l2);
                label = sp;
            }
            else
            {
                var tb = UI.T(d.Name, 11.5, d.IsDefault ? UI.Fg : UI.Dim, d.IsDefault);
                tb.TextWrapping = TextWrapping.Wrap;
                label = tb;
            }
            if (d.IsDefault)
            {
                inner = UI.Cols(0, -1);
                var mark = UI.Icon("\uE73E", 10, UI.Accent);
                mark.Margin = new Thickness(0, 0, 5, 0);
                inner.Children.Add(mark);
                inner.Children.Add(label.At(0, 1));
            }
            else
            {
                inner = UI.Cols(-1);
                inner.Children.Add(label);
            }

            var id = d.Id;
            var btn = UI.Btn(inner, () => SelectDevice(id), d.IsDefault ? UI.AccentBg : UI.Card, 8, new Thickness(8, 4, 8, 4));
            btn.Margin = new Thickness(0, 0, 0, 4);
            btn.ToolTip = d.Name;
            AutomationProperties.SetName(btn, d.IsDefault ? L.F("{0} (utama)", d.Name) : d.Name);
            _devices.Children.Add(btn);
        }
    }

    void SelectDevice(string id)
    {
        if (AudioOutput.SetDefault(id))
        {
            _devErr.Text = "";
            _devErr.Visibility = Visibility.Collapsed;
            _lastDevs = null;
            RenderDevices();
            _lastRows = null;
            Render();
        }
        else
        {
            _devErr.Text = L.T("Tidak bisa mengganti perangkat");
            _devErr.Visibility = Visibility.Visible;
        }
    }

    void EndDrag()
    {
        _drag = false;
        _dragHandle?.Dispose();
        _dragHandle = null;
    }

    void Render()
    {
        var rows = AppMixer.List();
        if (AppMixer.SameApps(_lastRows, rows))
        {
            for (int i = 0; i < _rowUIs.Count; i++)
                _rowUIs[i].Update(rows[i].Vol, rows[i].Mute);
            _lastRows = rows;
            return;
        }
        _lastRows = rows;
        _rowUIs.Clear();
        _list.Children.Clear();
        if (rows.Count == 0) { _list.Children.Add(UI.T("Belum ada aplikasi yang mengeluarkan suara.", 12, UI.Dim)); return; }
        foreach (var r in rows)
        {
            var name = r.Name;
            var (title, icon) = AppInfo.Get(name, r.Path);
            var row = UI.Cols(26, 130, -1, 40);
            row.Margin = new Thickness(0, 3, 0, 3);
            if (icon != null) row.Children.Add(new Image { Source = icon, Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left });
            row.Children.Add(UI.T(title, 12.5).At(0, 1));
            var bar = new Bar(4) { Margin = new Thickness(0, 8, 0, 8) };
            var pct = UI.T("", 12, UI.Dim);
            pct.TextAlignment = TextAlignment.Right;
            pct.Cursor = Cursors.Hand;
            pct.Background = Brushes.Transparent;
            var rui = new RowUI { Bar = bar, Pct = pct };
            rui.Update(r.Vol, r.Mute);
            _rowUIs.Add(rui);

            pct.MouseLeftButtonDown += (_, e) =>
            {
                bool nextMute = !rui.Mute;
                AppMixer.SetMute(name, nextMute);
                rui.Update(rui.Vol, nextMute);
                e.Handled = true;
            };

            var hit = new VolumeSlider
            {
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Margin = new Thickness(4, 0, 8, 0),
                Focusable = true,
                FocusVisualStyle = FocusRing
            };
            AutomationProperties.SetName(hit, title);
            hit.Children.Add(bar);

            var last = DateTime.MinValue;
            void From(MouseEventArgs e, bool force)
            {
                if (bar.ActualWidth <= 0 || !force && (DateTime.Now - last).TotalMilliseconds < 60) return;
                last = DateTime.Now;
                float f = (float)Math.Clamp(e.GetPosition(bar).X / bar.ActualWidth, 0, 1);
                if (rui.Mute && f > 0) AppMixer.SetMute(name, false);
                if (_dragHandle != null) _dragHandle.Set(f);
                else AppMixer.Set(name, f);
                rui.Update(f, f <= 0 && rui.Mute);
            }
            hit.MouseLeftButtonDown += (_, e) =>
            {
                _drag = true;
                _dragHandle?.Dispose();
                _dragHandle = AppMixer.BeginDrag(name);
                hit.Focus();
                hit.CaptureMouse();
                From(e, true);
            };
            hit.MouseMove += (_, e) => { if (hit.IsMouseCaptured) From(e, false); };
            hit.MouseLeftButtonUp += (_, e) => { if (hit.IsMouseCaptured) { From(e, true); hit.ReleaseMouseCapture(); } EndDrag(); };
            hit.LostMouseCapture += (_, _) => EndDrag();
            hit.KeyDown += (_, e) =>
            {
                if (e.Key is not (System.Windows.Input.Key.Left or System.Windows.Input.Key.Right)) return;
                float next = Math.Clamp(rui.Vol + (e.Key == System.Windows.Input.Key.Right ? 0.05f : -0.05f), 0f, 1f);
                if (rui.Mute && next > 0) AppMixer.SetMute(name, false);
                AppMixer.Set(name, next);
                rui.Update(next, next <= 0 && rui.Mute);
                e.Handled = true;
            };
            row.Children.Add(hit.At(0, 2));
            row.Children.Add(pct.At(0, 3));
            _list.Children.Add(row);
        }
    }

    void TriggerBrightnessRead()
    {
        if (!_visible || _brightReading || _drag) return;
        _brightReading = true;
        var readStartedUtc = DateTime.UtcNow;
        _ = Task.Run(() => MonitorBrightness.ReadAll()).ContinueWith(t =>
        {
            var entries = t.IsCompletedSuccessfully ? t.Result : null;
            _ = Dispatcher.BeginInvoke(() =>
            {
                _brightReading = false;
                _lastBrightReadUtc = DateTime.UtcNow;
                if (entries != null && _visible && !_drag)
                    ApplyBrightnessEntries(entries, readStartedUtc);
            });
        });
    }

    void ApplyBrightnessEntries(List<MonitorBrightness.Entry> entries, DateTime readStartedUtc)
    {
        if (entries.Count == 0)
        {
            foreach (var r in _brightRows) { r.DebounceCts?.Cancel(); r.DebounceCts?.Dispose(); }
            _brightRows.Clear();
            _brightnessList.Children.Clear();
            _brightEmpty.Text = L.T("Tidak ada layar yang bisa diatur kecerahannya.");
            _brightEmpty.Visibility = Visibility.Visible;
            return;
        }

        var specs = new List<(MonitorBrightness.Entry E, bool C, string Name)>();
        int extIdx = 1;
        foreach (var e in entries)
        {
            string name = e.IsInternal
                ? L.T("Layar laptop")
                : (!string.IsNullOrEmpty(e.Name) ? e.Name : L.F("Monitor {0}", extIdx));
            if (!e.IsInternal) extIdx++;
            specs.Add((e, false, name));
            if (e.Contrast >= 0) specs.Add((e, true, name));
        }

        if (_brightRows.Count == specs.Count)
        {
            bool same = true;
            for (int i = 0; i < specs.Count; i++)
            {
                if (_brightRows[i].Entry.Id != specs[i].E.Id || _brightRows[i].Entry.Name != specs[i].E.Name || _brightRows[i].IsContrast != specs[i].C)
                {
                    same = false;
                    break;
                }
            }
            if (same)
            {
                var now = DateTime.UtcNow;
                for (int i = 0; i < specs.Count; i++)
                {
                    var r = _brightRows[i];
                    r.Entry = specs[i].E;
                    r.LastReadPct = r.Value;
                    // Ignore stale reads that started before or shortly after a user write
                    if (!r.HasPendingWrite && readStartedUtc >= r.LastWriteUtc && (now - r.LastWriteUtc).TotalMilliseconds >= 1500)
                        r.SetVisual(r.Value);
                }
                return;
            }
        }

        foreach (var r in _brightRows) { r.DebounceCts?.Cancel(); r.DebounceCts?.Dispose(); }
        _brightRows.Clear();
        _brightnessList.Children.Clear();
        _brightEmpty.Visibility = Visibility.Collapsed;

        foreach (var (entry, isContrast, displayName) in specs)
        {
            var row = UI.Cols(130, -1, 40);
            row.Margin = new Thickness(0, 3, 0, 3);
            var lbl = UI.T(isContrast ? L.T("Kontras") : displayName, 12.5, isContrast ? UI.Dim : null);
            if (isContrast) lbl.Margin = new Thickness(14, 0, 0, 0);
            lbl.TextTrimming = TextTrimming.CharacterEllipsis;
            lbl.ToolTip = displayName;
            row.Children.Add(lbl.At(0, 0));

            var bar = new Bar(4) { Margin = new Thickness(0, 8, 0, 8) };
            var pct = UI.T("", 12, UI.Dim);
            pct.TextAlignment = TextAlignment.Right;

            var rui = new BrightRowUI { Entry = entry, IsContrast = isContrast, Bar = bar, Pct = pct };
            rui.LastReadPct = rui.Value;
            rui.SetVisual(rui.Value);
            _brightRows.Add(rui);

            var hit = new VolumeSlider
            {
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Margin = new Thickness(4, 0, 8, 0),
                Focusable = true,
                FocusVisualStyle = FocusRing
            };
            AutomationProperties.SetName(hit, isContrast ? L.T("Kontras") + " " + displayName : displayName);
            hit.Children.Add(bar);

            void FromMouse(MouseEventArgs e)
            {
                if (bar.ActualWidth <= 0) return;
                int next = (int)Math.Round(Math.Clamp(e.GetPosition(bar).X / bar.ActualWidth, 0, 1) * 100);
                ScheduleBrightnessWrite(rui, next);
            }

            hit.MouseLeftButtonDown += (_, e) =>
            {
                _drag = true;
                hit.Focus();
                hit.CaptureMouse();
                FromMouse(e);
            };
            hit.MouseMove += (_, e) => { if (hit.IsMouseCaptured) FromMouse(e); };
            hit.MouseLeftButtonUp += (_, e) =>
            {
                if (hit.IsMouseCaptured) { FromMouse(e); hit.ReleaseMouseCapture(); }
                _drag = false;
            };
            hit.LostMouseCapture += (_, _) => _drag = false;
            hit.KeyDown += (_, e) =>
            {
                if (e.Key is not (System.Windows.Input.Key.Left or System.Windows.Input.Key.Right)) return;
                int next = Math.Clamp(rui.CurrentPct + (e.Key == System.Windows.Input.Key.Right ? 5 : -5), 0, 100);
                ScheduleBrightnessWrite(rui, next);
                e.Handled = true;
            };

            row.Children.Add(hit.At(0, 1));
            row.Children.Add(pct.At(0, 2));
            _brightnessList.Children.Add(row);
        }
    }

    void ScheduleBrightnessWrite(BrightRowUI rui, int targetPct)
    {
        targetPct = Math.Clamp(targetPct, 0, 100);
        rui.SetVisual(targetPct);
        rui.HasPendingWrite = true;
        rui.LastWriteUtc = DateTime.UtcNow;

        rui.DebounceCts?.Cancel();
        rui.DebounceCts?.Dispose();
        var cts = rui.DebounceCts = new CancellationTokenSource();
        var ct = cts.Token;
        var entry = rui.Entry;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(150, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return;
                Exception err;
                bool ok = rui.IsContrast ? MonitorBrightness.SetContrast(entry, targetPct, out err) : MonitorBrightness.Set(entry, targetPct, out err);
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    rui.HasPendingWrite = false;
                    rui.LastWriteUtc = DateTime.UtcNow;
                    if (ok)
                    {
                        rui.LastReadPct = targetPct;
                    }
                    else
                    {
                        if (err != null) App.Log(err);
                        rui.SetVisual(rui.LastReadPct);
                    }
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    App.Log(ex);
                    rui.HasPendingWrite = false;
                    rui.SetVisual(rui.LastReadPct);
                });
            }
        });
    }
}
