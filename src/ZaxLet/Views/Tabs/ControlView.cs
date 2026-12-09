using System;
using System.Collections.Generic;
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

    readonly StackPanel _devices = new();
    readonly TextBlock _devErr = UI.T("", 11, UI.Bad);
    readonly StackPanel _list = new();
    readonly Grid _audioPanel = new();
    readonly Grid _netPanel = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _netInfo = new();
    readonly StackPanel _netDnsBtns = new();
    readonly TextBlock _netStatus = UI.T("", 11, UI.Dim);
    Border _tabAudio, _tabNet;
    string _mode = "audio";
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    readonly List<RowUI> _rowUIs = new();
    List<AudioOutput.Device> _lastDevs;
    List<AppMixer.Row> _lastRows;
    AppMixer.DragHandle _dragHandle;
    bool _drag;

    public ControlView()
    {
        _devErr.Visibility = Visibility.Collapsed;
        _devErr.TextWrapping = TextWrapping.Wrap;

        var devScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Margin = new Thickness(0, 6, 0, 0),
            Content = _devices
        };

        var left = UI.Rows(0, 0, -1);
        left.Margin = new Thickness(0, 0, 12, 0);
        left.Children.Add(UI.T("Perangkat keluaran", 13, null, true));
        left.Children.Add(_devErr.At(1));
        left.Children.Add(UI.Fade(devScroll).At(2));

        var right = UI.Rows(0, 0, -1);
        right.Children.Add(UI.T("Volume aplikasi", 13, null, true));
        right.Children.Add(UI.T("Mengikuti perangkat keluaran utama", 11, UI.Dim).At(1));
        right.Children.Add(UI.Fade(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _list, Margin = new Thickness(0, 6, 0, 0) }).At(2));

        _audioPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _audioPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        _audioPanel.Children.Add(left.At(0, 0));
        _audioPanel.Children.Add(right.At(0, 1));

        var netLeft = UI.Rows(0, -1);
        netLeft.Margin = new Thickness(0, 0, 14, 0);
        netLeft.Children.Add(UI.T("Jaringan aktif", 13, null, true));
        netLeft.Children.Add(_netInfo.At(1));
        var netRight = UI.Rows(0, 0, -1);
        netRight.Children.Add(UI.T("Ganti DNS cepat", 13, null, true));
        _netStatus.Margin = new Thickness(0, 2, 0, 6);
        netRight.Children.Add(_netStatus.At(1));
        netRight.Children.Add(_netDnsBtns.At(2));
        _netPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        _netPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.8, GridUnitType.Star) });
        _netPanel.Children.Add(netLeft.At(0, 0));
        _netPanel.Children.Add(netRight.At(0, 1));

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        _tabAudio = UI.Btn(UI.T("Audio", 12, UI.Fg, true), () => SetMode("audio"), UI.CardOn, 10, new Thickness(10, 4, 10, 4));
        _tabNet = UI.Btn(UI.T("Jaringan & DNS", 12, UI.Dim, true), () => SetMode("net"), UI.Card, 10, new Thickness(10, 4, 10, 4));
        _tabNet.Margin = new Thickness(6, 0, 0, 0);
        bar.Children.Add(_tabAudio);
        bar.Children.Add(_tabNet);

        var root = UI.Rows(0, -1);
        root.Children.Add(bar);
        root.Children.Add(_audioPanel.At(1));
        root.Children.Add(_netPanel.At(1));
        Children.Add(root);
        _t.Tick += (_, _) =>
        {
            if (_drag) return;
            if (_mode == "audio") { RenderDevices(); Render(); }
            else RenderNet();
        };   // periodic refresh: devices or apps appear/disappear, volume/default changed from elsewhere
    }

    void SetMode(string m)
    {
        _mode = m;
        bool net = m == "net";
        _audioPanel.Visibility = net ? Visibility.Collapsed : Visibility.Visible;
        _netPanel.Visibility = net ? Visibility.Visible : Visibility.Collapsed;
        _tabAudio.Background = net ? UI.Card : UI.CardOn;
        _tabNet.Background = net ? UI.CardOn : UI.Card;
        ((TextBlock)_tabAudio.Child).Foreground = net ? UI.Dim : UI.Fg;
        ((TextBlock)_tabNet.Child).Foreground = net ? UI.Fg : UI.Dim;
        if (net) RenderNet(); else { RenderDevices(); Render(); }
    }

    void RenderNet()
    {
        var st = NetDns.Read();
        _netInfo.Children.Clear();
        _netDnsBtns.Children.Clear();
        void InfoRow(string k, string v, bool copy = false)
        {
            if (string.IsNullOrEmpty(v)) return;
            var sp = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
            sp.Children.Add(UI.T(k, 10.5, UI.Dim));
            if (copy)
            {
                var vt = UI.T(v, 12.5, UI.Fg, true);
                var b = UI.Btn(vt, () => { try { Clipboard.SetText(v); vt.Text = L.T("Disalin ✓"); } catch { } }, UI.Card, 8, new Thickness(8, 3, 8, 3));
                b.HorizontalAlignment = HorizontalAlignment.Left;
                b.Margin = new Thickness(0, 2, 0, 0);
                b.ToolTip = L.T("Klik untuk salin");
                sp.Children.Add(b);
            }
            else sp.Children.Add(UI.T(v, 12.5, UI.Fg, true));
            _netInfo.Children.Add(sp);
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
        var wrap = new WrapPanel();
        foreach (var (lbl, p1, p2) in NetDns.Presets)
        {
            var (label, a, b) = (lbl, p1, p2);
            bool active = string.IsNullOrEmpty(a) ? st.DnsText.StartsWith("DHCP") : st.DnsText.StartsWith(a);
            var btn = UI.Btn(UI.T(label, 12, active ? UI.Fg : UI.Dim, active), () =>
            {
                if (string.IsNullOrEmpty(st.Adapter)) return;
                _netStatus.Text = NetDns.ApplyDns(st.Adapter, a, b) ? L.F("Menerapkan DNS {0}…", label) : L.T("Gagal menerapkan DNS");
            }, active ? UI.AccentBg : UI.Card, 10, new Thickness(11, 6, 11, 6));
            btn.Margin = new Thickness(0, 0, 6, 6);
            wrap.Children.Add(btn);
        }
        var flush = UI.Btn(UI.T("Flush DNS", 12, UI.Dim), () => { NetDns.FlushDns(); _netStatus.Text = L.T("Cache DNS dibersihkan ✓"); }, UI.Card, 10, new Thickness(11, 6, 11, 6));
        flush.Margin = new Thickness(0, 0, 6, 6);
        wrap.Children.Add(flush);
        _netDnsBtns.Children.Add(wrap);
    }

    public override void OnShow()
    {
        _devErr.Text = "";
        _devErr.Visibility = Visibility.Collapsed;
        _lastDevs = null;
        RenderDevices();
        Render();
        _t.Start();
    }
    public override void OnHide() { _t.Stop(); EndDrag(); }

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
}
