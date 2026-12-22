using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZaxLet;

public sealed partial class UsageView : TabView
{
    public override string Key => "usage";
    public override string Glyph => "";
    public override string Label => "AI";
    public override double H => 204;

    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    readonly StackPanel _left = new(), _right = new(), _page2 = new() { Visibility = Visibility.Collapsed };
    readonly Border _sep = new() { Width = 1, Background = UI.Track, Margin = new Thickness(0, 2, 0, 2) };
    readonly Grid _main = UI.Cols(-1, 1, -1);
    bool _more;   // page 2: all workers + 5-hour usage
    bool _extraPage = false;   // set by an optional part (compiled only when present) that takes over page 2
    partial void InitExtra();
    partial void ShowExtra();
    partial void HideExtra();
    partial void RenderExtra();
    const int PageWorkers = 2;
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(60) };
    readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromSeconds(20) };
    readonly DispatcherTimer _workerT = new() { Interval = TimeSpan.FromSeconds(3) };
    bool _workerBusy;
    List<WorkerRow> _workerRows = new();
    string _ptSource;

    public UsageView()
    {
        _main.Children.Add(_left);
        _main.Children.Add(_sep.At(0, 1));
        _main.Children.Add(_right.At(0, 2));
        _left.Margin = new Thickness(0, 0, 14, 0);
        _right.Margin = new Thickness(14, 0, 0, 0);
        _page2.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_main);
        Children.Add(_page2);
        InitExtra();
        _t.Tick += (_, _) => _ = Task.Run(() => UsageService.I.RefreshAsync());
        _redraw.Tick += (_, _) => Render();
        _workerT.Tick += (_, _) => _ = RefreshWorkersAsync();
    }

    public override void OnShow()
    {
        UsageService.I.Changed -= OnChanged;
        UsageService.I.Changed += OnChanged;
        Settings.Applied -= OnSettingsApplied;
        Settings.Applied += OnSettingsApplied;
        _more = false;
        ShowExtra();
        _ptSource = null;
        _t.Start(); _redraw.Start(); _workerT.Start();
        Render();
        _ = Task.Run(() => UsageService.I.RefreshAsync());
        _ = RefreshWorkersAsync();
    }

    public override void OnHide()
    {
        UsageService.I.Changed -= OnChanged;
        Settings.Applied -= OnSettingsApplied;
        _t.Stop(); _redraw.Stop(); _workerT.Stop();
        HideExtra();
    }

    void OnChanged() => Dispatcher.BeginInvoke(Render);

    void OnSettingsApplied() => Dispatcher.BeginInvoke(() =>
    {
        Render();
        _ = Task.Run(() => UsageService.I.RefreshAsync());
        _ = RefreshWorkersAsync();
    });

    async Task RefreshWorkersAsync()
    {
        if (_workerBusy) return;
        _workerBusy = true;
        try
        {
            var now = DateTimeOffset.Now;
            var workersDir = System.IO.Path.Combine(Home, ".config", "ponytail", "workers");
            var cliTask = Task.Run(() => AiTaskScan.Workers(workersDir, now, AiTaskScan.PidAlive));
            var subTask = Task.Run(() => AiTaskScan.ClaudeSubagents(UsageService.ClaudeDir, now));
            var agyTask = UsageService.I.FetchAgyWorkersAsync();
            await Task.WhenAll(cliTask, subTask, agyTask);
            var rows = AiTaskScan.MergeWorkers(AiTaskScan.MergeWorkers(cliTask.Result, subTask.Result), agyTask.Result);
            if (!WorkersEqual(_workerRows, rows))
            {
                _workerRows = rows;
                _ = Dispatcher.BeginInvoke(Render);
            }
        }
        finally { _workerBusy = false; }
    }

    static bool WorkersEqual(List<WorkerRow> a, List<WorkerRow> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Info.Name != b[i].Info.Name
                || a[i].Info.Repo != b[i].Info.Repo
                || a[i].Info.Title != b[i].Info.Title
                || a[i].State != b[i].State
                || a[i].Info.Phase != b[i].Info.Phase
                || a[i].Info.Updated != b[i].Info.Updated)
                return false;
        }
        return true;
    }

    static (PonytailStats Today, PonytailStats Week, PonytailStats Month)? ReadPonytail(Settings s)
    {
        if (!s.ShowPonytail || !PonytailService.Available) return null;
        try { return PonytailService.Read(); }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    void SetColumns(bool twoCols)
    {
        _main.ColumnDefinitions[1].Width = new GridLength(twoCols ? 1 : 0);
        _main.ColumnDefinitions[2].Width = twoCols ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _sep.Visibility = twoCols ? Visibility.Visible : Visibility.Collapsed;
        _right.Visibility = twoCols ? Visibility.Visible : Visibility.Collapsed;
        _left.Visibility = Visibility.Visible;
        _left.Margin = twoCols ? new Thickness(0, 0, 14, 0) : new Thickness(0);
        _right.Margin = new Thickness(14, 0, 0, 0);
    }

    void AppendWorkers(StackPanel host, int max, bool addSpacer)
    {
        if (_workerRows.Count == 0 || max <= 0) return;
        var (shown, moreRunning) = AiTaskScan.PageOne(_workerRows, max);
        if (shown.Count == 0) return;
        if (addSpacer) host.Children.Add(new Border { Height = 6 });
        WorkerRows.AddWorkerRows(host, shown, max);
        if (_workerRows.Count > max)
        {
            var row = UI.Cols(-1, 0);
            row.Margin = new Thickness(0, 3, 0, 0);
            if (moreRunning > 0) row.Children.Add(UI.T("+" + moreRunning, 11, UI.Dim));
            if (!_extraPage) row.Children.Add(UI.Btn(UI.T("More", 10.5, UI.Dim), () => { _more = true; Render(); }, UI.Card, 8, new Thickness(8, 1, 8, 2)).At(0, 1));
            host.Children.Add(row);
        }
    }

    void Render()
    {
        var s = Settings.Cur;
        string slot1 = s.EffectiveSlot1, slot2 = s.EffectiveSlot2;
        var pt = ReadPonytail(s);
        bool single = slot2 == "off";
        var agyPt = single && s.ShowPonytail ? UsageService.I.AgyStats : default;
        bool hasClaudePt = pt != null;
        bool hasAgyPt = single && s.ShowPonytail && (agyPt.HasData || (slot1 == "antigravity" && AgyLog.Available));
        bool hasAnyPt = hasClaudePt || hasAgyPt;
        bool canSwitch = hasClaudePt && hasAgyPt;
        int pageMax = single ? (hasAnyPt ? 2 : 5) : ((slot1 == "antigravity" || slot2 == "antigravity") ? PageWorkers : 1);

        if (_more && !_extraPage && _workerRows.Count <= pageMax) _more = false;   // nothing left to hide
        _main.Visibility = _more ? Visibility.Collapsed : Visibility.Visible;
        _page2.Visibility = _more ? Visibility.Visible : Visibility.Collapsed;
        if (_more) { if (_extraPage) RenderExtra(); else BuildPage2(s); return; }

        if (single)
        {
            bool hasRight = hasAnyPt || _workerRows.Count > 0;
            SetColumns(hasRight);
            Fill(_left, UsageService.I.ByKey(slot1), showTable: true);
            if (hasRight)
            {
                _right.Children.Clear();
                if (hasAnyPt)
                {
                    bool showAgyPt = _ptSource == "antigravity" && hasAgyPt ? true
                        : _ptSource == "claude" && hasClaudePt ? false
                        : (slot1 == "antigravity" ? hasAgyPt : !hasClaudePt && hasAgyPt);
                    if (showAgyPt) FillAgyPonytail(_right, agyPt, canSwitch);
                    else FillPonytail(_right, pt.Value, canSwitch);
                }
                if (_workerRows.Count > 0)
                {
                    bool onlySub = _workerRows.All(r => r.Info.Group == "sub");
                    string hdrText = onlySub ? "Subagents" : "Workers";
                    if (hasAnyPt)
                    {
                        var hdr = UI.T(hdrText, 12, UI.Dim, true);
                        hdr.Margin = new Thickness(0, 8, 0, 0);
                        _right.Children.Add(hdr);
                    }
                    else
                    {
                        _right.Children.Add(UI.T(hdrText, 15, null, true));
                    }
                    AppendWorkers(_right, pageMax, addSpacer: !hasAnyPt);
                }
            }
            return;
        }

        SetColumns(true);
        bool hasAgy = slot1 == "antigravity" || slot2 == "antigravity";
        bool claudeWithAgy = (slot1 == "claude" || slot2 == "claude") && hasAgy;

        void RenderSlot(StackPanel host, string key, bool isRight)
        {
            var u = UsageService.I.ByKey(key);
            if (key == "claude")
            {
                Fill(host, u, showTable: true, agyPair: claudeWithAgy ? UsageService.I.Agy : null, ponytail: pt);
                if (!hasAgy && isRight) AppendWorkers(host, 1, addSpacer: true);
            }
            else if (key == "antigravity")
            {
                bool showAgyTable = !claudeWithAgy && (_workerRows.Count == 0 || (u.Windows?.Count ?? 0) <= 2);
                Fill(host, u, showTable: showAgyTable, forceTight: showAgyTable && _workerRows.Count > 0);
                AppendWorkers(host, PageWorkers, addSpacer: true);
            }
            else
            {
                Fill(host, u, showTable: true, forceTight: !hasAgy && isRight && _workerRows.Count > 0);
                if (!hasAgy && isRight) AppendWorkers(host, 1, addSpacer: true);
            }
        }

        RenderSlot(_left, slot1, false);
        RenderSlot(_right, slot2, true);
    }

    /// <summary>Page 2: 5-hour usage of AIs shown on page 1 (side by side) followed by all workers.</summary>
    void BuildPage2(Settings s)
    {
        _page2.Children.Clear();
        var top = UI.Cols(-1, 14, -1, 8, 0);
        int col = 0;
        if (FiveHour(top, UsageService.I.ByKey(s.EffectiveSlot1), col)) col += 2;
        if (s.EffectiveSlot2 != "off") FiveHour(top, UsageService.I.ByKey(s.EffectiveSlot2), col);
        top.Children.Add(UI.Btn(UI.T("Kembali", 11.5, UI.Dim), () => { _more = false; Render(); }, UI.Card, 9, new Thickness(9, 3, 9, 3)).At(0, 4));
        _page2.Children.Add(top);

        var list = new StackPanel();
        WorkerRows.AddWorkerDetail(list, _workerRows);
        _page2.Children.Add(UI.Scroll(list, new Thickness(0, 6, 0, 0), 120));
    }

    static bool FiveHour(Grid host, ProviderUsage u, int col)
    {
        var w = u.Windows?.FirstOrDefault(x => x != null && !string.IsNullOrEmpty(x.Label) && (x.Label == "5-hour" || x.Label.EndsWith("5h")) && !(u.Error != null && x.Reset != null && x.Reset < DateTimeOffset.Now));
        if (w == null) return false;
        var cell = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t = new TextBlock { Foreground = UI.Fg, TextTrimming = TextTrimming.CharacterEllipsis };
        t.Inlines.Add(new Run(u.Name + "  5h  ") { FontSize = 11, Foreground = UI.Dim });
        t.Inlines.Add(new Run($"{Math.Round(w.Pct)}%") { FontSize = 13, FontWeight = FontWeights.SemiBold });
        if (w.Reset != null) t.Inlines.Add(new Run("  " + UI.Span(w.Reset.Value - DateTimeOffset.Now)) { FontSize = 10.5, Foreground = UI.Faint });
        cell.Children.Add(t);
        var bar = new Bar(4) { Margin = new Thickness(0, 2, 0, 0) };
        cell.Children.Add(bar);
        bar.Set(w.Pct / 100, w.Pct >= Settings.Cur.CritAt ? UI.Bad : w.Pct >= Settings.Cur.WarnAt ? UI.Warn : UI.Fg);
        host.Children.Add(cell.At(0, col));
        return true;
    }

    FrameworkElement PonytailBadge(string badgeText, bool canSwitch, string nextSource)
    {
        if (canSwitch)
        {
            var btn = UI.Btn(UI.T(badgeText + " ⇄", 10.5, UI.Dim), () => { _ptSource = nextSource; Render(); }, UI.Card, 5, new Thickness(6, 0, 6, 1));
            btn.Margin = new Thickness(8, 1, 0, 0);
            btn.ToolTip = L.T("Klik untuk ganti sumber Ponytail");
            return btn;
        }
        return new Border
        {
            BorderBrush = UI.Faint, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
            Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(8, 1, 0, 0), Child = UI.T(badgeText, 10.5, UI.Dim)
        };
    }

    void FillPonytailHeader(StackPanel host, string badgeText, bool canSwitch, string nextSource, Brush tokBrush, string col3Label)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(UI.T("Ponytail", 15, null, true));
        head.Children.Add(PonytailBadge(badgeText, canSwitch, nextSource));
        host.Children.Add(head);

        var h = UI.Cols(LabW, -1, 0, 0);
        h.Margin = new Thickness(0, 6, 0, 1);
        h.Children.Add(new TextBlock { Text = L.T("Sesi"), FontSize = 10.5, Foreground = UI.Faint }.At(0, 1));
        h.Children.Add(new TextBlock { Text = L.T("Token"), FontSize = 10.5, Foreground = tokBrush, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 10, 0) }.At(0, 2));
        if (!string.IsNullOrEmpty(col3Label))
            h.Children.Add(new TextBlock { Text = L.T(col3Label), FontSize = 10.5, Foreground = UI.Faint, TextAlignment = TextAlignment.Right }.At(0, 3));
        host.Children.Add(h);
    }

    static Grid PonytailRow(string label, int sessions, long tokens, Brush tokBrush, string col3Text)
    {
        var g = UI.Cols(LabW, -1, 0, 0);
        g.Margin = new Thickness(0, 1, 0, 0);
        g.Children.Add(UI.T(label, 12, UI.Dim));
        g.Children.Add(new TextBlock { Text = sessions > 0 ? $"{sessions} {L.T("sesi")}" : "—", FontSize = 12, Foreground = UI.Dim }.At(0, 1));
        g.Children.Add(new TextBlock { Text = sessions > 0 ? UI.Tok(tokens) : "—", FontSize = 12, Foreground = tokBrush, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 10, 0) }.At(0, 2));
        if (col3Text != null)
            g.Children.Add(new TextBlock { Text = col3Text, FontSize = 12, Foreground = UI.Fg, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.None }.At(0, 3));
        return g;
    }

    void FillPonytail(StackPanel host, (PonytailStats Today, PonytailStats Week, PonytailStats Month) pt, bool canSwitch)
    {
        FillPonytailHeader(host, "Claude Code", canSwitch, "antigravity", UI.Accent, null);
        string Cost(PonytailStats p) => !Settings.Cur.ShowCost ? null : p.Sessions > 0 ? "~$" + p.Cost.ToString("0.00", CultureInfo.InvariantCulture) : "—";
        host.Children.Add(PonytailRow("Today", pt.Today.Sessions, pt.Today.Tokens, UI.Accent, Cost(pt.Today)));
        host.Children.Add(PonytailRow("Week", pt.Week.Sessions, pt.Week.Tokens, UI.Accent, Cost(pt.Week)));
        host.Children.Add(PonytailRow("Month", pt.Month.Sessions, pt.Month.Tokens, UI.Accent, Cost(pt.Month)));
    }

    void FillAgyPonytail(StackPanel host, AgySummary agy, bool canSwitch)
    {
        FillPonytailHeader(host, "Antigravity", canSwitch, "claude", AgyBrush, "Step");
        string Steps(AgyPeriodStats p) => p.Sessions > 0 ? p.Steps.ToString(CultureInfo.InvariantCulture) : "—";
        host.Children.Add(PonytailRow("Today", agy.Today.Sessions, agy.Today.Tokens, AgyBrush, Steps(agy.Today)));
        host.Children.Add(PonytailRow("Week", agy.Week.Sessions, agy.Week.Tokens, AgyBrush, Steps(agy.Week)));
        host.Children.Add(PonytailRow("Month", agy.Month.Sessions, agy.Month.Tokens, AgyBrush, Steps(agy.Month)));
    }

    static void Fill(
        StackPanel host,
        ProviderUsage u,
        bool showTable,
        Func<string, QuotaWindow, BurnProjection> burnFn = null,
        ProviderUsage agyPair = null,
        (PonytailStats Today, PonytailStats Week, PonytailStats Month)? ponytail = null,
        bool forceTight = false)
    {
        host.Children.Clear();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var logo = u.Name == "Claude" ? Icons.ClaudeLogo(20) : u.Name == "Antigravity" ? Icons.AntigravityLogo(20) : Icons.CodexLogo(20);
        ((FrameworkElement)logo).Margin = new Thickness(0, 0, 8, 0);
        ((FrameworkElement)logo).VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(logo);
        head.Children.Add(UI.T(u.Name, 15, null, true));
        if (!string.IsNullOrEmpty(u.Plan))
            head.Children.Add(new Border
            {
                BorderBrush = UI.Faint, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(8, 1, 0, 0), Child = UI.T(u.Plan, 10.5, UI.Dim)
            });
        host.Children.Add(head);

        var wins = u.Windows ?? new List<QuotaWindow>();
        if (wins.Count == 0)
            host.Children.Add(new TextBlock { Text = u.Error ?? L.T("memuat…"), Foreground = UI.Dim, FontSize = 12, Margin = new Thickness(0, 12, 0, 8), TextWrapping = TextWrapping.Wrap });
        bool tight = forceTight || wins.Count > (u.Name == "Antigravity" ? 2 : 3);   // Antigravity / stacked columns get compact rows sooner
        // Antigravity rows look like Claude's; within each model group the 5h window comes before weekly
        var rows = u.Name == "Antigravity"
            ? wins.Where(w => w != null && !string.IsNullOrEmpty(w.Label)).GroupBy(w => w.Label.Split(" · ")[0]).SelectMany(g => g.OrderBy(w => w.Label.EndsWith("5h") ? 0 : 1)).ToList()
            : wins;
        bool multiGrp = u.Name == "Antigravity" && rows.Select(x => x.Label.Split(" · ")[0]).Distinct().Count() > 1;
        foreach (var w in rows)
        {
            if (w == null || (u.Error != null && w.Reset != null && w.Reset < DateTimeOffset.Now)) continue; // old window already passed
            var row = UI.Cols(0, -1);
            row.Margin = new Thickness(0, tight ? 1 : 5, 0, 0);
            var pct = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = UI.Fg };
            // Antigravity: same wording as Claude ("5-hour" / "Weekly"); the model group name is only kept when there is more than one group
            var label = u.Name != "Antigravity" ? w.Label
                : (multiGrp ? w.Label.Split(" · ")[0] + " · " : "") + (w.Label.EndsWith("5h") ? "5-hour" : "Weekly");
            pct.Inlines.Add(new Run(label + "  ") { FontSize = 11.5, Foreground = UI.Dim });
            pct.Inlines.Add(new Run($"{Math.Round(w.Pct)}%") { FontSize = tight ? 13 : 18, FontWeight = FontWeights.SemiBold });
            row.Children.Add(pct);
            var burn = (burnFn ?? UsageService.I.Burn)(u.Name, w);
            if (w.Reset != null || burn.HasData)
            {
                var right = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(8, 0, 0, 0),
                    FontSize = 11.5
                };
                var resetText = w.Reset != null ? "in " + UI.Span(w.Reset.Value - DateTimeOffset.Now) : "";
                var burnText = burn.HasData ? BurnRate.Format(burn) : "";
                bool showReset = resetText != "" && !(multiGrp && burn.HasData && burn.WillExhaust);   // a long group label leaves room for one of the two
                if (showReset) right.Inlines.Add(new Run(resetText) { Foreground = UI.Dim });
                if (burnText != "")
                {
                    if (showReset) right.Inlines.Add(new Run(" · ") { Foreground = UI.Faint });
                    right.Inlines.Add(new Run(burnText) { Foreground = burn.WillExhaust ? UI.Bad : UI.Dim });
                }
                right.ToolTip = string.Join(" · ", new[] { resetText, burnText }.Where(s => s != ""));
                row.Children.Add(right.At(0, 1));
            }
            host.Children.Add(row);
            var bar = new Bar(4) { Margin = new Thickness(0, 2, 0, 2) };
            host.Children.Add(bar);
            bar.Set(w.Pct / 100, w.Pct >= Settings.Cur.CritAt ? UI.Bad : w.Pct >= Settings.Cur.WarnAt ? UI.Warn : UI.Fg);
        }
        if (wins.Count > 0 && u.Error != null)
            host.Children.Add(UI.T(u.Error, 10.5, UI.Warn));

        // Claude without real-time source: single button opens login (browser opens automatically, just sign in)
        if (u.Name == "Claude" && u.Source != "api")
        {
            var us = UsageService.I;
            var ask = UI.Btn(UI.T("Real-time: masuk Claude", 11, UI.Fg, true), () => _ = us.LoginClaudeAsync(), UI.AccentBg, 9, new Thickness(9, 3, 9, 3));
            ask.HorizontalAlignment = HorizontalAlignment.Left; ask.Margin = new Thickness(0, 6, 0, 0);
            host.Children.Add(ask);
            var hint = UI.T(string.IsNullOrEmpty(us.LoginStatus) ? "Browser terbuka otomatis; cukup masuk dengan akun Claude-mu." : us.LoginStatus, 10, UI.Faint);
            hint.TextWrapping = TextWrapping.Wrap; hint.Margin = new Thickness(0, 3, 0, 0);
            host.Children.Add(hint);
        }

        if (!showTable) return;
        bool hasCost = u.Name != "Antigravity";
        bool hasAgy = u.Name == "Claude" && agyPair != null;
        string col4Header = u.Name == "Claude" ? (ponytail != null ? "Code" : hasAgy ? "Claude" : null) : null;
        host.Children.Add(Head(col4Header, hasAgy));
        host.Children.Add(Line("Today", u.TodayTok, u.TodayCost, col4Header != null ? (ponytail?.Today is { } ptT ? (ptT.Sessions == 0 ? "—" : UI.Tok(ptT.Tokens)) : UI.Tok(u.TodayTok)) : null, hasAgy ? agyPair.TodayTok : null, hasCost));
        host.Children.Add(Line("Week", u.WeekTok, u.WeekCost, col4Header != null ? (ponytail?.Week is { } ptW ? (ptW.Sessions == 0 ? "—" : UI.Tok(ptW.Tokens)) : UI.Tok(u.WeekTok)) : null, hasAgy ? agyPair.WeekTok : null, hasCost));
        host.Children.Add(Line("Month", u.MonthTok, u.MonthCost, col4Header != null ? (ponytail?.Month is { } ptM ? (ptM.Sessions == 0 ? "—" : UI.Tok(ptM.Tokens)) : UI.Tok(u.MonthTok)) : null, hasAgy ? agyPair.MonthTok : null, hasCost));
    }

    /// <summary>For <c>--ui-test</c>: populate AI tab with large sample data without reading logs or network.</summary>
    internal static UsageView Preview(ProviderUsage claude, ProviderUsage agy, Func<string, QuotaWindow, BurnProjection> burn)
    {
        var v = new UsageView();
        v.SetColumns(true);
        Fill(v._left, claude, showTable: true, burn, agy);
        Fill(v._right, agy, showTable: false, burn);
        return v;
    }

    /// <summary>For <c>--ui-test</c>: single-provider layout (quota on the left, session statistics and workers on the right) with sample data.</summary>
    internal static UsageView PreviewSingle(ProviderUsage claude, (PonytailStats Today, PonytailStats Week, PonytailStats Month) pt, List<WorkerRow> workers)
    {
        var v = new UsageView { _workerRows = workers };
        v.SetColumns(true);
        Fill(v._left, claude, showTable: true);
        v.FillPonytail(v._right, pt, canSwitch: false);
        var hdr = UI.T("Workers", 12, UI.Dim, true);
        hdr.Margin = new Thickness(0, 8, 0, 0);
        v._right.Children.Add(hdr);
        v.AppendWorkers(v._right, 2, addSpacer: false);
        return v;
    }

    static readonly Brush AgyBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0xB4, 0xF8));
    const double LabW = 42, CodeW = 56, AgyW = 52;   // usage table column widths; token and cost columns auto-size to content so numbers are never clipped

    static Grid Head(string col4, bool agy)
    {
        var g = UI.Cols(LabW, 0, 0, -1, col4 != null ? CodeW : 0, agy ? AgyW : 0);
        g.Margin = new Thickness(0, 7, 0, 1);
        g.Children.Add(new TextBlock { Text = L.T("Total"), FontSize = 10.5, Foreground = UI.Faint }.At(0, 1));
        if (col4 != null) g.Children.Add(new TextBlock { Text = col4, FontSize = 10.5, Foreground = UI.Accent, Width = CodeW, TextAlignment = TextAlignment.Right }.At(0, 4));
        if (agy) g.Children.Add(new TextBlock { Text = "Agy", FontSize = 10.5, Foreground = AgyBrush, Width = AgyW, TextAlignment = TextAlignment.Right }.At(0, 5));
        return g;
    }

    /// <param name="baseTok">Provider's own tokens; Total column = baseTok + Agy (when paired)</param>
    static Grid Line(string label, long baseTok, double cost, string col4Text, long? agy, bool showCost)
    {
        long tok = baseTok + (agy ?? 0);
        var g = UI.Cols(LabW, 0, 0, -1, col4Text != null ? CodeW : 0, agy != null ? AgyW : 0);   // label | total tokens | cost (Auto: never clipped) | spacer | Code/Claude | Agy
        g.Margin = new Thickness(0, 1, 0, 0);
        g.Children.Add(UI.T(label, 12, UI.Dim));
        var tk = UI.T(UI.Tok(tok), 12, UI.Dim);
        tk.TextTrimming = TextTrimming.None; tk.Margin = new Thickness(0, 0, 10, 0);
        g.Children.Add(tk.At(0, 1));
        if (showCost && Settings.Cur.ShowCost) g.Children.Add(new TextBlock { Text = "~$" + cost.ToString("0.00", CultureInfo.InvariantCulture), FontSize = 12, Foreground = UI.Fg, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.None }.At(0, 2));
        if (col4Text != null) g.Children.Add(new TextBlock { Text = col4Text, FontSize = 12, Foreground = UI.Accent, Width = CodeW, TextAlignment = TextAlignment.Right }.At(0, 4));
        if (agy != null) g.Children.Add(new TextBlock { Text = UI.Tok(agy.Value), FontSize = 12, Foreground = AgyBrush, Width = AgyW, TextAlignment = TextAlignment.Right }.At(0, 5));
        return g;
    }
}
