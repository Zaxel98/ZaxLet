using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZaxLet;

/// <summary>
/// One tab for multiple apps; pick the app at top left. Phone apps (WhatsApp, Telegram, etc.): reply to chats directly from the pill
/// via their notification reply actions. Discord: mic/deafen/camera via built-in shortcuts; voice status and Leave VC via RPC
/// set up once by the guide in this tab (shown when Discord buttons are first pressed). Meet: keyboard shortcuts.
/// </summary>
public sealed class AppsView : TabView
{
    public override string Key => "apps";
    public override string Glyph => "";
    public override string Label => "Komunikasi";
    public override bool CenterV => false;
    public override double H => 188;

    readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal };
    readonly Grid _body = new();
    readonly Dictionary<string, string> _draft = new();
    readonly DispatcherTimer _clip = new() { Interval = TimeSpan.FromMilliseconds(700) };
    public static string WantPkg;   // click a notification row in the pill: tab opens directly on its app
    string _sel, _lastClip = "";
    bool _picked;   // user chose an app manually; before that the tab follows the first app (phone chat if any)
    bool _wizard;

    public AppsView()
    {
        var root = UI.Rows(0, -1);
        var sv = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _chips };
        var top = UI.Cols(-1, 0);   // left: pick app; right: connected Bluetooth devices (icon + battery ring)
        top.Margin = new Thickness(0, 0, 0, 8);
        top.Children.Add(sv);
        _bt.VerticalAlignment = VerticalAlignment.Center; _bt.Margin = new Thickness(12, 0, 0, 0);
        top.Children.Add(_bt.At(0, 1));
        root.Children.Add(top);
        root.Children.Add(_body.At(1));
        Children.Add(root);
        _clip.Tick += (_, _) => ClipTick();
        _btT.Tick += (_, _) => RenderBt();
    }

    // ---------- Bluetooth: headset/controller icon with remaining battery ring ----------
    readonly StackPanel _bt = new() { Orientation = Orientation.Horizontal };
    readonly DispatcherTimer _btT = new() { Interval = TimeSpan.FromSeconds(6) };   // headset battery is reported a few seconds after connecting, then changes slowly

    /// <summary>"headset" if it reports Hands-Free battery or has an audio name; "gamepad" for controllers; otherwise "other".</summary>
    public static string BtKind(string name, bool hasBattery)
    {
        var n = (name ?? "").ToLowerInvariant();
        if (n.Contains("controller") || n.Contains("gamepad") || n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("xbox") || n.Contains("joy-con") || n.Contains("pro controller")) return "gamepad";
        if (hasBattery || n.Contains("buds") || n.Contains("airpods") || n.Contains("headset") || n.Contains("headphone") || n.Contains("earbuds") || n.Contains("soundcore") || n.Contains("wh-") || n.Contains("wf-")) return "headset";
        return "other";
    }

    void RenderBt()
    {
        _bt.Children.Clear();
        var list = IslandWindow.Instance?.BtList() ?? new();
        foreach (var (name, pct) in list.Take(3))
        {
            var kind = BtKind(name, pct != null);
            var glyph = kind == "gamepad" ? "" : kind == "headset" ? "" : "";
            var ring = new RingBadge("", 32);
            var cell = new Grid { Width = 32, Height = 32 };
            if (pct is { } p) ring.Set(p / 100.0, p <= Math.Max(10, Settings.Cur.BtLowPct) ? UI.Bad : p <= 40 ? UI.Warn : UI.Good);
            else ring.Set(0.999, UI.Faint);   // device without battery reporting: dim full ring
            cell.Children.Add(ring);
            var ic = UI.Icon(glyph, 14);
            ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center;
            cell.Children.Add(ic);
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 12, 0) };
            var nm = UI.T(name, 11, UI.Dim); nm.TextTrimming = TextTrimming.CharacterEllipsis; nm.MaxWidth = 96;
            col.Children.Add(nm);
            col.Children.Add(UI.T(pct is { } q ? q + "%" : L.T("tersambung"), 12, UI.Fg, true));
            var item = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = name };
            item.Children.Add(cell); item.Children.Add(col);
            _bt.Children.Add(item);
        }
    }

    public override void OnShow() { PhoneNotifs.Changed += OnChanged; DiscordRpc.I.Changed += OnChanged; Render(); RenderBt(); _btT.Start(); }
    public override void OnHide() { PhoneNotifs.Changed -= OnChanged; DiscordRpc.I.Changed -= OnChanged; _btT.Stop(); if (!_wizard) _clip.Stop(); }   // guide: keep watching clipboard even when pill closes (user is in browser)

    // do not rebuild while the user is typing a reply
    void OnChanged() { if (Keyboard.FocusedElement is TextBox) return; Render(); }

    void Render()
    {
        var apps = new List<(string Id, string Name, string Pkg)>();
        foreach (var g in PhoneNotifs.Inbox().GroupBy(n => n.Pkg)) apps.Add((g.Key, g.First().App + " " + g.Count(), g.Key));   // "WhatsApp 4": active conversation/notification count
        if (WantPkg != null) { if (apps.Any(a => a.Id == WantPkg)) { _sel = WantPkg; _picked = true; } WantPkg = null; }
        apps.Add(("pc:discord", "Discord", null));
        apps.Add(("pc:meet", "Google Meet", null));
        if (!_picked || _sel == null || apps.All(a => a.Id != _sel)) _sel = apps[0].Id;
        if (_wizard && DiscordRpc.I.Connected) { _wizard = false; _clip.Stop(); }   // done: Discord is connected

        _chips.Children.Clear();
        foreach (var a in apps)
        {
            var id = a.Id;
            bool on = id == _sel;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (a.Pkg != null && PhoneNotifs.IconOf(a.Pkg) is { } ic)
                row.Children.Add(new Image { Source = ic, Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0) });
            else if (a.Pkg == null)
            {
                var logo = BrandIcons.Element(id == "pc:meet" ? "googlemeet" : "discord", 15);
                logo.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(logo);
            }
            row.Children.Add(UI.T(a.Name, 12.5, on ? UI.Fg : UI.Dim, on));
            var b = UI.Btn(row, () => { _sel = id; _picked = true; Render(); }, on ? UI.CardOn : UI.Card, 12, new Thickness(10, 5, 10, 5));
            b.Margin = new Thickness(0, 0, 6, 0);
            _chips.Children.Add(b);
        }
        var wa = UI.Btn(BrandIcons.Element("whatsapp", 16), () => WebPlayer.Open("whatsapp"), UI.Card, 12, new Thickness(9, 5, 9, 5));   // logo only: the chip row is narrow
        wa.Margin = new Thickness(0, 0, 6, 0);
        wa.ToolTip = L.T("Buka WhatsApp Web di jendela ZaxLet");
        _chips.Children.Add(wa);
        if (_sel != "pc:meet")   // info button: Discord/phone connection guide whenever needed
        {
            var info = UI.IconBtn("", () => { if (_sel == "pc:discord") DiscordGuide.Show(true); else PhoneGuide.Show(true); }, 13);
            info.ToolTip = L.T("Panduan");
            _chips.Children.Add(info);
        }

        _body.Children.Clear();
        _body.Children.Add(_sel.StartsWith("pc:") ? PcPanel(_sel[3..]) : ChatPanel(_sel));
    }

    // ---------- reply to chat from phone ----------
    UIElement ChatPanel(string pkg)
    {
        var list = new StackPanel();
        var items = PhoneNotifs.Inbox(pkg);
        if (items.Count == 0)
            list.Children.Add(UI.T(ShareServer.I.AppCount == 0 ? "Aplikasi ZaxLet HP belum tersambung." : "Belum ada notifikasi dari HP.", 12, UI.Dim));
        foreach (var n in items.Take(8))
        {
            var key = n.Key;
            var card = new StackPanel { Margin = new Thickness(0, 0, 0, 7) };
            var head = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5 };
            head.Inlines.Add(new System.Windows.Documents.Run(n.Title) { FontWeight = FontWeights.SemiBold, Foreground = UI.Fg });
            var headRow = UI.Cols(-1, 0);
            headRow.Children.Add(head);
            headRow.Children.Add(UI.IconBtn("\uE711", () => { PhoneNotifs.Dismiss(key); _draft.Remove(key); }, 10).At(0, 1));   // cross: remove from list once replied
            card.Children.Add(headRow);

            // messages in this conversation: one line per message (oldest at top, newest at bottom); scrollable past 3 lines
            var msgs = new StackPanel();
            if (n.Msgs.Count == 0) n.Msgs.Add((null, n.Text));
            foreach (var (who, text) in n.Msgs)
            {
                var line = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Foreground = UI.Dim, Margin = new Thickness(0, 1, 0, 1), ToolTip = text };
                if (!string.IsNullOrWhiteSpace(who) && who != n.Title) line.Inlines.Add(new System.Windows.Documents.Run(who + ": ") { Foreground = UI.Fg });
                line.Inlines.Add(new System.Windows.Documents.Run(text));
                msgs.Children.Add(line);
            }
            var msgScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = 3 * 18, Content = msgs };
            msgScroll.Loaded += (_, _) => msgScroll.ScrollToEnd();
            card.Children.Add(msgScroll);
            if (!n.CanReply) { list.Children.Add(card); continue; }   // regular notification (Gmail etc.): read-only, dismissible

            var box =new TextBox { FontSize = 12, Padding = new Thickness(8, 3, 8, 3), Text = _draft.GetValueOrDefault(key, "") };
            var ph = new TextBlock { Text = L.T("Balas…"), Foreground = UI.Faint, FontSize = 12, IsHitTestVisible = false, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var sendText = UI.T("Kirim", 12, UI.Fg, true);
            void Send()
            {
                var t = box.Text.Trim();
                if (t.Length == 0) return;
                if (PhoneNotifs.Reply(key, t) == 0) { sendText.Text = L.T("HP offline"); return; }
                box.Text = ""; _draft.Remove(key);
                sendText.Text = L.T("Terkirim ✓");
            }
            box.TextChanged += (_, _) => { _draft[key] = box.Text; ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; if (box.Text.Length > 0) sendText.Text = L.T("Kirim"); };
            box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Send(); };
            var inRow = UI.Cols(-1, 0);
            var wrap = new Grid();
            wrap.Children.Add(box); wrap.Children.Add(ph);
            inRow.Children.Add(wrap);
            var btn = UI.Btn(sendText, Send, UI.AccentBg, 10, new Thickness(10, 5, 10, 5));
            btn.Margin = new Thickness(6, 0, 0, 0);
            inRow.Children.Add(btn.At(0, 1));
            inRow.Margin = new Thickness(0, 3, 0, 0);
            card.Children.Add(inRow);
            list.Children.Add(card);
        }
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = list };
    }

    // ---------- PC app controls ----------
    UIElement PcPanel(string app)
    {
        if (app == "discord" && _wizard) return DiscordWizard();

        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Btn(string label, string glyph, string keyName, Func<string, bool> send)
        {
            var inner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            inner.Children.Add(UI.Icon(glyph, 20));
            var t = UI.T(label, 12, UI.Dim); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 6, 0, 0);
            inner.Children.Add(t);
            var b = UI.Btn(inner, () =>
            {
                var combo = Settings.Cur.AppKeys.GetValueOrDefault(keyName, "");
                t.Text = send(combo) ? L.T(label) + " ✓" : L.T("Gagal");
            }, UI.Card, 14, new Thickness(18, 12, 18, 10));
            b.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(b);
        }
        void RBtn(string label, string glyph, bool alert, Action act, Brush bg = null)
        {
            var inner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            inner.Children.Add(UI.Icon(glyph, 20, alert ? UI.Bad : null));
            var tt = UI.T(label, 12, alert ? UI.Bad : UI.Dim); tt.HorizontalAlignment = HorizontalAlignment.Center; tt.Margin = new Thickness(0, 6, 0, 0);
            inner.Children.Add(tt);
            var b = UI.Btn(inner, act, bg ?? UI.Card, 14, new Thickness(16, 12, 16, 10));
            b.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(b);
        }

        DiscordDisplay? discordDisp = null;
        if (app == "discord")
        {
            var rpc = DiscordRpc.I;
            var disp = DiscordStatus.Describe(DiscordRpc.Configured, rpc.Connected, rpc.EverConnected, DiscordRpc.IsDiscordRunning(), rpc.InVoice, rpc.Channel, rpc.Speaking, rpc.LastError);
            discordDisp = disp;
            var st = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            st.Children.Add(new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = disp.IsConnected && rpc.InVoice ? UI.Good : disp.IsDisconnected ? UI.Warn : UI.Faint, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            st.Children.Add(UI.T(disp.Text, 12.5, disp.IsConnected && rpc.InVoice ? UI.Fg : UI.Dim, disp.IsConnected && rpc.InVoice));
            sp.Children.Add(st);
        }

        if (app == "discord" && DiscordRpc.Configured)
        {
            var rpc = DiscordRpc.I;
            RBtn(rpc.Muted ? "Mic mati" : "Mic", "", rpc.Muted, () => _ = rpc.SetMute(!rpc.Muted));
            RBtn(rpc.Deaf ? "Deafen aktif" : "Deafen", "", rpc.Deaf, () => _ = rpc.SetDeaf(!rpc.Deaf));
            if (rpc.InVoice) RBtn("Keluar VC", "", false, () => _ = rpc.Leave(), UI.BadBg);
        }
        else if (app == "discord")
        {
            // First button press: RPC connection guide (once). Afterward buttons briefly focus Discord and
            // press its built-in shortcuts (Ctrl+Shift+M mic, Ctrl+Shift+D deafen) unobtrusively.
            bool D(string combo)
            {
                if (!Settings.Cur.DiscordSetupAsked) { StartWizard(); return true; }
                return Hotkey.SendToWindow(" - Discord", combo);
            }
            Btn("Mic", "", "discord.mic", D);
            Btn("Deafen", "", "discord.deaf", D);
            RBtn("Keluar VC", "", false, StartWizard, UI.BadBg);   // requires RPC: go straight to guide
        }
        else
        {
            bool Meet(string combo) => Hotkey.SendToWindow("Meet - ", combo) || Hotkey.SendToWindow("Google Meet", combo);
            Btn("Mic", "", "meet.mic", Meet);
            Btn("Kamera", "\uE714", "meet.cam", Meet);
        }
        sp.Children.Add(row);
        var hint = UI.T(app == "discord"
            ? discordDisp.Value.Hint
            : "Tab Meet harus menjadi tab aktif di jendela Chrome/Edge; ZaxLet memindahkan fokus sebentar lalu mengembalikannya.", 11, UI.Faint);
        hint.TextWrapping = TextWrapping.Wrap; hint.Margin = new Thickness(0, 10, 0, 0);
        sp.Children.Add(hint);
        return sp;
    }

    // ---------- Discord connection guide (once) ----------
    void StartWizard()
    {
        Settings.Cur.DiscordSetupAsked = true;
        Settings.Save();
        DiscordGuide.Show(true);   // step-by-step guide in its own window (replaces small panel inside tab)
    }

    /// <summary>Client ID (17-20 digit number) and Secret (32 chars) are auto-detected from clipboard when copied on the Discord portal.</summary>
    void ClipTick()
    {
        string txt;
        try { if (!Clipboard.ContainsText()) return; txt = Clipboard.GetText().Trim(); }
        catch { return; }   // clipboard is in use by another app
        if (txt == _lastClip || txt.Length > 64) return;
        _lastClip = txt;
        var s = Settings.Cur;
        if (Regex.IsMatch(txt, @"^\d{17,20}$")) s.DiscordClientId = txt;
        else if (Regex.IsMatch(txt, @"^[A-Za-z0-9_\-]{32}$")) s.DiscordSecret = txt;
        else return;
        Settings.Apply();
        Render();
    }

    UIElement DiscordWizard()
    {
        var s = Settings.Cur;
        bool haveId = !string.IsNullOrWhiteSpace(s.DiscordClientId), haveSecret = !string.IsNullOrWhiteSpace(s.DiscordSecret);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var top = UI.Cols(-1, 0);
        top.Children.Add(UI.T("Hubungkan Discord (sekali)", 14, null, true));
        top.Children.Add(UI.Btn(UI.T("Lewati", 11.5, UI.Dim), () => { _wizard = false; _clip.Stop(); Render(); }, UI.Card, 9, new Thickness(9, 3, 9, 3)).At(0, 1));
        sp.Children.Add(top);

        var steps = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = UI.Dim, Margin = new Thickness(0, 6, 0, 8) };
        steps.Inlines.Add(new System.Windows.Documents.Run(L.T("1. Buka portal, ")));
        steps.Inlines.Add(new System.Windows.Documents.Run("New Application") { Foreground = UI.Fg, FontWeight = FontWeights.SemiBold });
        steps.Inlines.Add(new System.Windows.Documents.Run(L.T(" → menu OAuth2 → tambah Redirect ")));
        steps.Inlines.Add(new System.Windows.Documents.Run("http://localhost") { Foreground = UI.Fg, FontWeight = FontWeights.SemiBold });
        steps.Inlines.Add(new System.Windows.Documents.Run(L.T(" → Save.  2. Salin Client ID, lalu Reset Secret → salin. ZaxLet membacanya otomatis.")));
        sp.Children.Add(steps);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        Border B(string text, Action a) { var b = UI.Btn(UI.T(text, 12, UI.Fg, true), a, UI.Card, 10, new Thickness(10, 5, 10, 5)); b.Margin = new Thickness(0, 0, 6, 0); return b; }
        row.Children.Add(B("Buka portal Discord", () => Open("https://discord.com/developers/applications")));
        row.Children.Add(B("Salin redirect", () => { try { Clipboard.SetText("http://localhost"); } catch { } }));
        sp.Children.Add(row);

        var status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        status.Children.Add(UI.T((haveId ? "✓ Client ID  " : "○ Client ID  "), 12, haveId ? UI.Good : UI.Faint));
        status.Children.Add(UI.T((haveSecret ? "✓ Secret  " : "○ Secret  "), 12, haveSecret ? UI.Good : UI.Faint));
        if (haveId && haveSecret) status.Children.Add(UI.T(DiscordRpc.I.Connected ? "· Tersambung" : "· " + DiscordRpc.I.Status, 12, UI.Dim));
        sp.Children.Add(status);
        return sp;
    }

    static void Open(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log(ex); }
    }
}
