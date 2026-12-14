using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{
    sealed class PerfDevCardRefs
    {
        public Border Card;
        public Border AccentBar;
        public TextBlock Val;
        public SparklineControl Spark;
    }

    sealed class SpecCellRefs
    {
        public StackPanel Panel;
        public TextBlock Key;
        public TextBlock Val;
    }

    readonly Dictionary<PerfDev, PerfDevCardRefs> _devCards = new();
    readonly Dictionary<string, PerfDevCardRefs> _diskCards = new(StringComparer.OrdinalIgnoreCase);
    readonly StackPanel _diskCardsHost = new();
    string _activeDiskKey = "";
    PerfDev _activeDev = PerfDev.Cpu;
    bool _perCore;
    bool _cpuDetails;
    Border _perCoreBtn;
    Border _cpuSubTabWrap, _cpuOverviewBtn, _cpuDetailsBtn;
    readonly TextBlock _perfTitle = UI.T("CPU", 15, UI.Fg, true);
    readonly TextBlock _perfSub = UI.T("", 11.5, UI.Dim);
    readonly Grid _perfChartHost = new();
    readonly Grid _perfSpecsGrid = new();
    readonly List<SpecCellRefs> _specCells = new();
    readonly PerfChart _mainChart = new();
    readonly Grid _diskChartsGrid = new();
    readonly PerfChart _diskActiveChart = new();
    readonly PerfChart _diskRateChart = new();
    readonly MemoryCompositionBar _memCompBar = new();
    readonly ScrollViewer _cpuDetailsScroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Visibility = Visibility.Collapsed,
    };
    readonly StackPanel _cpuDetailsPanel = new();
    readonly UniformGrid _coreGrid = new();
    readonly List<PerfChart> _coreCharts = new();
    readonly Queue<double> _cpuKernelHist = new();
    readonly Queue<double> _diskActiveTotalHist = new();
    readonly Dictionary<string, Queue<double>> _diskActiveByKey = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, double> _diskActivePctByKey = new(StringComparer.OrdinalIgnoreCase);
    bool _cpuDetailsBuilt;

    Grid BuildPerformaPane()
    {
        var g = UI.Cols(220, 10, -1);

        // Left device list
        var devStack = new StackPanel();
        devStack.Children.Add(MakePerfDevCard(PerfDev.Cpu, L.T("CPU")));
        devStack.Children.Add(MakePerfDevCard(PerfDev.Mem, L.T("Memori")));

        // Dynamic per-disk cards host (starts with a single placeholder until PDH disks are discovered)
        var fallbackDisk = MakePerfDiskCard("", L.T("Disk"));
        _diskCards[""] = fallbackDisk;
        _diskCardsHost.Children.Add(fallbackDisk.Card);
        devStack.Children.Add(_diskCardsHost);

        devStack.Children.Add(MakePerfDevCard(PerfDev.Net, L.T("Jaringan")));
        devStack.Children.Add(MakePerfDevCard(PerfDev.Gpu, "GPU"));

        var leftScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = devStack,
        };

        var leftBox = new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(8),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Child = leftScroll,
        };
        g.Children.Add(leftBox.At(0, 0));

        // Right detail pane
        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _perCoreBtn = MakePageActionBtn("Per inti", () =>
        {
            _perCore = !_perCore;
            _perCoreBtn.Background = _perCore ? UI.AccentBg : UI.WinBg;
            RenderPerforma();
        });
        DockPanel.SetDock(_perCoreBtn, Dock.Right);
        hdr.Children.Add(_perCoreBtn);

        var titleStack = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(_perfTitle);

        _cpuOverviewBtn = UI.Btn(UI.T(L.T("Ringkasan"), 11.5, UI.Fg, true), () =>
        {
            _cpuDetails = false;
            RenderPerforma();
        }, UI.AccentBg, 4, new Thickness(10, 4, 10, 4));
        _cpuDetailsBtn = UI.Btn(UI.T(L.T("Detail"), 11.5, UI.Dim, true), () =>
        {
            _cpuDetails = true;
            RenderPerforma();
        }, Brushes.Transparent, 4, new Thickness(10, 4, 10, 4));

        var subTabStack = new StackPanel { Orientation = Orientation.Horizontal };
        subTabStack.Children.Add(_cpuOverviewBtn);
        subTabStack.Children.Add(_cpuDetailsBtn);
        _cpuSubTabWrap = new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2),
            Margin = new Thickness(14, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = subTabStack,
        };
        titleRow.Children.Add(_cpuSubTabWrap);

        titleStack.Children.Add(titleRow);
        _perfSub.Margin = new Thickness(0, 2, 0, 0);
        titleStack.Children.Add(_perfSub);
        hdr.Children.Add(titleStack);
        Grid.SetRow(hdr, 0);
        rightGrid.Children.Add(hdr);

        _perfChartHost.Children.Add(_mainChart);

        _diskChartsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _diskChartsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        _diskChartsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star) });
        Grid.SetRow(_diskActiveChart, 0);
        Grid.SetRow(_diskRateChart, 2);
        _diskChartsGrid.Children.Add(_diskActiveChart);
        _diskChartsGrid.Children.Add(_diskRateChart);
        _diskChartsGrid.Visibility = Visibility.Collapsed;
        _perfChartHost.Children.Add(_diskChartsGrid);

        _cpuDetailsScroll.Content = _cpuDetailsPanel;
        _perfChartHost.Children.Add(_cpuDetailsScroll);

        _coreGrid.Columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Environment.ProcessorCount)), 2, 4);
        _coreGrid.Visibility = Visibility.Collapsed;
        for (int i = 0; i < _coreHists.Length; i++)
        {
            var c = new PerfChart { Margin = new Thickness(3) };
            _coreCharts.Add(c);
            _coreGrid.Children.Add(c);
        }
        _perfChartHost.Children.Add(_coreGrid);
        Grid.SetRow(_perfChartHost, 1);
        rightGrid.Children.Add(_perfChartHost);

        BuildPerfSpecGrid();
        var bottomStack = new StackPanel();
        _memCompBar.Visibility = Visibility.Collapsed;
        bottomStack.Children.Add(_memCompBar);
        bottomStack.Children.Add(_perfSpecsGrid);
        Grid.SetRow(bottomStack, 2);
        rightGrid.Children.Add(bottomStack);

        var rightBox = new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(8),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14),
            Child = rightGrid,
        };
        g.Children.Add(rightBox.At(0, 2));

        return g;
    }

    Border MakePerfDevCard(PerfDev dev, string label)
    {
        var refs = CreateDevCardContent(label, () =>
        {
            _activeDev = dev;
            RenderPerforma();
        });
        _devCards[dev] = refs;
        return refs.Card;
    }

    PerfDevCardRefs MakePerfDiskCard(string diskKey, string label)
    {
        return CreateDevCardContent(label, () =>
        {
            _activeDev = PerfDev.Disk;
            _activeDiskKey = diskKey;
            RenderPerforma();
        });
    }

    static PerfDevCardRefs CreateDevCardContent(string label, Action onClick)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var accentBar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = Brushes.Transparent,
            Margin = new Thickness(0, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        Grid.SetColumn(accentBar, 0);
        g.Children.Add(accentBar);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleTxt = UI.T(label, 12.5, UI.Fg, true);
        var valTxt = UI.T("—", 11, UI.Dim);
        valTxt.TextTrimming = TextTrimming.CharacterEllipsis;
        Typography.SetNumeralAlignment(valTxt, FontNumeralAlignment.Tabular);
        valTxt.Margin = new Thickness(0, 2, 0, 0);
        info.Children.Add(titleTxt);
        info.Children.Add(valTxt);
        Grid.SetColumn(info, 1);
        g.Children.Add(info);

        var spark = new SparklineControl();
        var sparkFrame = new Border
        {
            Width = 64,
            Height = 32,
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(3),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = spark,
        };
        Grid.SetColumn(sparkFrame, 2);
        g.Children.Add(sparkFrame);

        var btn = UI.Btn(g, onClick, Brushes.Transparent, 6, new Thickness(6, 7, 8, 7));
        btn.Margin = new Thickness(0, 0, 0, 4);
        return new PerfDevCardRefs { Card = btn, AccentBar = accentBar, Val = valTxt, Spark = spark };
    }

    void BuildPerfSpecGrid()
    {
        _perfSpecsGrid.Margin = new Thickness(0, 12, 0, 0);
        _perfSpecsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _perfSpecsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _perfSpecsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        const int rows = 4;
        for (int r = 0; r < rows; r++)
        {
            _perfSpecsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < 3; c++)
            {
                var p = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 4, 14, 6) };
                var kt = UI.T("", 11, UI.Dim);
                p.Children.Add(kt);
                var vt = UI.T("", 16, UI.Fg, true);
                vt.Margin = new Thickness(0, 1, 0, 0);
                Typography.SetNumeralAlignment(vt, FontNumeralAlignment.Tabular);
                p.Children.Add(vt);
                Grid.SetRow(p, r);
                Grid.SetColumn(p, c);
                _perfSpecsGrid.Children.Add(p);
                _specCells.Add(new SpecCellRefs { Panel = p, Key = kt, Val = vt });
            }
        }
    }

    void SyncPerfDiskCards()
    {
        if (_diskKeys.Count == 0) return;
        bool same = _diskCards.Count == _diskKeys.Count && _diskKeys.All(k => _diskCards.ContainsKey(k));
        if (same) return;

        _diskCards.Clear();
        _diskCardsHost.Children.Clear();
        foreach (var k in _diskKeys)
        {
            var refs = MakePerfDiskCard(k, FormatDiskLabel(k));
            _diskCards[k] = refs;
            _diskCardsHost.Children.Add(refs.Card);
        }
        if (string.IsNullOrEmpty(_activeDiskKey) || !_diskCards.ContainsKey(_activeDiskKey))
            _activeDiskKey = _diskKeys[0];
    }

    static string FormatDiskLabel(string instanceName)
    {
        if (string.IsNullOrEmpty(instanceName)) return L.T("Disk");
        int sp = instanceName.IndexOf(' ');
        if (sp > 0 && sp + 1 < instanceName.Length)
            return $"Disk {instanceName[..sp]} ({instanceName[(sp + 1)..].Trim()})";
        return $"Disk {instanceName}";
    }

    void UpdatePerfExtraHistories(Dictionary<string, double> diskActiveByKey)
    {
        PushHist(_cpuKernelHist, _liveSys.CpuKernelPct);
        PushHist(_diskActiveTotalHist, _liveSys.DiskActivePct);
        if (diskActiveByKey == null) return;
        foreach (var (k, pct) in diskActiveByKey)
        {
            _diskActivePctByKey[k] = pct;
            if (!_diskActiveByKey.TryGetValue(k, out var q))
            {
                q = new Queue<double>();
                _diskActiveByKey[k] = q;
            }
            PushHist(q, pct);
        }
    }

    void RenderPerforma()
    {
        SyncPerfDiskCards();

        _devCards[PerfDev.Cpu].Val.Text = _liveSys.CpuGHz > 0
            ? $"{_sysMon.Cpu * 100:0}%  {_liveSys.CpuGHz:0.00} GHz"
            : $"{_sysMon.Cpu * 100:0}%";
        _devCards[PerfDev.Cpu].Spark.SetSeries(_cpuHist, 100, ColCpu);

        _devCards[PerfDev.Mem].Val.Text = $"{_sysMon.MemUsedGb:0.0}/{_sysMon.MemTotalGb:0.0} GB ({_sysMon.MemPct * 100:0}%)";
        _devCards[PerfDev.Mem].Spark.SetSeries(_memHist, 100, ColMem);

        if (_diskKeys.Count > 0)
        {
            foreach (var k in _diskKeys)
            {
                if (!_diskCards.TryGetValue(k, out var refs)) continue;
                double activePct = _diskActivePctByKey.TryGetValue(k, out var ap) ? ap : _liveSys.DiskActivePct;
                string kind = FindDiskKindForInstance(k);
                refs.Val.Text = !string.IsNullOrEmpty(kind)
                    ? $"{kind} {activePct:0}%"
                    : L.F("Aktif {0:0}%", activePct);
                if (_diskTotalByKey.TryGetValue(k, out var totHist))
                {
                    double max = Math.Max(1024 * 1024, MaxOf(totHist) * 1.15);
                    refs.Spark.SetSeries(totHist, max, ColDisk);
                }
            }
        }
        else if (_diskCards.TryGetValue("", out var fb))
        {
            fb.Val.Text = L.F("Aktif {0:0}%", _liveSys.DiskActivePct);
            double max = Math.Max(1024 * 1024, MaxOf(_diskTotalHist) * 1.15);
            fb.Spark.SetSeries(_diskTotalHist, max, ColDisk);
        }

        double nTotalMax = Math.Max(100, MaxOf(_netTotalHist) * 1.15);
        _devCards[PerfDev.Net].Val.Text = $"↓ {FmtKb(_sysMon.NetDownKb)}  ↑ {FmtKb(_sysMon.NetUpKb)}";
        _devCards[PerfDev.Net].Spark.SetSeries(_netTotalHist, nTotalMax, ColNet);

        if (_sysMon.GpuUtil is { } gu)
        {
            _devCards[PerfDev.Gpu].Val.Text = _sysMon.GpuTemp is { } gt
                ? $"{gu * 100:0}% · {gt:0}°C"
                : _sysMon.GpuPower is { } gp
                    ? $"{gu * 100:0}% · {gp:0.0} W"
                    : $"{gu * 100:0}%";
        }
        else
        {
            _devCards[PerfDev.Gpu].Val.Text = "—";
        }
        _devCards[PerfDev.Gpu].Spark.SetSeries(_sysMon.GpuUtil != null ? _gpuHist : null, 100, ColGpu);

        foreach (var (d, refs) in _devCards)
        {
            bool sel = d == _activeDev;
            refs.Card.Background = sel ? UI.AccentBg : Brushes.Transparent;
            refs.AccentBar.Background = sel ? UI.Accent : Brushes.Transparent;
        }
        foreach (var (k, refs) in _diskCards)
        {
            bool sel = _activeDev == PerfDev.Disk && string.Equals(k, _activeDiskKey, StringComparison.OrdinalIgnoreCase);
            refs.Card.Background = sel ? UI.AccentBg : Brushes.Transparent;
            refs.AccentBar.Background = sel ? UI.Accent : Brushes.Transparent;
        }

        bool isCpu = _activeDev == PerfDev.Cpu;
        bool showCpuDetails = isCpu && _cpuDetails;
        bool showCores = isCpu && !_cpuDetails && _perCore;
        bool showDiskCharts = _activeDev == PerfDev.Disk;

        _cpuSubTabWrap.Visibility = isCpu ? Visibility.Visible : Visibility.Collapsed;
        if (isCpu)
        {
            _cpuOverviewBtn.Background = !_cpuDetails ? UI.AccentBg : Brushes.Transparent;
            ((TextBlock)_cpuOverviewBtn.Child).Foreground = !_cpuDetails ? UI.Fg : UI.Dim;
            _cpuDetailsBtn.Background = _cpuDetails ? UI.AccentBg : Brushes.Transparent;
            ((TextBlock)_cpuDetailsBtn.Child).Foreground = _cpuDetails ? UI.Fg : UI.Dim;
        }

        _perCoreBtn.Visibility = isCpu && !_cpuDetails ? Visibility.Visible : Visibility.Collapsed;
        _mainChart.Visibility = !showCores && !showCpuDetails && !showDiskCharts ? Visibility.Visible : Visibility.Collapsed;
        _coreGrid.Visibility = showCores ? Visibility.Visible : Visibility.Collapsed;
        _diskChartsGrid.Visibility = showDiskCharts ? Visibility.Visible : Visibility.Collapsed;
        _cpuDetailsScroll.Visibility = showCpuDetails ? Visibility.Visible : Visibility.Collapsed;
        _memCompBar.Visibility = _activeDev == PerfDev.Mem ? Visibility.Visible : Visibility.Collapsed;
        _perfSpecsGrid.Visibility = showCpuDetails ? Visibility.Collapsed : Visibility.Visible;

        var kernelCol = Color.FromRgb(165, 220, 255);
        var writeCol = Color.FromRgb(87, 193, 255);
        var sendCol = Color.FromRgb(255, 197, 51);
        int specIdx = 0;

        void SetSpec(string k, string v)
        {
            if (specIdx >= _specCells.Count) return;
            var c = _specCells[specIdx++];
            c.Key.Text = L.T(k);
            c.Val.Text = v;
            c.Panel.Visibility = Visibility.Visible;
        }

        switch (_activeDev)
        {
            case PerfDev.Cpu:
                _perfTitle.Text = "CPU";
                _perfSub.Text = string.IsNullOrEmpty(_cpuName) ? L.F("{0} prosesor logis", Environment.ProcessorCount) : _cpuName;
                if (showCpuDetails)
                {
                    RenderCpuDetails();
                }
                else
                {
                    if (showCores)
                    {
                        for (int i = 0; i < _coreCharts.Count; i++)
                            _coreCharts[i].SetData(_coreHists[i], null, 100, "100%", ColCpu, null, $"CPU {i}");
                    }
                    else
                    {
                        _mainChart.SetData(_cpuHist, _cpuKernelHist, 100, "100%", ColCpu, kernelCol, null);
                        _mainChart.SetLegend(L.T("Total"), ColCpu, L.T("Waktu kernel"), kernelCol, dashed2: true);
                    }

                    double baseGHz = _machineSpec?.BaseGHz > 0 ? _machineSpec.BaseGHz : (_cpuMhz > 0 ? _cpuMhz / 1000.0 : 0);
                    int cores = _machineSpec?.Cores > 0 ? _machineSpec.Cores : 0;
                    int logical = _machineSpec?.Logical > 0 ? _machineSpec.Logical : Environment.ProcessorCount;

                    SetSpec("Utilisasi", $"{_sysMon.Cpu * 100:0.0}%");
                    SetSpec("Waktu kernel", $"{_liveSys.CpuKernelPct:0.0}%");
                    SetSpec("Kecepatan", _liveSys.CpuGHz > 0 ? $"{_liveSys.CpuGHz:0.00} GHz" : "—");
                    SetSpec("Proses", _liveSys.Processes.ToString("N0"));
                    SetSpec("Thread", _liveSys.Threads.ToString("N0"));
                    SetSpec("Handle", _liveSys.Handles.ToString("N0"));
                    SetSpec("Kecepatan dasar", baseGHz > 0 ? $"{baseGHz:0.00} GHz" : "—");
                    SetSpec("Core fisik", cores > 0 ? cores.ToString() : "—");
                    SetSpec("Prosesor logis", logical.ToString());
                    if (_sysMon.CpuTemp is { } ct) SetSpec("Suhu", $"{ct:0}°C");
                }
                break;

            case PerfDev.Mem:
                _perfTitle.Text = L.T("Memori");
                _perfSub.Text = L.F("{0:0.0} GB terpasang", _sysMon.MemTotalGb);
                _mainChart.SetData(_memHist, null, 100, "100%", ColMem, null, null);
                _mainChart.SetLegend(null, ColMem);
                RenderMemoryComposition();

                double avail = Math.Max(0, _sysMon.MemTotalGb - _sysMon.MemUsedGb);
                SetSpec("Digunakan", $"{_sysMon.MemUsedGb:0.0} GB ({_sysMon.MemPct * 100:0}%)");
                SetSpec("Tersedia", $"{avail:0.0} GB");
                SetSpec("Dikomit", $"{FmtMem(_liveSys.CommittedBytes)} / {FmtMem(_liveSys.CommitLimitBytes)}");
                SetSpec("Cache", FmtMem(_liveSys.CachedBytes));
                SetSpec("Paged pool", FmtMem(_liveSys.PagedPoolBytes));
                SetSpec("Non-paged pool", FmtMem(_liveSys.NonPagedPoolBytes));
                SetSpec("Proses aktif", _liveSys.Processes.ToString("N0"));
                SetSpec("Total fisik", $"{_sysMon.MemTotalGb:0.0} GB");
                break;

            case PerfDev.Disk:
            {
                string key = !string.IsNullOrEmpty(_activeDiskKey) && _diskReadByKey.ContainsKey(_activeDiskKey) ? _activeDiskKey : "";
                _perfTitle.Text = FormatDiskLabel(key);
                _perfSub.Text = FindDiskModelForInstance(key);

                var activeHist = !string.IsNullOrEmpty(key) && _diskActiveByKey.TryGetValue(key, out var ah) ? ah : _diskActiveTotalHist;
                double activePct = !string.IsNullOrEmpty(key) && _diskActivePctByKey.TryGetValue(key, out var ap) ? ap : _liveSys.DiskActivePct;
                _diskActiveChart.SetData(activeHist, null, 100, "100%", ColDisk, null, L.T("Waktu aktif"));
                _diskActiveChart.SetLegend(null, ColDisk);

                var rHist = !string.IsNullOrEmpty(key) && _diskReadByKey.TryGetValue(key, out var rh) ? rh : _diskReadHist;
                var wHist = !string.IsNullOrEmpty(key) && _diskWriteByKey.TryGetValue(key, out var wh) ? wh : _diskWriteHist;
                var (dr, dw) = !string.IsNullOrEmpty(key) && _diskRatesByKey.TryGetValue(key, out var drw) ? drw : (_diskReadBps, _diskWriteBps);

                double dMax = Math.Max(1024 * 1024, Math.Max(MaxOf(rHist), MaxOf(wHist)) * 1.15);
                _diskRateChart.SetData(rHist, wHist, dMax, FmtRate(dMax), ColDisk, writeCol, L.T("Laju transfer"));
                _diskRateChart.SetLegend($"{L.T("Baca")}: {FmtRate(dr)}", ColDisk, $"{L.T("Tulis")}: {FmtRate(dw)}", writeCol, dashed2: true);

                SetSpec("Baca", FmtRate(dr));
                SetSpec("Tulis", FmtRate(dw));
                SetSpec("Total aktivitas", FmtRate(dr + dw));
                SetSpec("Waktu aktif", $"{activePct:0}%");
                SetSpec("Skala grafik", FmtRate(dMax));
                break;
            }

            case PerfDev.Net:
                _perfTitle.Text = L.T("Jaringan");
                _perfSub.Text = _sysMon.ConnectionType == "none" ? L.T("Tidak tersambung") : _sysMon.ConnectionType;
                double nMax = Math.Max(100, Math.Max(MaxOf(_netDownHist), MaxOf(_netUpHist)) * 1.15);
                _mainChart.SetData(_netDownHist, _netUpHist, nMax, FmtKb(nMax), ColNet, sendCol, null);
                _mainChart.SetLegend($"{L.T("Terima")}: {FmtKb(_sysMon.NetDownKb)}", ColNet, $"{L.T("Kirim")}: {FmtKb(_sysMon.NetUpKb)}", sendCol, dashed2: true);
                SetSpec("Unduh", FmtKb(_sysMon.NetDownKb));
                SetSpec("Unggah", FmtKb(_sysMon.NetUpKb));
                SetSpec("Gateway", _sysMon.HasGateway && _sysMon.GwPing.Count > 0 ? $"{_sysMon.GwPing.Latest} ms" : "—");
                SetSpec("Internet", _sysMon.NetUp && _sysMon.NetPing.Count > 0 ? $"{_sysMon.NetPing.Latest} ms" : "—");
                break;

            case PerfDev.Gpu:
                _perfTitle.Text = "GPU";
                _perfSub.Text = _machineSpec?.Gpus.Count > 0
                    ? string.Join(" · ", _machineSpec.Gpus)
                    : (_sysMon.GpuUtil != null ? L.T("Aktif") : L.T("Tidak tersedia"));
                _mainChart.SetData(_gpuHist, null, 100, "100%", ColGpu, null, null);
                _mainChart.SetLegend(null, ColGpu);
                SetSpec("Utilisasi", _sysMon.GpuUtil is { } gutil ? $"{gutil * 100:0}%" : "—");
                SetSpec("Suhu", _sysMon.GpuTemp is { } gt2 ? $"{gt2:0}°C" : "—");
                SetSpec("Daya", _sysMon.GpuPower is { } gp2 ? $"{gp2:0.0} W" : "—");
                break;
        }

        for (int i = specIdx; i < _specCells.Count; i++)
            _specCells[i].Panel.Visibility = Visibility.Collapsed;
    }

    void RenderMemoryComposition()
    {
        long total = _liveSys.MemPhysicalTotalBytes > 0
            ? _liveSys.MemPhysicalTotalBytes
            : (long)(_sysMon.MemTotalGb * 1073741824.0);
        if (total <= 0)
        {
            _memCompBar.SetSegments(0, null);
            return;
        }

        var segs = new List<(string Label, string SizeText, long Bytes, Color Color)>();
        if (_liveSys.MemStandbyBytes >= 0 && _liveSys.MemModifiedBytes >= 0 && _liveSys.MemFreeBytes >= 0)
        {
            long inUse = Math.Max(0L, total - _liveSys.MemStandbyBytes - _liveSys.MemModifiedBytes - _liveSys.MemFreeBytes);
            segs.Add((L.T("Digunakan"), FmtMem(inUse), inUse, ColMem));
            segs.Add((L.T("Dimodifikasi"), FmtMem(_liveSys.MemModifiedBytes), _liveSys.MemModifiedBytes, Color.FromRgb(245, 158, 11)));
            segs.Add((L.T("Siaga"), FmtMem(_liveSys.MemStandbyBytes), _liveSys.MemStandbyBytes, Color.FromRgb(56, 189, 248)));
            segs.Add((L.T("Bebas"), FmtMem(_liveSys.MemFreeBytes), _liveSys.MemFreeBytes, Color.FromRgb(75, 85, 99)));
        }
        else
        {
            long avail = _liveSys.MemPhysicalAvailBytes > 0
                ? _liveSys.MemPhysicalAvailBytes
                : (long)(Math.Max(0, _sysMon.MemTotalGb - _sysMon.MemUsedGb) * 1073741824.0);
            long inUse = Math.Max(0L, total - avail);
            segs.Add((L.T("Digunakan"), FmtMem(inUse), inUse, ColMem));
            segs.Add((L.T("Tersedia"), FmtMem(avail), avail, Color.FromRgb(75, 85, 99)));
        }

        _memCompBar.SetSegments(total, segs);
    }

    void RenderCpuDetails()
    {
        if (_cpuDetailsBuilt && _machineSpec?.CpuDetail != null) return;
        var d = _machineSpec?.CpuDetail;
        if (d == null) return;

        _cpuDetailsBuilt = true;
        _cpuDetailsPanel.Children.Clear();

        var grid = new Grid { Margin = new Thickness(0, 4, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rows = new (string K, string V)[]
        {
            ("Vendor", string.IsNullOrEmpty(d.Vendor) ? "—" : d.Vendor),
            ("Arsitektur", string.IsNullOrEmpty(d.Architecture) ? "—" : d.Architecture),
            ("Soket", d.Sockets.ToString()),
            ("Keluarga", string.IsNullOrEmpty(d.Family) ? "—" : d.Family),
            ("Model", string.IsNullOrEmpty(d.Model) ? "—" : d.Model),
            ("Stepping", string.IsNullOrEmpty(d.Stepping) ? "—" : d.Stepping),
            ("Core fisik", (_machineSpec.Cores > 0 ? _machineSpec.Cores : 0).ToString()),
            ("Prosesor logis", (_machineSpec.Logical > 0 ? _machineSpec.Logical : Environment.ProcessorCount).ToString()),
            ("Virtualisasi", d.VirtualizationSupported ? L.T("Aktif") : L.T("Nonaktif")),
            ("Cache L1", FmtCache(d.L1CacheBytes)),
            ("Cache L2", FmtCache(d.L2CacheBytes)),
            ("Cache L3", FmtCache(d.L3CacheBytes)),
        };

        int numRows = (rows.Length + 2) / 3;
        for (int r = 0; r < numRows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < rows.Length; i++)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 6, 14, 10) };
            cell.Children.Add(UI.T(L.T(rows[i].K), 11, UI.Dim));
            var val = UI.T(rows[i].V, 15, UI.Fg, true);
            val.Margin = new Thickness(0, 2, 0, 0);
            Typography.SetNumeralAlignment(val, FontNumeralAlignment.Tabular);
            cell.Children.Add(val);
            Grid.SetRow(cell, i / 3);
            Grid.SetColumn(cell, i % 3);
            grid.Children.Add(cell);
        }

        _cpuDetailsPanel.Children.Add(grid);

        var instrBox = new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 4, 0, 0),
        };
        var instrStack = new StackPanel();
        instrStack.Children.Add(UI.T(L.T("Set instruksi"), 11, UI.Dim));
        var instrTxt = UI.T(string.IsNullOrEmpty(d.InstructionSets) ? "—" : d.InstructionSets, 12.5, UI.Fg);
        instrTxt.TextWrapping = TextWrapping.Wrap;
        instrTxt.Margin = new Thickness(0, 4, 0, 0);
        instrStack.Children.Add(instrTxt);
        instrBox.Child = instrStack;
        _cpuDetailsPanel.Children.Add(instrBox);
    }

    static string FmtCache(long bytes)
    {
        if (bytes <= 0) return "—";
        if (bytes >= 1048576) return $"{bytes / 1048576.0:0.0} MB";
        return $"{bytes / 1024.0:0} KB";
    }

    string FindDiskKindForInstance(string instanceName)
    {
        if (string.IsNullOrEmpty(instanceName) || _machineSpec == null) return "";
        foreach (var d in _machineSpec.Disks)
        {
            if (string.IsNullOrEmpty(d.Letters)) continue;
            var letters = d.Letters.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var l in letters)
            {
                if (instanceName.Contains(l, StringComparison.OrdinalIgnoreCase))
                    return d.Kind ?? "";
            }
        }
        return "";
    }

    string FindDiskModelForInstance(string instanceName)
    {
        if (string.IsNullOrEmpty(instanceName) || _machineSpec == null) return @"PhysicalDisk(_Total)";
        foreach (var d in _machineSpec.Disks)
        {
            if (string.IsNullOrEmpty(d.Letters)) continue;
            var letters = d.Letters.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var l in letters)
            {
                if (instanceName.Contains(l, StringComparison.OrdinalIgnoreCase))
                    return string.IsNullOrEmpty(d.Model) ? d.Letters : $"{d.Model} ({d.Kind})";
            }
        }
        return $@"PhysicalDisk({instanceName})";
    }

    static double MaxOf(Queue<double> q) => q.Count == 0 ? 0 : q.Max();

    static (string Name, int Mhz) ReadCpuSpecs()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (k == null) return ("", 0);
            string name = (k.GetValue("ProcessorNameString")?.ToString() ?? "").Trim();
            int mhz = k.GetValue("~MHz") is int m ? m : 0;
            return (name, mhz);
        }
        catch { return ("", 0); }
    }
}
