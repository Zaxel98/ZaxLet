using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZaxLet;

public sealed class PrayerView : TabView
{
    public override string Key => "prayer";
    public override string Glyph => "";
    public override string Label => "Langit";
    public override bool CenterV => false;
    public override double H => 228;

    readonly Grid _root = new();
    TextBlock _next, _left;
    readonly List<(Border Box, TextBlock Time)> _tileRows = new();
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(1) };

    PrayerCalc.Times _times;
    DateTime _day;
    bool _locOpen, _searching;
    string _cityQuery = "", _searchMsg = "";
    List<CityHit> _cityHits = new();

    public PrayerView()
    {
        Children.Add(_root);
        _t.Tick += (_, _) => Tick();
    }

    public override void OnShow()
    {
        _times = null;
        _locOpen = false;
        WeatherService.I.Changed += OnExternalChanged;
        LocationService.Changed += OnExternalChanged;
        Settings.Applied += OnExternalChanged;
        Rebuild();
        _t.Start();
        Tick();
    }

    public override void OnHide()
    {
        _t.Stop();
        WeatherService.I.Changed -= OnExternalChanged;
        LocationService.Changed -= OnExternalChanged;
        Settings.Applied -= OnExternalChanged;
    }

    void OnExternalChanged() => Dispatcher.BeginInvoke(() =>
    {
        _times = null;
        Rebuild();
        Tick();
    });

    void Ensure()
    {
        if (_times != null && _day == DateTime.Today) return;
        _day = DateTime.Today;
        _times = PrayerAlerts.For(_day);
    }

    (string Name, DateTime At) Next(out int idx)
    {
        var now = DateTime.Now;
        var all = _times.All;
        for (idx = 0; idx < all.Length; idx++) if (all[idx].At > now) return all[idx];
        idx = 0;
        var t = PrayerAlerts.For(_day.AddDays(1));
        return t.All[0];
    }

    void Rebuild()
    {
        Ensure();
        _root.Children.Clear();
        _root.ColumnDefinitions.Clear();
        _tileRows.Clear();

        if (_locOpen)
        {
            _root.Children.Add(BuildLocationPicker());
            return;
        }

        if (Settings.Cur.WorshipMode == "sholat")
        {
            var cols = UI.Cols(-1, 1, -1);
            var left = BuildPrayerHalf();
            left.Margin = new Thickness(0, 0, 12, 0);
            var div = new Border { Width = 1, Background = UI.Track, Margin = new Thickness(0, 4, 0, 4) };
            var right = BuildWeatherHalf(compact: true);
            right.Margin = new Thickness(12, 0, 0, 0);
            cols.Children.Add(left.At(0, 0));
            cols.Children.Add(div.At(0, 1));
            cols.Children.Add(right.At(0, 2));
            _root.Children.Add(cols);
        }
        else
        {
            _root.Children.Add(BuildWeatherHalf(compact: false));
        }
    }

    FrameworkElement BuildPrayerHalf()
    {
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _next = UI.T("", 15.5, null, true);
        _left = UI.T("", 12, UI.Accent, true);
        var head = UI.Cols(-1, 0);
        head.Margin = new Thickness(2, 0, 2, 4);
        head.Children.Add(_next);
        head.Children.Add(_left.At(0, 1));
        sp.Children.Add(head);

        foreach (var (name, at) in _times.All)
        {
            bool night = name is "Maghrib" or "Isya";
            var row = UI.Cols(22, -1, 0);
            row.Children.Add(UI.Icon(night ? "" : "", 12.5, name == "Subuh" ? UI.Faint : night ? UI.B("#FF93A4F5") : UI.Warn));
            row.Children.Add(UI.T(name, 12.5, UI.Fg).At(0, 1));
            var tm = new TextBlock { Text = at.ToString("HH.mm"), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UI.Fg, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(tm.At(0, 2));
            var b = new Border
            {
                Margin = new Thickness(0, 2.5, 0, 0),
                Padding = new Thickness(9, 4.5, 9, 4.5),
                CornerRadius = new CornerRadius(9),
                Background = UI.Card,
                Child = row
            };
            _tileRows.Add((b, tm));
            sp.Children.Add(b);
        }
        return sp;
    }

    FrameworkElement BuildWeatherHalf(bool compact)
    {
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var locInner = new StackPanel { Orientation = Orientation.Horizontal };
        locInner.Children.Add(UI.Icon("", 11.5, UI.Accent));
        var cityTxt = UI.T(string.IsNullOrWhiteSpace(Settings.Cur.City) ? "Lokasi" : Settings.Cur.City, 12, UI.Fg, true);
        cityTxt.Margin = new Thickness(6, 0, 6, 0);
        cityTxt.MaxWidth = compact ? 190 : 380;
        locInner.Children.Add(cityTxt);
        locInner.Children.Add(UI.Icon("", 9.5, UI.Dim));
        var locBtn = UI.Btn(locInner, () => { _locOpen = true; Rebuild(); }, UI.Card, 9, new Thickness(9, 4, 9, 4));
        locBtn.HorizontalAlignment = HorizontalAlignment.Left;
        locBtn.ToolTip = L.T("Ubah lokasi");
        sp.Children.Add(locBtn);

        if (!compact && Settings.Cur.WorshipMode == "other")
        {
            var nextCustom = NextCustomWorship();
            if (!string.IsNullOrEmpty(nextCustom))
            {
                var cw = UI.T(nextCustom, 12, UI.Dim);
                cw.Margin = new Thickness(2, 8, 0, 0);
                sp.Children.Add(cw);
            }
        }

        var wx = BuildWeatherBody(compact);
        wx.Margin = new Thickness(0, 10, 0, 0);
        sp.Children.Add(wx);
        return sp;
    }

    static string NextCustomWorship()
    {
        var items = Worship.Parse(Settings.Cur.WorshipText);
        if (items.Count == 0) return "";
        var now = DateTime.Now;
        var best = items
            .Select(it =>
            {
                int delta = ((int)it.Day - (int)now.DayOfWeek + 7) % 7;
                var dt = now.Date.AddDays(delta).Add(it.At);
                if (dt <= now) dt = dt.AddDays(7);
                return (dt, it.Label);
            })
            .OrderBy(x => x.dt)
            .First();
        return $"{(string.IsNullOrWhiteSpace(best.Label) ? L.T("Ibadah") : best.Label)} · {best.dt:ddd HH.mm}";
    }

    FrameworkElement BuildWeatherBody(bool compact)
    {
        var s = Settings.Cur;
        var ws = WeatherService.I;
        if (!s.WeatherOn)
        {
            var off = new StackPanel();
            var info = UI.T("Cuaca dimatikan. Koordinat lokasi dikirim ke open-meteo.com.", 11.5, UI.Dim);
            info.TextWrapping = TextWrapping.Wrap;
            off.Children.Add(info);
            var onBtn = UI.Btn(UI.T("Nyalakan cuaca", 12, UI.Fg, true), () => { s.WeatherOn = true; Settings.Apply(); Rebuild(); }, UI.AccentBg, 9, new Thickness(11, 5, 11, 5));
            onBtn.HorizontalAlignment = HorizontalAlignment.Left;
            onBtn.Margin = new Thickness(0, 8, 0, 0);
            off.Children.Add(onBtn);
            return off;
        }

        if (ws.Loading && ws.Current == null)
            return UI.T("Memuat cuaca...", 12, UI.Dim);

        if (ws.Current == null && !string.IsNullOrEmpty(ws.LastError))
        {
            var errBox = new StackPanel();
            var err = UI.T(ws.LastError, 12, UI.Warn);
            err.TextWrapping = TextWrapping.Wrap;
            errBox.Children.Add(err);
            var retry = UI.Btn(UI.T("Coba lagi", 11.5, UI.Fg, true), () => _ = ws.RefreshNowAsync(), UI.Card, 9, new Thickness(10, 4, 10, 4));
            retry.HorizontalAlignment = HorizontalAlignment.Left;
            retry.Margin = new Thickness(0, 8, 0, 0);
            errBox.Children.Add(retry);
            return errBox;
        }

        if (ws.Current == null)
        {
            var empty = new StackPanel();
            empty.Children.Add(UI.T("Belum ada data cuaca.", 12, UI.Dim));
            var load = UI.Btn(UI.T("Muat", 11.5, UI.Fg, true), () => _ = ws.RefreshNowAsync(), UI.Card, 9, new Thickness(10, 4, 10, 4));
            load.HorizontalAlignment = HorizontalAlignment.Left;
            load.Margin = new Thickness(0, 8, 0, 0);
            empty.Children.Add(load);
            return empty;
        }

        var n = ws.Current;
        var box = new StackPanel();
        var hero = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        hero.Children.Add(UI.Icon(WeatherParse.Icon(n.Code), compact ? 22 : 26, UI.Accent));
        var temp = UI.T($"{n.Temp:0}°C", compact ? 24 : 28, UI.Fg, true);
        temp.Margin = new Thickness(8, 0, 8, 0);
        hero.Children.Add(temp);
        var desc = UI.T(WeatherParse.Describe(n.Code), 13, UI.Dim);
        hero.Children.Add(desc);
        if (ws.IsStale || !string.IsNullOrEmpty(ws.LastError))
        {
            var stale = new Border
            {
                Background = UI.CardOn, CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(8, 0, 0, 0),
                Child = UI.T("Data lama", 10.5, UI.Warn)
            };
            hero.Children.Add(stale);
        }
        box.Children.Add(hero);

        var line1Parts = new List<string>();
        if (!double.IsNaN(n.FeelsLike)) line1Parts.Add(L.F("Terasa {0}°C", Math.Round(n.FeelsLike)));
        line1Parts.Add(L.F("Hujan {0}%", n.RainNext2h));
        var l1 = UI.T(string.Join(" · ", line1Parts), 12, UI.Dim);
        l1.Margin = new Thickness(0, 6, 0, 0);
        box.Children.Add(l1);

        var line2Parts = new List<string>();
        if (!double.IsNaN(n.WindKmh)) line2Parts.Add(L.F("Angin {0} km/j", Math.Round(n.WindKmh)));
        if (n.Humidity >= 0) line2Parts.Add(L.F("Kelembapan {0}%", n.Humidity));
        if (line2Parts.Count > 0)
        {
            var l2 = UI.T(string.Join(" · ", line2Parts), 12, UI.Dim);
            l2.Margin = new Thickness(0, 3, 0, 0);
            box.Children.Add(l2);
        }

        var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        if (ws.UpdatedAt != DateTime.MinValue)
        {
            var upd = UI.T(L.F("Diperbarui {0}", ws.UpdatedAt.ToString("HH.mm", CultureInfo.InvariantCulture)), 10.5, UI.Faint);
            upd.Margin = new Thickness(0, 0, 8, 0);
            foot.Children.Add(upd);
        }
        var refBtn = UI.IconBtn("", () => _ = ws.RefreshNowAsync(), 11.5, UI.Card);
        refBtn.Padding = new Thickness(6, 3, 6, 3);
        refBtn.ToolTip = L.T("Perbarui cuaca");
        foot.Children.Add(refBtn);
        box.Children.Add(foot);
        return box;
    }

    UIElement BuildLocationPicker()
    {
        var root = UI.Rows(0, 0, 0, -1);
        var head = UI.Cols(-1, 0);
        head.Children.Add(UI.T("Lokasi", 14, UI.Fg, true));
        head.Children.Add(UI.Btn(UI.T("Kembali", 11.5, UI.Dim), () => { _locOpen = false; Rebuild(); Tick(); }, UI.Card, 8, new Thickness(9, 3, 9, 3)).At(0, 1));
        root.Children.Add(head);

        var devRow = UI.Cols(0, -1);
        devRow.Margin = new Thickness(0, 8, 0, 6);
        var devBtn = UI.Btn(UI.T("Deteksi dari perangkat", 11.5, UI.Fg, true), () =>
        {
            Settings.Cur.LocMode = "device";
            Settings.Apply();
            _ = LocationService.RefreshAsync(true).ContinueWith(_ => Dispatcher.BeginInvoke(() => { _locOpen = false; Rebuild(); Tick(); }));
        }, UI.CardOn, 8, new Thickness(10, 4, 10, 4));
        devRow.Children.Add(devBtn);
        var cur = UI.T(string.IsNullOrEmpty(LocationService.Status) ? Settings.Cur.City : LocationService.Status, 11.5, UI.Dim);
        cur.Margin = new Thickness(10, 0, 0, 0);
        devRow.Children.Add(cur.At(0, 1));
        root.Children.Add(devRow.At(1));

        var searchRow = UI.Cols(-1, 0);
        searchRow.Margin = new Thickness(0, 0, 0, 6);
        var box = new TextBox
        {
            FontSize = 12, Padding = new Thickness(8, 4, 8, 4), Text = _cityQuery,
            Background = UI.Card, Foreground = UI.Fg, CaretBrush = UI.Fg, BorderThickness = new Thickness(0)
        };
        box.TextChanged += (_, _) => _cityQuery = box.Text;
        void RunSearch()
        {
            var q = _cityQuery.Trim();
            if (!SettingsInputGuard.ShouldTriggerSearch(true, q) || _searching) return;
            _searching = true;
            _searchMsg = L.T("Mencari...");
            _cityHits.Clear();
            Rebuild();
            _ = LocationService.SearchCitiesAsync(q, 6).ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                _searching = false;
                if (t.IsFaulted || t.IsCanceled)
                {
                    _cityHits.Clear();
                    _searchMsg = L.T("Gagal mencari kota");
                }
                else
                {
                    _cityHits = t.Result;
                    _searchMsg = _cityHits.Count == 0 ? L.F("Kota \"{0}\" tidak ditemukan", q) : "";
                }
                Rebuild();
            }));
        }
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) RunSearch(); };
        searchRow.Children.Add(box);
        var cariBtn = UI.Btn(UI.T("Cari", 11.5, UI.Fg, true), RunSearch, UI.AccentBg, 8, new Thickness(12, 4, 12, 4));
        cariBtn.Margin = new Thickness(6, 0, 0, 0);
        searchRow.Children.Add(cariBtn.At(0, 1));
        root.Children.Add(searchRow.At(2));

        var resPanel = new StackPanel();
        if (!string.IsNullOrEmpty(_searchMsg))
            resPanel.Children.Add(UI.T(_searchMsg, 11.5, UI.Dim));
        foreach (var hit in _cityHits)
        {
            var h = hit;
            var item = UI.Btn(UI.T(h.Display, 12, UI.Fg), () =>
            {
                LocationService.ApplyManual(h);
                _locOpen = false;
                _cityHits.Clear();
                Rebuild();
                Tick();
            }, UI.Card, 8, new Thickness(9, 4, 9, 4));
            item.HorizontalAlignment = HorizontalAlignment.Stretch;
            item.Margin = new Thickness(0, 0, 0, 4);
            resPanel.Children.Add(item);
        }
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = resPanel }.At(3));
        return root;
    }

    void Tick()
    {
        Ensure();
        if (_locOpen || Settings.Cur.WorshipMode != "sholat" || _tileRows.Count == 0 || _next == null || _left == null) return;
        var (name, at) = Next(out int idx);
        _next.Text = $"{L.T(name)} {at:HH.mm}";
        var d = at - DateTime.Now;
        _left.Text = d.TotalHours >= 1 ? L.F("{0}j {1}m lagi", (int)d.TotalHours, d.Minutes) : L.F("{0}m {1}d lagi", Math.Max(0, d.Minutes), Math.Max(0, d.Seconds));
        for (int i = 0; i < _tileRows.Count; i++)
        {
            bool on = i == idx && at.Date == DateTime.Today;
            _tileRows[i].Box.Background = on ? UI.AccentBg : UI.Card;
            _tileRows[i].Time.Foreground = on ? UI.Accent : UI.Fg;
        }
    }
}
