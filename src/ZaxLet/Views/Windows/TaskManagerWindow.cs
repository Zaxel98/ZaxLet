using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ZaxLet;

/// <summary>Full Task Manager utility window: Processes (grouped/tree/list, heat map, inspector), Performance (60-pt charts + per-core), Startup, and Services.</summary>
public sealed partial class TaskManagerWindow : Window
{
    static TaskManagerWindow _cur;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    enum TabKind { Proses, Performa, Layanan, Startup, Koneksi, Riwayat, Komponen }
    enum PerfDev { Cpu, Mem, Disk, Net, Gpu }

    public static new void Show()
    {
        if (_cur != null)
        {
            if (_cur.WindowState == WindowState.Minimized) _cur.WindowState = WindowState.Normal;
            _cur.Activate();
            return;
        }
        _cur = new TaskManagerWindow();
        ((Window)_cur).Show();
    }

    public static void OpenTab(string name)
    {
        Show();
        if (Enum.TryParse(name, true, out TabKind t))
        {
            _cur.SwitchTab(t);
            return;
        }
        TabKind? mapped = name?.Trim().ToLowerInvariant() switch
        {
            "processes" => TabKind.Proses,
            "performance" => TabKind.Performa,
            "services" => TabKind.Layanan,
            "connections" => TabKind.Koneksi,
            "history" => TabKind.Riwayat,
            "components" => TabKind.Komponen,
            _ => null,
        };
        if (mapped is { } mt) _cur.SwitchTab(mt);
    }

    // Palette colors for summary & performance charts
    static readonly Color ColCpu = Color.FromRgb(87, 193, 255);    // #57C1FF
    static readonly Color ColMem = Color.FromRgb(167, 139, 250);   // #A78BFA
    static readonly Color ColDisk = Color.FromRgb(255, 197, 51);   // #FFC533
    static readonly Color ColNet = Color.FromRgb(89, 212, 153);    // #59D499
    static readonly Color ColGpu = Color.FromRgb(251, 127, 165);   // #FB7FA5
    static readonly Brush SoftCpuBg = SoftBg(ColCpu);
    static readonly Brush SoftMemBg = SoftBg(ColMem);
    static readonly Brush SoftDiskBg = SoftBg(ColDisk);
    static readonly Brush SoftNetBg = SoftBg(ColNet);
    static readonly Brush SoftGpuBg = SoftBg(ColGpu);
    static readonly Brush SoftOsBg = SoftBg(Color.FromRgb(87, 193, 255));

    // --- Shared sampling & timers ---
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    readonly TaskSampler _sampler = new();
    readonly SysMon _sysMon = new();
    readonly SysInfo _sysInfo = new();
    readonly PdhQuery _diskPdh = new();
    readonly int _diskReadIdx, _diskWriteIdx, _diskIdleIdx;
    bool _sampling, _closed, _paused;

    Native.ProcPerf[] _prevCores;
    double[] _coreUtils = new double[Environment.ProcessorCount];
    double _diskReadBps, _diskWriteBps;
    LiveSys _liveSys = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    MachineSpec _machineSpec;
    bool _machineLoading;
    List<ProcRow> _lastProcs = new();
    HashSet<int> _windowedPids = new();
    bool _procsLoaded;

    // 60-point history rings
    const int HistLen = 60;
    readonly Queue<double> _cpuHist = new(), _memHist = new(), _diskReadHist = new(), _diskWriteHist = new(), _diskTotalHist = new(), _netDownHist = new(), _netUpHist = new(), _netTotalHist = new(), _gpuHist = new();
    readonly Queue<double>[] _coreHists;
    readonly Dictionary<(int Pid, long StartedTicks), (Queue<double> Cpu, Queue<double> MemMb)> _procHist = new();
    readonly List<string> _diskKeys = new();
    readonly Dictionary<string, (double R, double W)> _diskRatesByKey = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Queue<double>> _diskReadByKey = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Queue<double>> _diskWriteByKey = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Queue<double>> _diskTotalByKey = new(StringComparer.OrdinalIgnoreCase);

    // --- Top bar ---
    readonly Dictionary<TabKind, (Border Wrap, TextBlock Txt, Border Bar)> _tabBtns = new();
    readonly Dictionary<TabKind, Grid> _panes = new();
    TabKind _activeTab = TabKind.Proses;

    readonly TextBox _searchBox = MakeInputBox();
    readonly TextBlock _searchHint = UI.T("Cari… (Ctrl+F)", 11.5, UI.Faint);
    readonly Dictionary<ProcViewMode, Border> _viewBtns = new();
    ProcViewMode _viewMode = ProcViewMode.Group;
    Border _viewSegWrap, _privacyBtn, _panelToggleBtn, _findWinBtn;
    Border _summaryStrip;
    bool _privacyMode;
    bool _panelVisible = true;
    bool _findingWindow;

    // --- Summary strip ---
    sealed class SummaryCardRefs
    {
        public TextBlock MaxTxt, ValTxt, UnitTxt, SubTxt;
        public SparklineControl Spark;
    }
    readonly Dictionary<PerfDev, SummaryCardRefs> _sumCards = new();

    // --- Status bar ---
    readonly TextBlock _sysStatusTxt = UI.T("Memuat…", 11, UI.Dim);
    readonly TextBlock _actionStatusTxt = UI.T("", 11, UI.Dim);
    DateTime _actionStatusUntil = DateTime.MinValue;
    readonly Dictionary<double, Border> _intervalBtns = new();
    double _intervalSec = 1.5;
    Border _pauseBtn;
    TextBlock _pauseIcon;
    readonly bool _isAdmin;

    // --- Proses tab ---
    readonly ObservableCollection<ProcRowVm> _procVms = new();
    readonly ListBox _procList = TaskManagerControls.MakeVirtListBox(SelectionMode.Extended);
    readonly TextBlock _procEmptyTxt = UI.T("Memuat proses…", 12, UI.Dim);
    readonly Dictionary<ProcSort, (TextBlock Big, TextBlock Title)> _procHdrs = new();
    readonly HashSet<string> _expandedGroups = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _collapsedSections = new(StringComparer.OrdinalIgnoreCase);
    ProcSort _procSort = ProcSort.Cpu;
    bool _procSortAsc;
    bool _procContextOpen;

    readonly string _cpuName;
    readonly int _cpuMhz;

    TaskManagerWindow()
    {
        Title = L.T("Task Manager — ZaxLet");
        Width = 1220;
        Height = 780;
        MinWidth = 940;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UI.WinBg;
        Foreground = UI.Fg;

        TaskManagerControls.ApplyDarkStyles(this);

        using (var id = WindowsIdentity.GetCurrent())
            _isAdmin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int on = 1;
            DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));
            int capColor = 0x00100E0D;   // UI.WinBg (#0D0E10) as COLORREF 0x00BBGGRR
            DwmSetWindowAttribute(hwnd, 35, ref capColor, sizeof(int));
        };

        _diskReadIdx = _diskPdh.Add(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
        _diskWriteIdx = _diskPdh.Add(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        _diskIdleIdx = _diskPdh.Add(@"\PhysicalDisk(*)\% Idle Time");
        _lastHistStamp = Stopwatch.GetTimestamp();

        int cores = Math.Max(1, Environment.ProcessorCount);
        _coreHists = new Queue<double>[cores];
        for (int i = 0; i < cores; i++) _coreHists[i] = new Queue<double>();

        (_cpuName, _cpuMhz) = ReadCpuSpecs();

        var root = new Grid { Margin = new Thickness(14, 10, 14, 10) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // top bar
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // summary strip
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // body + panel
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // status bar

        var topBar = BuildTopBar();
        Grid.SetRow(topBar, 0);
        root.Children.Add(topBar);

        _summaryStrip = BuildSummaryStrip();
        Grid.SetRow(_summaryStrip, 1);
        root.Children.Add(_summaryStrip);

        var bodySplit = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        bodySplit.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bodySplit.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var bodyHost = new Grid();
        _panes[TabKind.Proses] = BuildProsesPane();
        _panes[TabKind.Performa] = BuildPerformaPane();
        _panes[TabKind.Layanan] = BuildLayananPane();
        _panes[TabKind.Startup] = BuildStartupPane();
        _panes[TabKind.Koneksi] = BuildKoneksiPane();
        _panes[TabKind.Riwayat] = BuildRiwayatPane();
        _panes[TabKind.Komponen] = BuildKomponenPane();

        foreach (var p in _panes.Values)
        {
            p.Visibility = Visibility.Collapsed;
            bodyHost.Children.Add(p);
        }
        Grid.SetColumn(bodyHost, 0);
        bodySplit.Children.Add(bodyHost);

        var sidePanel = BuildSidePanel();
        Grid.SetColumn(sidePanel, 1);
        bodySplit.Children.Add(sidePanel);

        Grid.SetRow(bodySplit, 2);
        root.Children.Add(bodySplit);

        var statusBar = BuildStatusBar();
        Grid.SetRow(statusBar, 3);
        root.Children.Add(statusBar);

        Content = root;

        PreviewKeyDown += OnWindowPreviewKeyDown;
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized)
            {
                _timer.Stop();
                _connTimer.Stop();
            }
            else if (IsLoaded && !_paused)
            {
                _timer.Start();
                if (_activeTab == TabKind.Koneksi) _connTimer.Start();
            }
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _connTimer.Stop();
            _closed = true;
            if (!_sampling) Release();
            _cur = null;
        };

        _timer.Tick += async (_, _) => await SampleTickAsync();
        SwitchTab(TabKind.Proses);
        UpdateViewToggleStyles();

        Loaded += async (_, _) =>
        {
            _ = LoadMachineSpecAsync();
            await SampleTickAsync();
            if (!_paused) _timer.Start();
        };
    }

    static TextBox MakeInputBox() => new()
    {
        Background = Brushes.Transparent,
        Foreground = UI.Fg,
        CaretBrush = UI.Fg,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(28, 5, 8, 5),
        FontSize = 12,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    UIElement BuildTopBar()
    {
        var bar = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Left: text-only tabs with a short centered accent bar on the active tab
        var tabPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (kind, label) in new[]
        {
            (TabKind.Proses, "Proses"),
            (TabKind.Performa, "Performa"),
            (TabKind.Layanan, "Layanan"),
            (TabKind.Startup, "Startup"),
            (TabKind.Koneksi, "Koneksi"),
            (TabKind.Riwayat, "Riwayat"),
            (TabKind.Komponen, "Komponen"),
        })
        {
            var k = kind;
            var txt = UI.T(label, 12.5, UI.Dim, true);
            var underline = new Border
            {
                Width = 20,
                Height = 2.5,
                CornerRadius = new CornerRadius(1.25),
                Background = UI.Accent,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Hidden,
            };
            var stack = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(txt);
            stack.Children.Add(underline);
            var wrap = new Border
            {
                Child = stack,
                Padding = new Thickness(10, 6, 10, 3),
                Margin = new Thickness(0, 0, 4, 0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
            };
            wrap.MouseLeftButtonUp += (_, e) => { e.Handled = true; SwitchTab(k); };
            _tabBtns[k] = (wrap, txt, underline);
            tabPanel.Children.Add(wrap);
        }
        Grid.SetColumn(tabPanel, 0);
        bar.Children.Add(tabPanel);

        // Center: search box with icon and hint inside a rounded WinCard border
        var searchBorder = new Border
        {
            MaxWidth = 340,
            MinWidth = 200,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(16, 0, 16, 0),
            Background = UI.WinCard,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
        };
        var searchWrap = new Grid();
        var searchIcon = UI.Icon("\uE721", 12, UI.Dim);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.Margin = new Thickness(9, 0, 0, 0);
        searchIcon.IsHitTestVisible = false;

        _searchHint.Margin = new Thickness(28, 0, 8, 0);
        _searchHint.IsHitTestVisible = false;
        _searchBox.TextChanged += (_, _) =>
        {
            _searchHint.Visibility = string.IsNullOrEmpty(_searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            OnSearchChanged();
        };
        searchWrap.Children.Add(_searchBox);
        searchWrap.Children.Add(searchIcon);
        searchWrap.Children.Add(_searchHint);
        searchBorder.Child = searchWrap;
        Grid.SetColumn(searchBorder, 1);
        bar.Children.Add(searchBorder);

        // Right: view switch + privacy + side panel + find window + more
        var rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        _viewSegWrap = new Border
        {
            Background = UI.WinCard,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 6, 0),
        };
        var segPanel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (mode, glyph, tip) in new[]
        {
            (ProcViewMode.Group, "\uF168", "Tampilan grup"),
            (ProcViewMode.Tree, "\uE8FD", "Tampilan pohon"),
            (ProcViewMode.List, "\uE8BC", "Tampilan daftar"),
        })
        {
            var m = mode;
            var btn = UI.Btn(UI.Icon(glyph, 13, UI.Fg), () => SetViewMode(m), Brushes.Transparent, 4, new Thickness(7, 4, 7, 4));
            btn.ToolTip = L.T(tip);
            _viewBtns[m] = btn;
            segPanel.Children.Add(btn);
        }
        _viewSegWrap.Child = segPanel;
        rightTools.Children.Add(_viewSegWrap);

        _privacyBtn = UI.Btn(UI.Icon("\uED1A", 13, UI.Fg), TogglePrivacy, UI.WinCard, 6, new Thickness(8, 5, 8, 5));
        _privacyBtn.BorderBrush = UI.WinSep;
        _privacyBtn.ToolTip = L.T("Mode privasi (samarkan pengguna, path, perintah, IP)");
        _privacyBtn.Margin = new Thickness(0, 0, 5, 0);
        rightTools.Children.Add(_privacyBtn);

        _panelToggleBtn = UI.Btn(UI.Icon("\uE90D", 13, UI.Fg), ToggleSidePanel, UI.AccentBg, 6, new Thickness(8, 5, 8, 5));
        _panelToggleBtn.BorderBrush = UI.WinSep;
        _panelToggleBtn.ToolTip = L.T("Tampilkan/sembunyikan panel detail");
        _panelToggleBtn.Margin = new Thickness(0, 0, 5, 0);
        rightTools.Children.Add(_panelToggleBtn);

        _findWinBtn = new Border
        {
            Background = UI.WinCard,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 5, 0),
            Cursor = Cursors.Hand,
            ToolTip = L.T("Cari jendela (tahan dan seret ke jendela target)"),
            Child = UI.Icon("\uE81D", 13, UI.Fg),
        };
        _findWinBtn.MouseLeftButtonDown += OnFindWinDown;
        _findWinBtn.MouseLeftButtonUp += OnFindWinUp;
        _findWinBtn.LostMouseCapture += (_, _) =>
        {
            _findingWindow = false;
            _findWinBtn.Background = UI.WinCard;
            Mouse.OverrideCursor = null;
        };
        rightTools.Children.Add(_findWinBtn);

        var moreMenu = BuildMoreMenu();
        Border moreBtn = null;
        moreBtn = UI.Btn(UI.Icon("\uE712", 13, UI.Fg), () =>
        {
            moreMenu.PlacementTarget = moreBtn;
            moreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            moreMenu.IsOpen = true;
        }, UI.WinCard, 6, new Thickness(8, 5, 8, 5));
        moreBtn.BorderBrush = UI.WinSep;
        moreBtn.ToolTip = L.T("Menu lainnya");
        rightTools.Children.Add(moreBtn);

        Grid.SetColumn(rightTools, 2);
        bar.Children.Add(rightTools);

        return bar;
    }

    ContextMenu BuildMoreMenu()
    {
        var cm = new ContextMenu();
        var mRun = new MenuItem { Header = L.T("Jalankan tugas baru") };
        var mPort = new MenuItem { Header = L.T("Port & kunci file") };
        var mRefresh = new MenuItem { Header = L.T("Segarkan sekarang"), InputGestureText = "F5" };
        var mTop = new MenuItem { Header = L.T("Selalu di atas"), IsCheckable = true };
        var mCsv = new MenuItem { Header = L.T("Ekspor daftar proses (CSV)") };

        mRun.Click += (_, _) => ShowRunNewTaskDialog();
        mPort.Click += (_, _) => PortLockWindow.Show();
        mRefresh.Click += async (_, _) => await SampleTickAsync();
        mTop.Click += (_, _) => Topmost = mTop.IsChecked;
        mCsv.Click += (_, _) => ExportProcessesCsv();

        cm.Opened += (_, _) => mTop.IsChecked = Topmost;

        cm.Items.Add(mRun);
        cm.Items.Add(mPort);
        cm.Items.Add(new Separator());
        cm.Items.Add(mRefresh);
        cm.Items.Add(mTop);
        cm.Items.Add(new Separator());
        cm.Items.Add(mCsv);
        return cm;
    }

    Border BuildSummaryStrip()
    {
        var g = new Grid();
        for (int i = 0; i < 5; i++)
        {
            if (i > 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var defs = new[]
        {
            (PerfDev.Cpu, "CPU", ColCpu),
            (PerfDev.Mem, "Memori", ColMem),
            (PerfDev.Disk, "Disk", ColDisk),
            (PerfDev.Net, "Jaringan", ColNet),
            (PerfDev.Gpu, "GPU", ColGpu),
        };

        for (int i = 0; i < defs.Length; i++)
        {
            if (i > 0)
            {
                var sep = new Border { Background = UI.WinSep, Width = 1, VerticalAlignment = VerticalAlignment.Stretch };
                Grid.SetColumn(sep, i * 2 - 1);
                g.Children.Add(sep);
            }

            var (dev, label, col) = defs[i];
            var dotBrush = new SolidColorBrush(col); dotBrush.Freeze();

            var colGrid = new Grid();
            colGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            colGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(66) });

            // Top row: dot + label on left, chart max on right
            var topRow = new DockPanel { Margin = new Thickness(12, 8, 12, 4) };
            var maxTxt = UI.T("100%", 10, UI.Dim);
            Typography.SetNumeralAlignment(maxTxt, FontNumeralAlignment.Tabular);
            DockPanel.SetDock(maxTxt, Dock.Right);
            topRow.Children.Add(maxTxt);

            var lblStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            lblStack.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = dotBrush, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            lblStack.Children.Add(UI.T(label, 11, UI.Dim, true));
            topRow.Children.Add(lblStack);
            Grid.SetRow(topRow, 0);
            colGrid.Children.Add(topRow);

            // Background full-width area sparkline with top 100% line and full-width baseline
            var spark = new SparklineControl(showBounds: true);
            Grid.SetRow(spark, 1);
            colGrid.Children.Add(spark);

            // Foreground text overlay: large light value + unit and subline
            var textOverlay = new StackPanel { Margin = new Thickness(12, 4, 12, 8), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            var valStack = new StackPanel { Orientation = Orientation.Horizontal };
            var valTxt = UI.T("—", 26, UI.Fg);
            valTxt.FontWeight = FontWeights.Light;
            Typography.SetNumeralAlignment(valTxt, FontNumeralAlignment.Tabular);
            var unitTxt = UI.T("", 11, UI.Dim);
            unitTxt.Margin = new Thickness(4, 0, 0, 4);
            unitTxt.VerticalAlignment = VerticalAlignment.Bottom;
            valStack.Children.Add(valTxt);
            valStack.Children.Add(unitTxt);
            textOverlay.Children.Add(valStack);

            var subTxt = UI.T("", 10.5, UI.Dim);
            Typography.SetNumeralAlignment(subTxt, FontNumeralAlignment.Tabular);
            subTxt.Margin = new Thickness(0, 2, 0, 0);
            textOverlay.Children.Add(subTxt);

            Grid.SetRow(textOverlay, 1);
            colGrid.Children.Add(textOverlay);

            _sumCards[dev] = new SummaryCardRefs
            {
                MaxTxt = maxTxt,
                ValTxt = valTxt,
                UnitTxt = unitTxt,
                SubTxt = subTxt,
                Spark = spark,
            };

            var d = dev;
            var colBtn = UI.Btn(colGrid, () =>
            {
                _activeDev = d;
                SwitchTab(TabKind.Performa);
            }, Brushes.Transparent, 0, new Thickness(0));
            colBtn.BorderThickness = new Thickness(0);
            Grid.SetColumn(colBtn, i * 2);
            g.Children.Add(colBtn);
        }

        return new Border
        {
            Background = UI.WinCard,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = g,
        };
    }

    UIElement BuildStatusBar()
    {
        var g = UI.Cols(-1, 0);

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _sysStatusTxt.Margin = new Thickness(2, 0, 12, 0);
        Typography.SetNumeralAlignment(_sysStatusTxt, FontNumeralAlignment.Tabular);
        left.Children.Add(_sysStatusTxt);
        left.Children.Add(_actionStatusTxt);
        g.Children.Add(left.At(0, 0));

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var intWrap = new Border
        {
            Background = UI.WinCard,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 6, 0),
        };
        var intStack = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var sec in new[] { 0.5, 1.5, 3.0, 5.0 })
        {
            var s = sec;
            var lbl = UI.T($"{s:0.#}s", 10.5, UI.Dim);
            Typography.SetNumeralAlignment(lbl, FontNumeralAlignment.Tabular);
            var b = UI.Btn(lbl, () => SetRefreshInterval(s), Brushes.Transparent, 4, new Thickness(6, 2, 6, 2));
            b.ToolTip = L.F("Interval segarkan {0:0.#} detik", s);
            _intervalBtns[s] = b;
            intStack.Children.Add(b);
        }
        intWrap.Child = intStack;
        right.Children.Add(intWrap);
        UpdateIntervalStyles();

        _pauseIcon = UI.Icon("\uE769", 11, UI.Fg);
        _pauseBtn = UI.Btn(_pauseIcon, TogglePause, UI.WinCard, 6, new Thickness(7, 4, 7, 4));
        _pauseBtn.BorderBrush = UI.WinSep;
        _pauseBtn.ToolTip = L.T("Jeda pembaruan");
        _pauseBtn.Margin = new Thickness(0, 0, 8, 0);
        right.Children.Add(_pauseBtn);

        var privTxt = UI.T(_isAdmin ? "Administrator" : "Standar", 10.5, _isAdmin ? UI.Accent : UI.Dim, true);
        right.Children.Add(privTxt);

        g.Children.Add(right.At(0, 1));
        return g;
    }

    void SwitchTab(TabKind tab)
    {
        _activeTab = tab;
        foreach (var (k, (_, txt, bar)) in _tabBtns)
        {
            bool active = k == tab;
            txt.Foreground = active ? UI.Fg : UI.Dim;
            bar.Visibility = active ? Visibility.Visible : Visibility.Hidden;
        }
        foreach (var (k, p) in _panes) p.Visibility = k == tab ? Visibility.Visible : Visibility.Collapsed;

        bool isProc = tab == TabKind.Proses;
        if (_summaryStrip != null)
            _summaryStrip.Visibility = isProc ? Visibility.Visible : Visibility.Collapsed;
        if (_viewSegWrap != null)
            _viewSegWrap.Visibility = isProc ? Visibility.Visible : Visibility.Collapsed;
        if (_panelToggleBtn != null)
            _panelToggleBtn.Visibility = isProc ? Visibility.Visible : Visibility.Collapsed;

        bool hasSearch = tab != TabKind.Performa && tab != TabKind.Komponen;
        _searchBox.IsEnabled = hasSearch;
        _searchBox.Opacity = hasSearch ? 1.0 : 0.45;

        if (_sidePanel != null)
            _sidePanel.Visibility = _panelVisible && isProc ? Visibility.Visible : Visibility.Collapsed;

        if (tab == TabKind.Koneksi && !_paused && WindowState != WindowState.Minimized) _connTimer.Start();
        else _connTimer.Stop();

        if (tab == TabKind.Performa) RenderPerforma();
        else if (tab == TabKind.Layanan && !_svcLoaded) _ = LoadServicesAsync();
        else if (tab == TabKind.Startup && !_startupLoaded) _ = LoadStartupAsync();
        else if (tab == TabKind.Koneksi && !_connLoaded) _ = LoadConnectionsAsync();
        else if (tab == TabKind.Riwayat) RenderHistory();
        else if (tab == TabKind.Komponen) RenderKomponen();
        OnSearchChanged();
        UpdateSidePanel();
    }

    void SetViewMode(ProcViewMode mode)
    {
        _viewMode = mode;
        UpdateViewToggleStyles();
        if (_activeTab != TabKind.Proses) SwitchTab(TabKind.Proses);
        else SyncProsesList(forceStructure: true);
    }

    void UpdateViewToggleStyles()
    {
        foreach (var (m, btn) in _viewBtns)
            btn.Background = m == _viewMode ? UI.AccentBg : Brushes.Transparent;
    }

    void TogglePrivacy()
    {
        _privacyMode = !_privacyMode;
        _privacyBtn.Background = _privacyMode ? UI.AccentBg : UI.WinCard;
        RenderMachinePanel();
        UpdateSidePanel();
        if (_activeTab == TabKind.Startup && _startupLoaded) RenderStartup();
        if (_activeTab == TabKind.Koneksi && _connLoaded) RenderConnections();
        if (_activeTab == TabKind.Komponen && _machineSpec != null) RenderKomponen();
    }

    void ToggleSidePanel()
    {
        _panelVisible = !_panelVisible;
        _panelToggleBtn.Background = _panelVisible ? UI.AccentBg : UI.WinCard;
        if (_sidePanel != null)
            _sidePanel.Visibility = _panelVisible && _activeTab == TabKind.Proses ? Visibility.Visible : Visibility.Collapsed;
        UpdateSidePanel();
    }

    void SetRefreshInterval(double sec)
    {
        _intervalSec = sec;
        _timer.Interval = TimeSpan.FromSeconds(sec);
        UpdateIntervalStyles();
    }

    void UpdateIntervalStyles()
    {
        foreach (var (s, b) in _intervalBtns)
            b.Background = Math.Abs(s - _intervalSec) < 0.01 ? UI.AccentBg : Brushes.Transparent;
    }

    void TogglePause()
    {
        _paused = !_paused;
        _pauseIcon.Text = _paused ? "\uE768" : "\uE769";
        _pauseBtn.Background = _paused ? UI.AccentBg : UI.WinCard;
        _pauseBtn.ToolTip = L.T(_paused ? "Lanjutkan pembaruan" : "Jeda pembaruan");
        if (_paused)
        {
            _timer.Stop();
            _connTimer.Stop();
        }
        else if (WindowState != WindowState.Minimized)
        {
            _timer.Start();
            if (_activeTab == TabKind.Koneksi) _connTimer.Start();
        }
    }

    void OnFindWinDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _findingWindow = true;
        _findWinBtn.Background = UI.AccentBg;
        _findWinBtn.CaptureMouse();
        Mouse.OverrideCursor = Cursors.Cross;
    }

    void OnFindWinUp(object sender, MouseButtonEventArgs e)
    {
        if (!_findingWindow) return;
        e.Handled = true;
        _findingWindow = false;
        _findWinBtn.ReleaseMouseCapture();
        _findWinBtn.Background = UI.WinCard;
        Mouse.OverrideCursor = null;

        int pid = ProcDetail.PidUnderCursor();
        if (pid > 0) SelectProcessByPid(pid);
    }

    void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (_activeTab != TabKind.Performa && _activeTab != TabKind.Komponen)
            {
                _searchBox.Focus();
                _searchBox.SelectAll();
                e.Handled = true;
            }
        }
        else if (e.Key == Key.F5)
        {
            e.Handled = true;
            _ = SampleTickAsync();
        }
        else if (e.Key == Key.Escape && (_searchBox.IsFocused || !string.IsNullOrEmpty(_searchBox.Text)))
        {
            _searchBox.Clear();
            if (_searchBox.IsFocused) Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    void OnSearchChanged()
    {
        if (_activeTab == TabKind.Proses) SyncProsesList(forceStructure: true);
        else if (_activeTab == TabKind.Layanan) RenderServices();
        else if (_activeTab == TabKind.Startup) RenderStartup();
        else if (_activeTab == TabKind.Koneksi) RenderConnections();
        else if (_activeTab == TabKind.Riwayat) RenderHistory();
    }

    void SetActionStatus(string msg, bool? ok = null)
    {
        _actionStatusTxt.Text = L.T(msg ?? "");
        _actionStatusTxt.Foreground = ok == true ? UI.Good : ok == false ? UI.Bad : UI.Dim;
        _actionStatusUntil = DateTime.UtcNow.AddSeconds(6);
    }

    void ShowRunNewTaskDialog()
    {
        var dlg = new Window
        {
            Title = L.T("Jalankan tugas baru"),
            Width = 420,
            Height = 148,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = UI.WinBg,
            Foreground = UI.Fg,
        };
        dlg.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(dlg).Handle;
            int on = 1;
            DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));
            int capColor = 0x00100E0D;
            DwmSetWindowAttribute(hwnd, 35, ref capColor, sizeof(int));
        };

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(UI.T("Ketik perintah atau path lalu tekan Enter", 11.5, UI.Dim));

        var box = new TextBox
        {
            Background = UI.WinCard,
            Foreground = UI.Fg,
            CaretBrush = UI.Fg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12,
            Margin = new Thickness(0, 8, 0, 12),
        };
        root.Children.Add(box);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        void Submit()
        {
            string raw = box.Text.Trim();
            if (string.IsNullOrEmpty(raw)) return;
            try
            {
                if (File.Exists(raw) || Directory.Exists(raw) || (Uri.TryCreate(raw, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")))
                    Process.Start(new ProcessStartInfo(raw) { UseShellExecute = true });
                else
                {
                    var (file, args) = SplitCommand(raw);
                    Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
                }
                SetActionStatus(L.F("Menjalankan {0}", raw), true);
                dlg.Close();
            }
            catch (Exception ex)
            {
                SetActionStatus(ex.Message, false);
            }
        }

        var cancelBtn = UI.Btn(UI.T("Batal", 11.5, UI.Fg), () => dlg.Close(), UI.WinCard, 6, new Thickness(12, 5, 12, 5));
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        var okBtn = UI.Btn(UI.T("Jalankan", 11.5, UI.Fg, true), Submit, UI.AccentBg, 6, new Thickness(14, 5, 14, 5));
        btns.Children.Add(cancelBtn);
        btns.Children.Add(okBtn);
        root.Children.Add(btns);

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Submit(); }
            else if (e.Key == Key.Escape) { e.Handled = true; dlg.Close(); }
        };

        dlg.Content = root;
        dlg.Loaded += (_, _) => box.Focus();
        dlg.ShowDialog();
    }

    static (string File, string Args) SplitCommand(string raw)
    {
        if (raw.StartsWith('"'))
        {
            int end = raw.IndexOf('"', 1);
            if (end > 1) return (raw[1..end], raw[(end + 1)..].TrimStart());
        }
        int sp = raw.IndexOf(' ');
        return sp > 0 ? (raw[..sp], raw[(sp + 1)..].TrimStart()) : (raw, "");
    }

    void ExportProcessesCsv()
    {
        var sfd = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"processes-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
        };
        if (sfd.ShowDialog(this) != true) return;

        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("Name,PID,ParentPID,CPU_Pct,Memory_Bytes,DiskRead_Bps,DiskWrite_Bps,GPU_Pct,Threads,Handles,Suspended,Path");
            foreach (var p in _lastProcs)
            {
                string path = _privacyMode ? MaskPath(p.Path) : p.Path;
                sb.Append(CsvQuote(p.Name)).Append(',')
                  .Append(p.Pid).Append(',')
                  .Append(p.ParentPid).Append(',')
                  .Append(p.Cpu.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.MemBytes).Append(',')
                  .Append(p.DiskReadBps.ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.DiskWriteBps.ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Gpu.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                  .Append(p.Threads).Append(',')
                  .Append(p.Handles).Append(',')
                  .Append(p.Suspended ? "true" : "false").Append(',')
                  .AppendLine(CsvQuote(path));
            }
            File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
            SetActionStatus(L.T("Daftar proses diekspor."), true);
        }
        catch (Exception ex)
        {
            SetActionStatus(ex.Message, false);
        }
    }

    static string CsvQuote(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    static string MaskPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        string file = System.IO.Path.GetFileName(path);
        return string.IsNullOrEmpty(file) ? "***" : "***\\" + file;
    }

    static string MaskCommandLine(string cmd) => string.IsNullOrEmpty(cmd) ? "" : "***";

    static string MaskIp(string ip) =>
        string.IsNullOrEmpty(ip) ? "" : Regex.Replace(ip, @"\d+\.\d+\.\d+\.\d+|[0-9a-fA-F:]{4,}", "***.***.***.***");

    // =========================================================================
    // Sampling loop (always runs while window is open and not minimized)
    // =========================================================================
    void Release()
    {
        _sampler.Dispose();
        _diskPdh.Dispose();
        _sysInfo.Dispose();
        _sysMon.Dispose();
    }

    async Task SampleTickAsync()
    {
        if (_sampling || _closed) return;
        _sampling = true;
        bool wantPing = _activeTab == TabKind.Performa && _activeDev == PerfDev.Net;
        bool wantCores = _activeTab == TabKind.Performa && _activeDev == PerfDev.Cpu && _perCore;
        bool wantWindows = _activeTab == TabKind.Proses && _viewMode == ProcViewMode.Group;

        try
        {
            var res = await Task.Run(async () =>
            {
                var procs = _sampler.Sample();
                _sysMon.Sample();
                await _sysMon.SampleSlowAsync();
                if (wantPing) await _sysMon.SamplePingAsync();
                var live = _sysInfo.Live();
                foreach (var p in procs) AppInfo.Get(p.Name, p.Path);
                var cores = wantCores ? SampleCores() : null;
                var winPids = wantWindows ? ProcDetail.WindowedPids() : null;
                var (dr, dw, diskByKey, diskActiveByKey) = SampleDisk();
                return (procs, live, cores, winPids, dr, dw, diskByKey, diskActiveByKey);
            });

            if (_closed || !IsLoaded) return;

            long nowStamp = Stopwatch.GetTimestamp();
            double dt = _lastHistStamp > 0 ? (double)(nowStamp - _lastHistStamp) / Stopwatch.Frequency : 0;
            _lastHistStamp = nowStamp;

            _lastProcs = res.procs;
            _liveSys = res.live;
            if (res.cores != null) _coreUtils = res.cores;
            if (res.winPids != null) _windowedPids = res.winPids;
            _procsLoaded = true;
            _diskReadBps = res.dr;
            _diskWriteBps = res.dw;

            UpdateDiskHistories(res.diskByKey);
            UpdatePerfExtraHistories(res.diskActiveByKey);
            UpdateAppHistory(res.procs, dt);
            RecordTimelineSample();

            PushHist(_cpuHist, _sysMon.Cpu * 100.0);
            PushHist(_memHist, _sysMon.MemPct * 100.0);
            PushHist(_diskReadHist, _diskReadBps);
            PushHist(_diskWriteHist, _diskWriteBps);
            PushHist(_diskTotalHist, _diskReadBps + _diskWriteBps);
            PushHist(_netDownHist, _sysMon.NetDownKb);
            PushHist(_netUpHist, _sysMon.NetUpKb);
            PushHist(_netTotalHist, _sysMon.NetDownKb + _sysMon.NetUpKb);
            PushHist(_gpuHist, (_sysMon.GpuUtil ?? 0) * 100.0);

            if (res.cores != null)
            {
                int cn = Math.Min(_coreHists.Length, _coreUtils.Length);
                for (int i = 0; i < cn; i++) PushHist(_coreHists[i], _coreUtils[i] * 100.0);
            }

            UpdateProcHistories(res.procs);
            UpdateSummaryStrip();
            UpdateStatusLine();

            if (_activeTab == TabKind.Proses) SyncProsesList();
            else if (_activeTab == TabKind.Performa) RenderPerforma();
            else if (_activeTab == TabKind.Riwayat) RenderHistory();
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally
        {
            _sampling = false;
            if (_closed) Release();
        }
    }

    void UpdateProcHistories(List<ProcRow> procs)
    {
        var alive = new HashSet<(int, long)>(procs.Count);
        for (int i = 0; i < procs.Count; i++)
        {
            var p = procs[i];
            var key = (p.Pid, p.Started.Ticks);
            alive.Add(key);
            if (!_procHist.TryGetValue(key, out var h))
            {
                h = (new Queue<double>(), new Queue<double>());
                _procHist[key] = h;
            }
            PushHist(h.Cpu, p.Cpu);
            PushHist(h.MemMb, p.MemBytes / 1048576.0);
        }

        if (_procHist.Count > alive.Count + 32)
        {
            var dead = new List<(int, long)>();
            foreach (var k in _procHist.Keys)
                if (!alive.Contains(k)) dead.Add(k);
            foreach (var k in dead) _procHist.Remove(k);
        }
    }

    void UpdateSummaryStrip()
    {
        // CPU
        var cpuCard = _sumCards[PerfDev.Cpu];
        cpuCard.MaxTxt.Text = "100%";
        cpuCard.ValTxt.Text = $"{_sysMon.Cpu * 100.0:0}";
        cpuCard.UnitTxt.Text = "%";
        var cpuSubParts = new List<string>(2);
        if (_liveSys.CpuGHz > 0) cpuSubParts.Add($"{_liveSys.CpuGHz:0.00} GHz");
        if (_sysMon.CpuTemp is { } ct) cpuSubParts.Add($"{ct:0}°C");
        cpuCard.SubTxt.Text = cpuSubParts.Count > 0 ? string.Join(" · ", cpuSubParts) : "";
        cpuCard.Spark.SetSeries(_cpuHist, 100, ColCpu);

        // Memori
        var memCard = _sumCards[PerfDev.Mem];
        memCard.MaxTxt.Text = "100%";
        memCard.ValTxt.Text = $"{_sysMon.MemUsedGb:0.0}";
        memCard.UnitTxt.Text = $"/ {_sysMon.MemTotalGb:0.0} GB";
        memCard.SubTxt.Text = $"{_sysMon.MemPct * 100.0:0}%";
        memCard.Spark.SetSeries(_memHist, 100, ColMem);

        // Disk
        var diskCard = _sumCards[PerfDev.Disk];
        double dTotal = _diskReadBps + _diskWriteBps;
        double dMax = Math.Max(1024 * 1024, MaxOf(_diskTotalHist) * 1.15);
        diskCard.MaxTxt.Text = FmtRate(dMax);
        var (dNum, dUnit) = SplitRate(dTotal);
        diskCard.ValTxt.Text = dNum;
        diskCard.UnitTxt.Text = dUnit;
        diskCard.SubTxt.Text = L.F("Aktif {0:0}%", _liveSys.DiskActivePct);
        diskCard.Spark.SetSeries(_diskTotalHist, dMax, ColDisk);

        // Jaringan
        var netCard = _sumCards[PerfDev.Net];
        double nTotal = _sysMon.NetDownKb + _sysMon.NetUpKb;
        double nMax = Math.Max(100, MaxOf(_netTotalHist) * 1.15);
        netCard.MaxTxt.Text = FmtKb(nMax);
        var (nNum, nUnit) = SplitKb(nTotal);
        netCard.ValTxt.Text = nNum;
        netCard.UnitTxt.Text = nUnit;
        netCard.SubTxt.Text = $"↓ {FmtKb(_sysMon.NetDownKb)} · ↑ {FmtKb(_sysMon.NetUpKb)}";
        netCard.Spark.SetSeries(_netTotalHist, nMax, ColNet);

        // GPU
        var gpuCard = _sumCards[PerfDev.Gpu];
        if (_sysMon.GpuUtil is { } gu)
        {
            gpuCard.MaxTxt.Text = "100%";
            gpuCard.ValTxt.Text = $"{gu * 100.0:0}";
            gpuCard.UnitTxt.Text = "%";
            var gpuParts = new List<string>(2);
            if (_sysMon.GpuTemp is { } gt) gpuParts.Add($"{gt:0}°C");
            if (_sysMon.GpuPower is { } gp) gpuParts.Add($"{gp:0.0} W");
            gpuCard.SubTxt.Text = gpuParts.Count > 0 ? string.Join(" · ", gpuParts) : "";
            gpuCard.Spark.SetSeries(_gpuHist, 100, ColGpu);
        }
        else
        {
            gpuCard.MaxTxt.Text = "";
            gpuCard.ValTxt.Text = "—";
            gpuCard.UnitTxt.Text = "";
            gpuCard.SubTxt.Text = L.T("Tidak tersedia");
            gpuCard.Spark.SetSeries(null, 100, ColGpu);
        }
    }

    static (string Num, string Unit) SplitRate(double bps) => bps >= 1048576
        ? ($"{bps / 1048576.0:0.0}", "MB/s")
        : bps >= 1024 ? ($"{bps / 1024.0:0}", "KB/s")
        : ($"{bps:0}", "B/s");

    static (string Num, string Unit) SplitKb(double kb) => kb >= 1024
        ? ($"{kb / 1024.0:0.0}", "MB/s")
        : ($"{kb:0}", "KB/s");

    double[] SampleCores()
    {
        int n = Environment.ProcessorCount;
        int sz = Marshal.SizeOf<Native.ProcPerf>();
        var buf = Marshal.AllocHGlobal(n * sz);
        var result = new double[n];
        try
        {
            if (Native.NtQuerySystemInformation(8, buf, n * sz, out _) != 0) return result;
            var cur = new Native.ProcPerf[n];
            for (int i = 0; i < n; i++) cur[i] = Marshal.PtrToStructure<Native.ProcPerf>(buf + i * sz);
            if (_prevCores != null && _prevCores.Length == n)
            {
                for (int i = 0; i < n; i++)
                {
                    double idle = cur[i].Idle - _prevCores[i].Idle;
                    double total = (cur[i].Kernel + cur[i].User) - (_prevCores[i].Kernel + _prevCores[i].User);
                    result[i] = total > 0 ? Math.Clamp((total - idle) / total, 0, 1) : 0;
                }
            }
            _prevCores = cur;
        }
        finally { Marshal.FreeHGlobal(buf); }
        return result;
    }

    void UpdateDiskHistories(Dictionary<string, (double R, double W)> diskByKey)
    {
        if (diskByKey == null || diskByKey.Count == 0) return;

        foreach (var k in diskByKey.Keys)
        {
            if (!_diskReadByKey.ContainsKey(k))
            {
                _diskKeys.Add(k);
                _diskReadByKey[k] = new Queue<double>();
                _diskWriteByKey[k] = new Queue<double>();
                _diskTotalByKey[k] = new Queue<double>();
            }
        }
        _diskKeys.Sort(StringComparer.OrdinalIgnoreCase);

        foreach (var (k, (r, w)) in diskByKey)
        {
            _diskRatesByKey[k] = (r, w);
            PushHist(_diskReadByKey[k], r);
            PushHist(_diskWriteByKey[k], w);
            PushHist(_diskTotalByKey[k], r + w);
        }
    }

    (double ReadBps, double WriteBps, Dictionary<string, (double R, double W)> ByKey, Dictionary<string, double> ActiveByKey) SampleDisk()
    {
        var byKey = new Dictionary<string, (double R, double W)>(StringComparer.OrdinalIgnoreCase);
        var activeByKey = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (!_diskPdh.Collect()) return (0, 0, byKey, activeByKey);
        double totalR = 0, totalW = 0;
        foreach (var (name, v) in _diskPdh.Read(_diskReadIdx))
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0) continue;
            if (string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase)) totalR += v;
            else
            {
                byKey.TryGetValue(name, out var cur);
                byKey[name] = (cur.R + v, cur.W);
            }
        }
        foreach (var (name, v) in _diskPdh.Read(_diskWriteIdx))
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0) continue;
            if (string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase)) totalW += v;
            else
            {
                byKey.TryGetValue(name, out var cur);
                byKey[name] = (cur.R, cur.W + v);
            }
        }
        if (_diskIdleIdx >= 0)
        {
            foreach (var (name, v) in _diskPdh.Read(_diskIdleIdx))
            {
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                if (!string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase))
                    activeByKey[name] = Math.Clamp(100.0 - v, 0.0, 100.0);
            }
        }
        return (totalR, totalW, byKey, activeByKey);
    }

    static void PushHist(Queue<double> q, double val)
    {
        q.Enqueue(val);
        while (q.Count > HistLen) q.Dequeue();
    }

    void UpdateStatusLine()
    {
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        string fmt = L.T("Thread {0:N0} · Handle {1:N0} · Cache {2} · Paged pool {3} · Aktif {4}");
        string[] vals =
        {
            $"{_liveSys.Threads:N0}",
            $"{_liveSys.Handles:N0}",
            FmtMem(_liveSys.CachedBytes),
            FmtMem(_liveSys.PagedPoolBytes),
            UI.Span(up),
        };

        _sysStatusTxt.Inlines.Clear();
        int pos = 0;
        foreach (Match m in Regex.Matches(fmt, @"\{(\d+)(?::[^}]*)?\}"))
        {
            if (m.Index > pos)
                _sysStatusTxt.Inlines.Add(new Run(fmt[pos..m.Index]) { Foreground = UI.Dim });
            if (int.TryParse(m.Groups[1].Value, out int idx) && idx >= 0 && idx < vals.Length)
                _sysStatusTxt.Inlines.Add(new Run(vals[idx]) { Foreground = UI.Fg });
            pos = m.Index + m.Length;
        }
        if (pos < fmt.Length)
            _sysStatusTxt.Inlines.Add(new Run(fmt[pos..]) { Foreground = UI.Dim });

        if (!string.IsNullOrEmpty(_actionStatusTxt.Text) && DateTime.UtcNow > _actionStatusUntil)
            _actionStatusTxt.Text = "";
    }
}
