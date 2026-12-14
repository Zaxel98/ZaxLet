using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{
    enum HistSort { App, CpuTime, PeakMem, DiskRead, DiskWrite }
    enum HistMetric { Cpu, Mem, Disk, Net, Gpu }

    readonly record struct TimelineSample(DateTime Time, double CpuPct, double MemPct, double DiskBps, double NetKb, double GpuPct);

    sealed class AppHistEntry
    {
        public string Name;
        public double CpuSeconds;
        public long PeakMemBytes;
        public long DiskReadBytes;
        public long DiskWriteBytes;
    }

    readonly Dictionary<string, AppHistEntry> _appHist = new(StringComparer.OrdinalIgnoreCase);
    readonly List<TimelineSample> _timeline = new();
    DateTime _histSince = DateTime.Now;
    long _lastHistStamp;

    readonly ObservableCollection<HistRowVm> _histVms = new();
    readonly ListBox _histList = TaskManagerControls.MakeVirtListBox(SelectionMode.Single);
    readonly TextBlock _histEmptyTxt = UI.T("Belum ada data riwayat.", 12, UI.Dim);
    readonly TextBlock _histSinceTxt = UI.T("", 12, UI.Dim);
    readonly TextBlock _histChartValTxt = UI.T("", 13, UI.Fg, true);
    readonly TimelineChartControl _histChart = new();
    readonly Dictionary<HistMetric, Border> _histMetricChips = new();
    readonly Dictionary<HistSort, TextBlock> _histHdrs = new();
    HistMetric _histMetric = HistMetric.Cpu;
    HistSort _histSort = HistSort.CpuTime;
    bool _histSortAsc;

    Grid BuildRiwayatPane()
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Top card: 5-minute timeline chart with metric segmented control
        var metricSeg = MakeSegmentedFilter(_histMetricChips, new[]
        {
            (HistMetric.Cpu, "CPU"),
            (HistMetric.Mem, "Memori"),
            (HistMetric.Disk, "Disk"),
            (HistMetric.Net, "Jaringan"),
            (HistMetric.Gpu, "GPU"),
        }, _histMetric, m =>
        {
            _histMetric = m;
            UpdateChipStyles(_histMetricChips, _histMetric);
            UpdateTimelineChart();
        });

        var chartHeader = BuildPageHeader(_histChartValTxt, metricSeg);
        var chartBox = new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 4),
            Height = 152,
            Child = _histChart,
        };
        var chartStack = new StackPanel();
        chartStack.Children.Add(chartHeader);
        chartStack.Children.Add(chartBox);

        var chartCard = new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(8),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 6, 6, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = chartStack,
        };
        Grid.SetRow(chartCard, 0);
        g.Children.Add(chartCard);

        var cardGrid = new Grid();
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var resetBtn = MakePageActionBtn("Reset", ResetAppHistory);
        _histSinceTxt.Text = L.F("Sejak {0:HH:mm}", _histSince);
        var topRow = BuildPageHeader(_histSinceTxt, resetBtn);
        Grid.SetRow(topRow, 0);
        cardGrid.Children.Add(topRow);

        var hdr = BuildRiwayatHeader();
        Grid.SetRow(hdr, 1);
        cardGrid.Children.Add(hdr);

        _histList.ItemsSource = _histVms;
        _histList.ItemTemplate = BuildRiwayatRowTemplate();

        var listHost = new Grid();
        listHost.Children.Add(_histList);
        _histEmptyTxt.HorizontalAlignment = HorizontalAlignment.Center;
        _histEmptyTxt.VerticalAlignment = VerticalAlignment.Center;
        listHost.Children.Add(_histEmptyTxt);
        Grid.SetRow(listHost, 2);
        cardGrid.Children.Add(listHost);

        var tableCard = new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(8),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 6, 6, 4),
            Child = cardGrid,
        };
        Grid.SetRow(tableCard, 1);
        g.Children.Add(tableCard);
        return g;
    }

    UIElement BuildRiwayatHeader()
    {
        var g = new Grid { Margin = new Thickness(8, 2, 12, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });

        AddHistSortHdr(g, "Aplikasi", HistSort.App, 0, HorizontalAlignment.Left);
        AddHistSortHdr(g, "Waktu CPU", HistSort.CpuTime, 1, HorizontalAlignment.Right);
        AddHistSortHdr(g, "Memori puncak", HistSort.PeakMem, 2, HorizontalAlignment.Right);
        AddHistSortHdr(g, "Baca disk", HistSort.DiskRead, 3, HorizontalAlignment.Right);
        AddHistSortHdr(g, "Tulis disk", HistSort.DiskWrite, 4, HorizontalAlignment.Right);

        UpdateHistHeaderLabels();
        return new Border { BorderBrush = UI.WinSep, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 3), Child = g };
    }

    void AddHistSortHdr(Grid g, string title, HistSort col, int idx, HorizontalAlignment align)
    {
        AddSortHdr(g, _histHdrs, title, col, idx, align, () =>
        {
            if (_histSort == col) _histSortAsc = !_histSortAsc;
            else { _histSort = col; _histSortAsc = col == HistSort.App; }
            UpdateHistHeaderLabels();
            RenderHistory();
        });
    }

    void UpdateHistHeaderLabels() => UpdateSortHdrLabels(_histHdrs, _histSort, _histSortAsc);

    static DataTemplate BuildRiwayatRowTemplate()
    {
        const string xaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Height="32" Margin="8,0">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="105"/>
                    <ColumnDefinition Width="110"/>
                    <ColumnDefinition Width="105"/>
                    <ColumnDefinition Width="105"/>
                </Grid.ColumnDefinitions>
                <TextBlock Grid.Column="0" Text="{Binding Name}" FontSize="12" FontWeight="SemiBold" Foreground="#FFF4F4F6" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="1" Text="{Binding CpuTimeText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#FFF4F4F6" HorizontalAlignment="Right" VerticalAlignment="Center"/>
                <TextBlock Grid.Column="2" Text="{Binding PeakMemText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center"/>
                <TextBlock Grid.Column="3" Text="{Binding DiskReadText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center"/>
                <TextBlock Grid.Column="4" Text="{Binding DiskWriteText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center"/>
            </Grid>
        </DataTemplate>
        """;
        return (DataTemplate)XamlReader.Parse(xaml);
    }

    void UpdateAppHistory(List<ProcRow> procs, double dt)
    {
        if (dt <= 0) return;
        int logical = Math.Max(1, Environment.ProcessorCount);
        for (int i = 0; i < procs.Count; i++)
        {
            var p = procs[i];
            if (string.IsNullOrEmpty(p.Name)) continue;
            if (!_appHist.TryGetValue(p.Name, out var entry))
            {
                entry = new AppHistEntry { Name = p.Name };
                _appHist[p.Name] = entry;
            }
            entry.CpuSeconds += (p.Cpu / 100.0) * logical * dt;
            if (p.MemBytes > entry.PeakMemBytes) entry.PeakMemBytes = p.MemBytes;
            if (p.DiskReadBps > 0) entry.DiskReadBytes += (long)(p.DiskReadBps * dt);
            if (p.DiskWriteBps > 0) entry.DiskWriteBytes += (long)(p.DiskWriteBps * dt);
        }
    }

    void ResetAppHistory()
    {
        _appHist.Clear();
        _histSince = DateTime.Now;
        _histSinceTxt.Text = L.F("Sejak {0:HH:mm}", _histSince);
        RenderHistory();
    }

    void RecordTimelineSample()
    {
        var now = DateTime.Now;
        _timeline.Add(new TimelineSample(
            now,
            _sysMon.Cpu * 100.0,
            _sysMon.MemPct * 100.0,
            _diskReadBps + _diskWriteBps,
            _sysMon.NetDownKb + _sysMon.NetUpKb,
            (_sysMon.GpuUtil ?? 0) * 100.0));

        DateTime cutoff = now - TimeSpan.FromMinutes(5);
        int removeCount = 0;
        while (removeCount < _timeline.Count - 1 && _timeline[removeCount].Time < cutoff)
            removeCount++;
        if (removeCount > 0)
            _timeline.RemoveRange(0, removeCount);
    }

    void UpdateTimelineChart()
    {
        double max = 100;
        string maxLbl = "100%";
        string midLbl = "50%";
        string zeroLbl = "0%";
        Color col = ColCpu;
        string metricTitle = L.T("CPU");
        string latestText = "—";

        var pts = new (DateTime Time, double Value)[_timeline.Count];
        double peak = 0;
        for (int i = 0; i < _timeline.Count; i++)
        {
            var s = _timeline[i];
            double v = _histMetric switch
            {
                HistMetric.Cpu => s.CpuPct,
                HistMetric.Mem => s.MemPct,
                HistMetric.Disk => s.DiskBps,
                HistMetric.Net => s.NetKb,
                HistMetric.Gpu => s.GpuPct,
                _ => s.CpuPct,
            };
            pts[i] = (s.Time, v);
            if (v > peak) peak = v;
        }

        double latest = pts.Length > 0 ? pts[^1].Value : 0;
        switch (_histMetric)
        {
            case HistMetric.Cpu:
                col = ColCpu;
                metricTitle = L.T("CPU");
                if (pts.Length > 0) latestText = $"{latest:0}%";
                break;
            case HistMetric.Mem:
                col = ColMem;
                metricTitle = L.T("Memori");
                if (pts.Length > 0) latestText = $"{latest:0}%";
                break;
            case HistMetric.Disk:
                col = ColDisk;
                metricTitle = L.T("Disk");
                max = Math.Max(1024 * 1024, peak * 1.15);
                maxLbl = FmtRate(max);
                midLbl = FmtRate(max * 0.5);
                zeroLbl = "0 B/s";
                if (pts.Length > 0) latestText = FmtRate(latest);
                break;
            case HistMetric.Net:
                col = ColNet;
                metricTitle = L.T("Jaringan");
                max = Math.Max(128, peak * 1.15);
                maxLbl = FmtKb(max);
                midLbl = FmtKb(max * 0.5);
                zeroLbl = "0 KB/s";
                if (pts.Length > 0) latestText = FmtKb(latest);
                break;
            case HistMetric.Gpu:
                col = ColGpu;
                metricTitle = L.T("GPU");
                if (pts.Length > 0) latestText = $"{latest:0}%";
                break;
        }

        _histChartValTxt.Text = $"{metricTitle} · {latestText} · {L.T("5 menit terakhir")}";
        _histChart.SetData(pts, max, maxLbl, midLbl, zeroLbl, col);
    }

    void RenderHistory()
    {
        UpdateTimelineChart();
        string selName = (_histList.SelectedItem as HistRowVm)?.Name;
        _histVms.Clear();

        string q = _searchBox.Text.Trim();
        IEnumerable<AppHistEntry> query = _appHist.Values;
        if (!string.IsNullOrEmpty(q))
            query = query.Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase));

        var items = query.ToList();
        items.Sort((a, b) =>
        {
            int cmp = _histSort switch
            {
                HistSort.App => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                HistSort.CpuTime => a.CpuSeconds.CompareTo(b.CpuSeconds),
                HistSort.PeakMem => a.PeakMemBytes.CompareTo(b.PeakMemBytes),
                HistSort.DiskRead => a.DiskReadBytes.CompareTo(b.DiskReadBytes),
                HistSort.DiskWrite => a.DiskWriteBytes.CompareTo(b.DiskWriteBytes),
                _ => 0,
            };
            return _histSortAsc ? cmp : -cmp;
        });

        HistRowVm restore = null;
        foreach (var e in items)
        {
            var vm = new HistRowVm
            {
                Name = e.Name,
                CpuTimeText = FormatCpuTime(e.CpuSeconds),
                PeakMemText = FmtMem(e.PeakMemBytes),
                DiskReadText = FmtBytes(e.DiskReadBytes),
                DiskWriteText = FmtBytes(e.DiskWriteBytes),
            };
            _histVms.Add(vm);
            if (selName != null && string.Equals(e.Name, selName, StringComparison.OrdinalIgnoreCase))
                restore = vm;
        }

        if (restore != null) _histList.SelectedItem = restore;

        _histEmptyTxt.Text = _histVms.Count == 0
            ? L.T(_appHist.Count == 0 ? "Belum ada data riwayat." : "Tidak ada aplikasi yang cocok.")
            : "";
        _histEmptyTxt.Visibility = _histVms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    static string FormatCpuTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{ts.Minutes:00}:{ts.Seconds:00}";
    }

    sealed class HistRowVm
    {
        public string Name { get; init; }
        public string CpuTimeText { get; init; }
        public string PeakMemText { get; init; }
        public string DiskReadText { get; init; }
        public string DiskWriteText { get; init; }
    }

    sealed class TimelineChartControl : FrameworkElement
    {
        static readonly Pen GridPen = CreateGridPen();
        static readonly Pen MidPen = CreateMidPen();
        static readonly Typeface LabelTypeface = new("Segoe UI");

        (DateTime Time, double Value)[] _points = Array.Empty<(DateTime, double)>();
        double _max = 100;
        string _maxLbl = "100%";
        string _midLbl = "50%";
        string _zeroLbl = "0%";
        Pen _linePen;
        Brush _fillBrush;

        static Pen CreateGridPen()
        {
            var p = new Pen(UI.WinSep, 1);
            p.Freeze();
            return p;
        }

        static Pen CreateMidPen()
        {
            var p = new Pen(UI.WinSep, 1) { DashStyle = new DashStyle(new[] { 3.0, 3.0 }, 0) };
            p.Freeze();
            return p;
        }

        public TimelineChartControl()
        {
            ClipToBounds = true;
            IsHitTestVisible = false;
        }

        public void SetData((DateTime Time, double Value)[] points, double max, string maxLbl, string midLbl, string zeroLbl, Color color)
        {
            _points = points ?? Array.Empty<(DateTime, double)>();
            _max = Math.Max(1e-6, max);
            _maxLbl = maxLbl ?? "";
            _midLbl = midLbl ?? "";
            _zeroLbl = zeroLbl ?? "";

            if (_linePen == null || ((SolidColorBrush)_linePen.Brush).Color != color)
            {
                var lineBrush = new SolidColorBrush(color);
                lineBrush.Freeze();
                var pen = new Pen(lineBrush, 1.6) { LineJoin = PenLineJoin.Round };
                pen.Freeze();
                var fill = new SolidColorBrush(Color.FromArgb(34, color.R, color.G, color.B));
                fill.Freeze();
                _linePen = pen;
                _fillBrush = fill;
            }

            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 80 || h <= 40) return;

            const double leftPad = 56;
            const double rightPad = 8;
            const double topPad = 6;
            const double bottomPad = 18;
            double plotW = w - leftPad - rightPad;
            double plotH = h - topPad - bottomPad;
            if (plotW <= 10 || plotH <= 10) return;

            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            // Horizontal gridlines + Y-axis labels
            dc.DrawLine(GridPen, new Point(leftPad, topPad), new Point(leftPad + plotW, topPad));
            dc.DrawLine(MidPen, new Point(leftPad, topPad + plotH * 0.5), new Point(leftPad + plotW, topPad + plotH * 0.5));
            dc.DrawLine(GridPen, new Point(leftPad, topPad + plotH), new Point(leftPad + plotW, topPad + plotH));

            DrawYLabel(dc, _maxLbl, leftPad - 6, topPad - 2, dpi);
            DrawYLabel(dc, _midLbl, leftPad - 6, topPad + plotH * 0.5 - 6, dpi);
            DrawYLabel(dc, _zeroLbl, leftPad - 6, topPad + plotH - 11, dpi);

            DateTime winEnd = _points.Length > 0 ? _points[^1].Time : DateTime.Now;
            DateTime winStart = winEnd - TimeSpan.FromMinutes(5);
            const double winSeconds = 300.0;

            // Minute-aligned vertical gridlines + HH:mm bottom axis labels
            var tick = new DateTime(winStart.Year, winStart.Month, winStart.Day, winStart.Hour, winStart.Minute, 0, winStart.Kind);
            if (tick < winStart) tick = tick.AddMinutes(1);
            while (tick <= winEnd)
            {
                double frac = (tick - winStart).TotalSeconds / winSeconds;
                if (frac >= 0.03 && frac <= 0.97)
                {
                    double x = leftPad + frac * plotW;
                    dc.DrawLine(MidPen, new Point(x, topPad), new Point(x, topPad + plotH));
                    var ft = MakeLabel(tick.ToString("HH:mm", CultureInfo.InvariantCulture), dpi);
                    dc.DrawText(ft, new Point(x - ft.Width * 0.5, topPad + plotH + 3));
                }
                tick = tick.AddMinutes(1);
            }

            if (_points.Length == 0 || _linePen == null) return;

            var lineGeo = new StreamGeometry();
            using (var ctx = lineGeo.Open())
            {
                bool started = false;
                for (int i = 0; i < _points.Length; i++)
                {
                    double tFrac = Math.Clamp((_points[i].Time - winStart).TotalSeconds / winSeconds, 0, 1);
                    double vFrac = Math.Clamp(_points[i].Value / _max, 0, 1);
                    var pt = new Point(leftPad + tFrac * plotW, topPad + plotH - vFrac * (plotH - 2) - 1);
                    if (!started)
                    {
                        ctx.BeginFigure(pt, false, false);
                        started = true;
                    }
                    else
                    {
                        ctx.LineTo(pt, true, true);
                    }
                }
            }
            lineGeo.Freeze();

            if (_fillBrush != null && _points.Length >= 2)
            {
                var fillGeo = new StreamGeometry();
                using (var ctx = fillGeo.Open())
                {
                    double firstFrac = Math.Clamp((_points[0].Time - winStart).TotalSeconds / winSeconds, 0, 1);
                    double lastFrac = Math.Clamp((_points[^1].Time - winStart).TotalSeconds / winSeconds, 0, 1);
                    ctx.BeginFigure(new Point(leftPad + firstFrac * plotW, topPad + plotH), true, true);
                    for (int i = 0; i < _points.Length; i++)
                    {
                        double tFrac = Math.Clamp((_points[i].Time - winStart).TotalSeconds / winSeconds, 0, 1);
                        double vFrac = Math.Clamp(_points[i].Value / _max, 0, 1);
                        ctx.LineTo(new Point(leftPad + tFrac * plotW, topPad + plotH - vFrac * (plotH - 2) - 1), false, false);
                    }
                    ctx.LineTo(new Point(leftPad + lastFrac * plotW, topPad + plotH), false, false);
                }
                fillGeo.Freeze();
                dc.DrawGeometry(_fillBrush, null, fillGeo);
            }

            dc.DrawGeometry(null, _linePen, lineGeo);
        }

        static FormattedText MakeLabel(string text, double dpi) =>
            new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelTypeface, 10, UI.Dim, dpi);

        static void DrawYLabel(DrawingContext dc, string text, double rightX, double y, double dpi)
        {
            if (string.IsNullOrEmpty(text)) return;
            var ft = MakeLabel(text, dpi);
            dc.DrawText(ft, new Point(Math.Max(0, rightX - ft.Width), y));
        }
    }
}
