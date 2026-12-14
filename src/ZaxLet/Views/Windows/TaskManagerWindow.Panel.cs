using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{
    Border _sidePanel;
    Grid _panelHost;

    // Machine view
    ScrollViewer _panelMachineView;
    StackPanel _panelMachineList;

    // Single process view
    ScrollViewer _panelProcView;
    Image _pIcon;
    TextBlock _pTitle, _pExe, _pCpuVal, _pMemVal;
    Border _pEndBtn, _pSuspBtn, _pLocBtn;
    TextBlock _pSuspBtnTxt;
    SparklineControl _pCpuSpark, _pMemSpark;
    TextBlock _pPid, _pUser, _pElevated, _pPriority, _pStarted, _pRunning, _pThreads, _pHandles, _pCompany, _pVersion;
    TextBlock _pParentLink;
    TextBox _pPathBox, _pCmdBox;
    int _pParentPid;
    int _lastDetailPid = -1;
    long _lastDetailStartedTicks;
    ProcInfo _lastDetailInfo;
    int _detailGen;

    // Group / multi-select view
    Grid _panelGroupView;
    TextBlock _gTitle, _gSub, _gTotals;
    StackPanel _gMembersPanel;

    Border BuildSidePanel()
    {
        _panelHost = new Grid();

        BuildMachinePanelView();
        BuildSingleProcPanelView();
        BuildGroupPanelView();

        _panelHost.Children.Add(_panelMachineView);
        _panelHost.Children.Add(_panelProcView);
        _panelHost.Children.Add(_panelGroupView);

        _sidePanel = new Border
        {
            Width = 300,
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(10),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            Margin = new Thickness(10, 0, 0, 0),
            Child = _panelHost,
        };
        return _sidePanel;
    }

    void BuildMachinePanelView()
    {
        var root = new StackPanel();
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var copyBtn = UI.Btn(UI.T("Salin semua", 11, UI.Fg, true), CopyMachineSpecs, UI.WinBg, 6, new Thickness(8, 4, 8, 4));
        DockPanel.SetDock(copyBtn, Dock.Right);
        hdr.Children.Add(copyBtn);
        hdr.Children.Add(UI.T("Komputer ini", 13.5, UI.Fg, true));
        root.Children.Add(hdr);

        _panelMachineList = new StackPanel();
        _panelMachineList.Children.Add(UI.T("Memuat info sistem…", 11.5, UI.Dim));
        root.Children.Add(_panelMachineList);

        _panelMachineView = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root,
        };
    }

    void BuildSingleProcPanelView()
    {
        var root = new StackPanel();

        // Header: icon + names
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _pIcon = new Image { Width = 28, Height = 28, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_pIcon, Dock.Left);
        hdr.Children.Add(_pIcon);

        var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _pTitle = UI.T("", 13.5, UI.Fg, true);
        _pExe = UI.T("", 11, UI.Dim);
        nameStack.Children.Add(_pTitle);
        nameStack.Children.Add(_pExe);
        hdr.Children.Add(nameStack);
        root.Children.Add(hdr);

        // Action buttons
        var btnRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        _pEndBtn = UI.Btn(UI.T("Akhiri", 11, UI.Fg, true), () => RunEndAction(false), UI.BadBg, 6, new Thickness(9, 4, 9, 4));
        _pEndBtn.Margin = new Thickness(0, 0, 6, 4);

        _pSuspBtnTxt = UI.T("Tangguhkan", 11, UI.Fg, true);
        _pSuspBtn = UI.Btn(_pSuspBtnTxt, () =>
        {
            var t = SelectedProcTargets().FirstOrDefault();
            if (t != null) RunSuspendAction(!t.Suspended);
        }, UI.WinBg, 6, new Thickness(9, 4, 9, 4));
        _pSuspBtn.Margin = new Thickness(0, 0, 6, 4);

        _pLocBtn = UI.Btn(UI.T("Buka lokasi", 11, UI.Fg, true), () =>
        {
            var t = SelectedProcTargets().FirstOrDefault();
            if (t != null && !string.IsNullOrEmpty(t.Path))
            {
                try { Process.Start("explorer.exe", $"/select,\"{t.Path}\""); } catch { }
            }
        }, UI.WinBg, 6, new Thickness(9, 4, 9, 4));
        _pLocBtn.Margin = new Thickness(0, 0, 0, 4);

        btnRow.Children.Add(_pEndBtn);
        btnRow.Children.Add(_pSuspBtn);
        btnRow.Children.Add(_pLocBtn);
        root.Children.Add(btnRow);

        // Sparklines (CPU & Memory since window opened)
        var sparkGrid = UI.Cols(-1, 8, -1);
        sparkGrid.Margin = new Thickness(0, 0, 0, 10);
        (_pCpuSpark, _pCpuVal) = MakeMiniSparkCard("CPU", ColCpu);
        (_pMemSpark, _pMemVal) = MakeMiniSparkCard("Memori", ColMem);
        sparkGrid.Children.Add(((Border)_pCpuSpark.Tag).At(0, 0));
        sparkGrid.Children.Add(((Border)_pMemSpark.Tag).At(0, 2));
        root.Children.Add(sparkGrid);

        // Key-value metadata
        var kv = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        kv.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        kv.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _pPid = AddKvRow(kv, "PID");
        _pParentLink = AddKvLinkRow(kv, "Induk", () => { if (_pParentPid > 0) SelectProcessByPid(_pParentPid); });
        _pUser = AddKvRow(kv, "Pengguna");
        _pElevated = AddKvRow(kv, "Hak akses");
        _pPriority = AddKvRow(kv, "Prioritas");
        _pStarted = AddKvRow(kv, "Dimulai");
        _pRunning = AddKvRow(kv, "Waktu berjalan");
        _pThreads = AddKvRow(kv, "Thread");
        _pHandles = AddKvRow(kv, "Handle");
        _pCompany = AddKvRow(kv, "Perusahaan");
        _pVersion = AddKvRow(kv, "Versi");
        root.Children.Add(kv);

        root.Children.Add(UI.T("Path", 10.5, UI.Dim, true));
        _pPathBox = MakeSelectableBox();
        _pPathBox.Margin = new Thickness(0, 2, 0, 8);
        root.Children.Add(_pPathBox);

        root.Children.Add(UI.T("Baris perintah", 10.5, UI.Dim, true));
        _pCmdBox = MakeSelectableBox();
        _pCmdBox.Margin = new Thickness(0, 2, 0, 4);
        root.Children.Add(_pCmdBox);

        _panelProcView = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Visibility = Visibility.Collapsed,
            Content = root,
        };
    }

    static (SparklineControl Spark, TextBlock Val) MakeMiniSparkCard(string label, Color col)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });

        var hdr = new DockPanel();
        var lbl = UI.T(label, 10.5, UI.Dim, true);
        var val = UI.T("0%", 11, UI.Fg, true);
        Typography.SetNumeralAlignment(val, FontNumeralAlignment.Tabular);
        DockPanel.SetDock(val, Dock.Right);
        hdr.Children.Add(val);
        hdr.Children.Add(lbl);
        Grid.SetRow(hdr, 0);
        g.Children.Add(hdr);

        var spark = new SparklineControl { Margin = new Thickness(0, 4, 0, 0) };
        Grid.SetRow(spark, 1);
        g.Children.Add(spark);

        var bd = new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 6, 8, 6),
            Child = g,
        };
        spark.Tag = bd;
        return (spark, val);
    }

    void BuildGroupPanelView()
    {
        _panelGroupView = new Grid { Visibility = Visibility.Collapsed };
        _panelGroupView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _panelGroupView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _panelGroupView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _panelGroupView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _gTitle = UI.T("", 13.5, UI.Fg, true);
        _gSub = UI.T("", 11, UI.Dim);
        _gSub.Margin = new Thickness(0, 2, 0, 8);
        _gTotals = UI.T("", 11.5, UI.Fg);
        Typography.SetNumeralAlignment(_gTotals, FontNumeralAlignment.Tabular);
        _gTotals.TextWrapping = TextWrapping.Wrap;
        _gTotals.Margin = new Thickness(0, 0, 0, 10);

        var hdrStack = new StackPanel();
        hdrStack.Children.Add(_gTitle);
        hdrStack.Children.Add(_gSub);
        Grid.SetRow(hdrStack, 0);
        _panelGroupView.Children.Add(hdrStack);

        Grid.SetRow(_gTotals, 1);
        _panelGroupView.Children.Add(_gTotals);

        var memHdr = UI.T("Anggota", 11, UI.Dim, true);
        memHdr.Margin = new Thickness(0, 0, 0, 4);
        Grid.SetRow(memHdr, 2);
        _panelGroupView.Children.Add(memHdr);

        _gMembersPanel = new StackPanel();
        var sv = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _gMembersPanel,
        };
        Grid.SetRow(sv, 3);
        _panelGroupView.Children.Add(sv);
    }

    static TextBlock AddKvRow(Grid kv, string label)
    {
        int r = kv.RowDefinitions.Count;
        kv.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var k = UI.T(label, 11, UI.Dim);
        k.Margin = new Thickness(0, 3, 6, 3);
        var v = UI.T("—", 11.5, UI.Fg);
        Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
        v.Margin = new Thickness(0, 3, 0, 3);
        Grid.SetRow(k, r); Grid.SetColumn(k, 0);
        Grid.SetRow(v, r); Grid.SetColumn(v, 1);
        kv.Children.Add(k);
        kv.Children.Add(v);
        return v;
    }

    static TextBlock AddKvLinkRow(Grid kv, string label, Action onClick)
    {
        int r = kv.RowDefinitions.Count;
        kv.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var k = UI.T(label, 11, UI.Dim);
        k.Margin = new Thickness(0, 3, 6, 3);
        var v = UI.T("—", 11.5, UI.Accent);
        Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
        v.Margin = new Thickness(0, 3, 0, 3);
        v.Cursor = Cursors.Hand;
        v.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        Grid.SetRow(k, r); Grid.SetColumn(k, 0);
        Grid.SetRow(v, r); Grid.SetColumn(v, 1);
        kv.Children.Add(k);
        kv.Children.Add(v);
        return v;
    }

    static TextBox MakeSelectableBox() => new()
    {
        IsReadOnly = true,
        Background = UI.WinBg,
        Foreground = UI.Dim,
        BorderBrush = UI.WinSep,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(7, 5, 7, 5),
        FontSize = 11,
        TextWrapping = TextWrapping.Wrap,
    };

    void UpdateSidePanel()
    {
        if (!_panelVisible || _sidePanel == null) return;

        var selectedVms = _procList.SelectedItems.OfType<ProcRowVm>().ToList();
        if (_activeTab != TabKind.Proses || selectedVms.Count == 0)
        {
            _panelMachineView.Visibility = Visibility.Visible;
            _panelProcView.Visibility = Visibility.Collapsed;
            _panelGroupView.Visibility = Visibility.Collapsed;
            if (_machineSpec == null && !_machineLoading) _ = LoadMachineSpecAsync();
            return;
        }

        if (selectedVms.Count == 1 && selectedVms[0].Kind == ProcRowKind.Process && selectedVms[0].RawRow is { } row)
        {
            _panelMachineView.Visibility = Visibility.Collapsed;
            _panelProcView.Visibility = Visibility.Visible;
            _panelGroupView.Visibility = Visibility.Collapsed;
            RenderSingleProcPanel(row);
            return;
        }

        _panelMachineView.Visibility = Visibility.Collapsed;
        _panelProcView.Visibility = Visibility.Collapsed;
        _panelGroupView.Visibility = Visibility.Visible;
        RenderGroupPanel(selectedVms);
    }

    async Task LoadMachineSpecAsync()
    {
        if (_machineLoading) return;
        _machineLoading = true;
        try
        {
            var spec = await Task.Run(() => SysInfo.Machine());
            if (_closed) return;
            _machineSpec = spec;
            RenderMachinePanel();
            if (_activeTab == TabKind.Komponen) RenderKomponen();
        }
        catch (Exception ex) { App.Log(ex); }
        finally { _machineLoading = false; }
    }

    void RenderMachinePanel()
    {
        if (_machineSpec == null) return;
        _panelMachineList.Children.Clear();
        var m = _machineSpec;

        AddMachineItem("CPU", m.Cpu, $"{m.Cores} core · {m.Logical} thread · {m.BaseGHz:0.00} GHz");
        AddMachineItem("Memori", $"{m.RamBytes / 1073741824.0:0.0} GB RAM", null);

        if (m.Gpus.Count > 0)
        {
            for (int i = 0; i < m.Gpus.Count; i++)
                AddMachineItem(m.Gpus.Count == 1 ? "GPU" : $"GPU {i + 1}", m.Gpus[i], null);
        }

        foreach (var d in m.Disks)
        {
            string cap = d.Bytes > 0 ? $"{d.Bytes / 1073741824.0:0} GB" : "";
            string sub = string.Join(" · ", new[] { d.Kind, cap, d.Letters }.Where(s => !string.IsNullOrEmpty(s)));
            AddMachineItem("Disk", string.IsNullOrEmpty(d.Model) ? d.Letters : d.Model, sub);
        }

        foreach (var n in m.Nics)
            AddMachineNicItem("Jaringan", n);

        AddMachineItem("Sistem operasi", m.Os, null);

        int vGpuCount = m.VirtualGpus?.Count ?? 0;
        int vNicCount = m.VirtualNics?.Count ?? 0;
        if (vGpuCount > 0 || vNicCount > 0)
        {
            var secLbl = UI.T("Perangkat virtual", 10.5, UI.Dim, true);
            secLbl.Margin = new Thickness(2, 4, 0, 6);
            _panelMachineList.Children.Add(secLbl);

            if (vGpuCount > 0)
            {
                foreach (var g in m.VirtualGpus)
                    AddMachineItem("Tampilan virtual", g, null);
            }

            if (vNicCount > 0)
            {
                foreach (var n in m.VirtualNics)
                    AddMachineNicItem("Jaringan virtual", n);
            }
        }
    }

    void AddMachineNicItem(string label, NicSpec n)
    {
        string spd = n.BitsPerSec > 0 ? $"{n.BitsPerSec / 1_000_000.0:0} Mbps" : "";
        string addr = _privacyMode && !string.IsNullOrEmpty(n.Address) ? MaskIp(n.Address) : n.Address;
        string sub = string.Join(" · ", new[] { n.Adapter, spd, addr }.Where(s => !string.IsNullOrEmpty(s)));
        AddMachineItem(label, n.Name, sub);
    }

    void AddMachineItem(string label, string value, string sub)
    {
        var bd = new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 0, 0, 6),
        };
        var sp = new StackPanel();
        sp.Children.Add(UI.T(label, 10.5, UI.Dim, true));
        var val = UI.T(string.IsNullOrEmpty(value) ? "—" : value, 11.5, UI.Fg, true);
        val.TextWrapping = TextWrapping.Wrap;
        val.Margin = new Thickness(0, 2, 0, 0);
        sp.Children.Add(val);
        if (!string.IsNullOrEmpty(sub))
        {
            var st = UI.T(sub, 10.5, UI.Dim);
            st.TextWrapping = TextWrapping.Wrap;
            st.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(st);
        }
        bd.Child = sp;
        _panelMachineList.Children.Add(bd);
    }

    void CopyMachineSpecs()
    {
        if (_machineSpec == null) return;
        var m = _machineSpec;
        var sb = new StringBuilder();
        sb.AppendLine($"CPU: {m.Cpu} ({m.Cores} core, {m.Logical} thread, {m.BaseGHz:0.00} GHz)");
        sb.AppendLine($"RAM: {m.RamBytes / 1073741824.0:0.0} GB");
        foreach (var g in m.Gpus) sb.AppendLine($"GPU: {g}");
        foreach (var d in m.Disks) sb.AppendLine($"Disk: {d.Model} ({d.Kind}, {d.Bytes / 1073741824.0:0} GB, {d.Letters})");
        foreach (var n in m.Nics)
        {
            string addr = _privacyMode && !string.IsNullOrEmpty(n.Address) ? MaskIp(n.Address) : n.Address;
            sb.AppendLine($"Net: {n.Name} - {n.Adapter} ({addr})");
        }
        sb.AppendLine($"OS: {m.Os}");
        if ((m.VirtualGpus?.Count ?? 0) > 0 || (m.VirtualNics?.Count ?? 0) > 0)
        {
            sb.AppendLine($"{L.T("Perangkat virtual")}:");
            if (m.VirtualGpus != null)
                foreach (var g in m.VirtualGpus) sb.AppendLine($"  GPU: {g}");
            if (m.VirtualNics != null)
                foreach (var n in m.VirtualNics)
                {
                    string addr = _privacyMode && !string.IsNullOrEmpty(n.Address) ? MaskIp(n.Address) : n.Address;
                    sb.AppendLine($"  Net: {n.Name} - {n.Adapter} ({addr})");
                }
        }
        try
        {
            Clipboard.SetText(sb.ToString().TrimEnd());
            SetActionStatus(L.T("Info komputer disalin."), true);
        }
        catch { }
    }

    void RenderSingleProcPanel(ProcRow row)
    {
        var (title, icon) = AppInfo.Get(row.Name, row.Path);
        _pIcon.Source = icon;
        _pTitle.Text = string.IsNullOrEmpty(title) ? row.Name : title;
        _pExe.Text = !string.IsNullOrEmpty(row.Path) ? Path.GetFileName(row.Path) : row.Name;

        bool prot = TaskActions.IsProtected(row.Pid, row.Name);
        _pEndBtn.IsEnabled = !prot;
        _pEndBtn.Opacity = prot ? 0.45 : 1.0;
        _pSuspBtn.IsEnabled = !prot;
        _pSuspBtn.Opacity = prot ? 0.45 : 1.0;
        _pSuspBtnTxt.Text = L.T(row.Suspended ? "Lanjutkan" : "Tangguhkan");
        bool hasPath = !string.IsNullOrEmpty(row.Path);
        _pLocBtn.IsEnabled = hasPath;
        _pLocBtn.Opacity = hasPath ? 1.0 : 0.45;

        // Sparklines
        _pCpuVal.Text = $"{row.Cpu:0.0}%";
        _pMemVal.Text = FmtMem(row.MemBytes);
        if (_procHist.TryGetValue((row.Pid, row.Started.Ticks), out var hist))
        {
            _pCpuSpark.SetSeries(hist.Cpu, 100, ColCpu);
            double memMax = Math.Max(64, _sysMon.MemTotalGb * 1024.0);
            _pMemSpark.SetSeries(hist.MemMb, memMax, ColMem);
        }
        else
        {
            _pCpuSpark.SetSeries(null, 100, ColCpu);
            _pMemSpark.SetSeries(null, 100, ColMem);
        }

        _pPid.Text = row.Pid.ToString();
        _pParentPid = row.ParentPid;
        var parentRow = row.ParentPid > 0 ? _lastProcs.FirstOrDefault(p => p.Pid == row.ParentPid) : null;
        if (parentRow != null)
        {
            _pParentLink.Text = $"{parentRow.Name} ({parentRow.Pid})";
            _pParentLink.Foreground = UI.Accent;
            _pParentLink.IsEnabled = true;
        }
        else
        {
            _pParentLink.Text = row.ParentPid > 0 ? row.ParentPid.ToString() : "—";
            _pParentLink.Foreground = UI.Dim;
            _pParentLink.IsEnabled = false;
        }

        _pStarted.Text = row.Started != DateTime.MinValue ? row.Started.ToString("HH:mm:ss") : "—";
        _pRunning.Text = row.Started != DateTime.MinValue ? UI.Span(DateTime.Now - row.Started) : "—";
        _pThreads.Text = row.Threads.ToString("N0");
        _pHandles.Text = row.Handles.ToString("N0");

        if (_lastDetailPid != row.Pid || _lastDetailStartedTicks != row.Started.Ticks)
        {
            _lastDetailPid = row.Pid;
            _lastDetailStartedTicks = row.Started.Ticks;
            _lastDetailInfo = null;
            ApplyProcInfo(null, row.Path);
            _ = LoadProcDetailAsync(row.Pid, row.Started.Ticks, row.Path);
        }
        else
        {
            ApplyProcInfo(_lastDetailInfo, row.Path);
        }
    }

    async Task LoadProcDetailAsync(int pid, long startedTicks, string path)
    {
        int gen = ++_detailGen;
        try
        {
            var info = await Task.Run(() => ProcDetail.Get(pid, path));
            if (_closed || gen != _detailGen) return;
            if (_lastDetailPid == pid && _lastDetailStartedTicks == startedTicks)
            {
                _lastDetailInfo = info;
                ApplyProcInfo(info, path);
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    void ApplyProcInfo(ProcInfo info, string path)
    {
        string user = info?.User;
        _pUser.Text = string.IsNullOrEmpty(user) ? "—" : (_privacyMode ? "***" : user);
        _pElevated.Text = info?.Elevated is true ? L.T("Administrator") : info?.Elevated is false ? L.T("Standar") : "—";
        _pPriority.Text = string.IsNullOrEmpty(info?.Priority) ? "—" : info.Priority;
        _pCompany.Text = string.IsNullOrEmpty(info?.Company) ? "—" : info.Company;
        _pVersion.Text = string.IsNullOrEmpty(info?.Version) ? "—" : info.Version;

        _pPathBox.Text = string.IsNullOrEmpty(path) ? "—" : (_privacyMode ? MaskPath(path) : path);
        _pCmdBox.Text = string.IsNullOrEmpty(info?.CommandLine) ? "—" : (_privacyMode ? MaskCommandLine(info.CommandLine) : info.CommandLine);
    }

    void RenderGroupPanel(List<ProcRowVm> selectedVms)
    {
        var targets = SelectedProcTargets();
        if (selectedVms.Count == 1 && (selectedVms[0].Kind == ProcRowKind.Group || selectedVms[0].Kind == ProcRowKind.Section))
        {
            _gTitle.Text = selectedVms[0].DisplayName;
            _gSub.Text = L.F("{0:N0} proses", targets.Count);
        }
        else
        {
            _gTitle.Text = L.F("{0:N0} item dipilih", selectedVms.Count);
            _gSub.Text = L.F("{0:N0} proses unik", targets.Count);
        }

        double cpu = 0, dr = 0, dw = 0, gpu = 0;
        long mem = 0;
        int threads = 0;
        foreach (var p in targets)
        {
            cpu += p.Cpu;
            mem += p.MemBytes;
            dr += p.DiskReadBps;
            dw += p.DiskWriteBps;
            if (p.Gpu > gpu) gpu = p.Gpu;
            threads += p.Threads;
        }
        _gTotals.Text = $"CPU {cpu:0.0}% · {FmtMem(mem)} · {L.T("Baca")} {FmtRate(dr)} · {L.T("Tulis")} {FmtRate(dw)} · {threads:N0} {L.T("Thread")}";

        _gMembersPanel.Children.Clear();
        int shown = Math.Min(targets.Count, 80);
        var sorted = targets.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.MemBytes).Take(shown);
        foreach (var m in sorted)
        {
            var pid = m.Pid;
            var rowGrid = UI.Cols(-1, 55, 65);
            var n = UI.T($"{m.Name} ({m.Pid})", 11, UI.Fg);
            var c = UI.T($"{m.Cpu:0.0}%", 11, UI.Dim);
            c.HorizontalAlignment = HorizontalAlignment.Right;
            Typography.SetNumeralAlignment(c, FontNumeralAlignment.Tabular);
            var memTxt = UI.T(FmtMem(m.MemBytes), 11, UI.Dim);
            memTxt.HorizontalAlignment = HorizontalAlignment.Right;
            Typography.SetNumeralAlignment(memTxt, FontNumeralAlignment.Tabular);

            rowGrid.Children.Add(n.At(0, 0));
            rowGrid.Children.Add(c.At(0, 1));
            rowGrid.Children.Add(memTxt.At(0, 2));

            var itemBtn = UI.Btn(rowGrid, () => SelectProcessByPid(pid), UI.WinBg, 5, new Thickness(7, 4, 7, 4));
            itemBtn.Margin = new Thickness(0, 0, 0, 3);
            _gMembersPanel.Children.Add(itemBtn);
        }
        if (targets.Count > shown)
        {
            var more = UI.T(L.F("+{0:N0} lainnya", targets.Count - shown), 10.5, UI.Dim);
            more.Margin = new Thickness(4, 4, 0, 0);
            _gMembersPanel.Children.Add(more);
        }
    }
}
