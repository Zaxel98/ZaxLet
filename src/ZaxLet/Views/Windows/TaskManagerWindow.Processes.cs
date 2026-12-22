using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{
    enum ProcViewMode { Group, Tree, List }
    enum ProcSort { Name, Pid, Cpu, Mem, DiskRead, DiskWrite, Gpu, Threads }
    enum ProcRowKind { Section, Group, Process }

    static readonly string WinDirPrefix = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

    static readonly Brush[] AmberHeat = MakeHeatBrushes(Color.FromRgb(255, 197, 51), 72);

    static Brush[] MakeHeatBrushes(Color c, byte maxAlpha)
    {
        var arr = new Brush[11];
        arr[0] = Brushes.Transparent;
        for (int i = 1; i < arr.Length; i++)
        {
            byte a = (byte)(maxAlpha * i / 10);
            var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
            b.Freeze();
            arr[i] = b;
        }
        return arr;
    }

    static Brush HeatBrush(Brush[] table, double frac)
    {
        int idx = (int)Math.Clamp(Math.Round(frac * 10), 0, 10);
        return table[idx];
    }

    Grid BuildProsesPane()
    {
        var cardGrid = new Grid();
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var hdr = BuildProsesHeader();
        Grid.SetRow(hdr, 0);
        cardGrid.Children.Add(hdr);

        _procList.ItemsSource = _procVms;
        _procList.ItemTemplate = BuildProsesRowTemplate();
        _procList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnProcExpandClick));
        _procList.MouseDoubleClick += OnProcDoubleClick;
        _procList.KeyDown += OnProcListKeyDown;
        _procList.SelectionChanged += (_, _) => UpdateSidePanel();
        _procList.ContextMenu = BuildProsesContextMenu();
        _procList.ContextMenuOpening += (_, _) => _procContextOpen = true;
        _procList.ContextMenuClosing += (_, _) => _procContextOpen = false;

        var listHost = new Grid();
        listHost.Children.Add(_procList);
        _procEmptyTxt.HorizontalAlignment = HorizontalAlignment.Center;
        _procEmptyTxt.VerticalAlignment = VerticalAlignment.Center;
        listHost.Children.Add(_procEmptyTxt);
        Grid.SetRow(listHost, 1);
        cardGrid.Children.Add(listHost);

        var g = new Grid();
        g.Children.Add(new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(8),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 6, 6, 4),
            Child = cardGrid,
        });
        return g;
    }

    UIElement BuildProsesHeader()
    {
        var g = new Grid { Margin = new Thickness(8, 2, 12, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });

        AddProcSortHdr(g, "Nama", ProcSort.Name, 0, HorizontalAlignment.Left);
        AddProcSortHdr(g, "PID", ProcSort.Pid, 1, HorizontalAlignment.Right);
        AddProcSortHdr(g, "CPU", ProcSort.Cpu, 2, HorizontalAlignment.Right);
        AddProcSortHdr(g, "Memori", ProcSort.Mem, 3, HorizontalAlignment.Right);
        AddProcSortHdr(g, "Baca disk", ProcSort.DiskRead, 4, HorizontalAlignment.Right);
        AddProcSortHdr(g, "Tulis disk", ProcSort.DiskWrite, 5, HorizontalAlignment.Right);
        AddProcSortHdr(g, "GPU", ProcSort.Gpu, 6, HorizontalAlignment.Right);
        AddProcSortHdr(g, "Thread", ProcSort.Threads, 7, HorizontalAlignment.Right);

        UpdateProcHeaderLabels();
        return new Border
        {
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, 0, 0, 3),
            Child = g
        };
    }

    void AddProcSortHdr(Grid g, string title, ProcSort col, int idx, HorizontalAlignment align)
    {
        var bigTxt = UI.T(col == ProcSort.Name ? "0 proses" : "", 13, UI.Fg, true);
        Typography.SetNumeralAlignment(bigTxt, FontNumeralAlignment.Tabular);
        bigTxt.HorizontalAlignment = align;

        var titleTxt = UI.T(title, 10.5, UI.Dim, true);
        titleTxt.Tag = L.T(title);
        titleTxt.HorizontalAlignment = align;

        var stack = new StackPanel { HorizontalAlignment = align };
        stack.Children.Add(bigTxt);
        stack.Children.Add(titleTxt);

        var btn = new Button
        {
            Content = stack,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
            HorizontalAlignment = align,
            HorizontalContentAlignment = align,
            Cursor = Cursors.Hand,
        };
        btn.Click += (_, _) =>
        {
            if (_procSort == col) _procSortAsc = !_procSortAsc;
            else { _procSort = col; _procSortAsc = col == ProcSort.Name; }
            UpdateProcHeaderLabels();
            SyncProsesList(forceStructure: true);
        };
        _procHdrs[col] = (bigTxt, titleTxt);
        Grid.SetColumn(btn, idx);
        g.Children.Add(btn);
    }

    void UpdateProcHeaderLabels()
    {
        foreach (var (col, (_, titleTxt)) in _procHdrs)
        {
            string baseText = (string)titleTxt.Tag;
            titleTxt.Text = col == _procSort ? baseText + (_procSortAsc ? " ▲" : " ▼") : baseText;
            titleTxt.Foreground = col == _procSort ? UI.Fg : UI.Dim;
        }
    }

    void UpdateProcHeaderTotals(List<ProcRow> rows)
    {
        int count = rows.Count;
        long totalMem = 0;
        double totalRead = 0, totalWrite = 0;
        int totalThreads = 0;
        for (int i = 0; i < count; i++)
        {
            var r = rows[i];
            totalMem += r.MemBytes;
            totalRead += r.DiskReadBps;
            totalWrite += r.DiskWriteBps;
            totalThreads += r.Threads;
        }

        _procHdrs[ProcSort.Name].Big.Text = L.F("{0:N0} proses", count);
        _procHdrs[ProcSort.Pid].Big.Text = "";
        _procHdrs[ProcSort.Cpu].Big.Text = $"{_sysMon.Cpu * 100.0:0.0}%";
        _procHdrs[ProcSort.Mem].Big.Text = FmtMem(totalMem);
        _procHdrs[ProcSort.DiskRead].Big.Text = FmtRate(totalRead);
        _procHdrs[ProcSort.DiskWrite].Big.Text = FmtRate(totalWrite);
        _procHdrs[ProcSort.Gpu].Big.Text = _sysMon.GpuUtil is { } gu ? $"{gu * 100.0:0}%" : "—";
        _procHdrs[ProcSort.Threads].Big.Text = totalThreads.ToString("N0");
    }

    static DataTemplate BuildProsesRowTemplate()
    {
        const string xaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Height="32" Margin="8,0" Background="{Binding RowBg}">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="60"/>
                    <ColumnDefinition Width="64"/>
                    <ColumnDefinition Width="78"/>
                    <ColumnDefinition Width="78"/>
                    <ColumnDefinition Width="78"/>
                    <ColumnDefinition Width="54"/>
                    <ColumnDefinition Width="58"/>
                </Grid.ColumnDefinitions>

                <StackPanel Grid.Column="0" Orientation="Horizontal" VerticalAlignment="Center" Margin="{Binding IndentMargin}">
                    <Button Tag="exp" Visibility="{Binding HasChildren}" Width="18" Height="20" Background="Transparent" BorderThickness="0" Padding="0" Margin="0,0,2,0" Cursor="Hand" Focusable="False">
                        <TextBlock Text="{Binding ExpandGlyph}" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="9" Foreground="#A6FFFFFF" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                    </Button>
                    <Image Source="{Binding Icon}" Visibility="{Binding IconVis}" Width="16" Height="16" Margin="0,0,7,0" VerticalAlignment="Center"/>
                    <Border Visibility="{Binding SectionMarkerVis}" Width="8" Height="8" CornerRadius="2" Background="{Binding SectionMarkerBrush}" VerticalAlignment="Center" Margin="0,0,7,0"/>
                    <TextBlock Text="{Binding DisplayName}" FontSize="12" FontWeight="{Binding NameWeight}" Foreground="{Binding NameBrush}" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
                    <TextBlock Text="{Binding ExeName}" Visibility="{Binding ExeVis}" FontSize="11" Foreground="#8CFFFFFF" VerticalAlignment="Center" Margin="6,0,0,0" TextTrimming="CharacterEllipsis"/>
                    <Border Visibility="{Binding GroupCountVis}" Background="#1FFFFFFF" CornerRadius="4" Padding="5,1" Margin="6,0,0,0" VerticalAlignment="Center">
                        <TextBlock Text="{Binding GroupCountText}" FontSize="10.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF"/>
                    </Border>
                    <Border Visibility="{Binding SuspendedVis}" Background="#33FFC533" CornerRadius="4" Padding="5,1" Margin="6,0,0,0" VerticalAlignment="Center">
                        <TextBlock Text="{Binding SuspendedLabel}" FontSize="10" FontWeight="SemiBold" Foreground="#FFFFC533"/>
                    </Border>
                </StackPanel>

                <TextBlock Grid.Column="1" Text="{Binding PidText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,4,0"/>
                <Border Grid.Column="2" Background="{Binding CpuBg}" CornerRadius="4" Margin="2,4">
                    <TextBlock Text="{Binding CpuText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#FFF4F4F6" HorizontalAlignment="Right" VerticalAlignment="Center" Padding="4,0"/>
                </Border>
                <Border Grid.Column="3" Background="{Binding MemBg}" CornerRadius="4" Margin="2,4">
                    <TextBlock Text="{Binding MemText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#FFF4F4F6" HorizontalAlignment="Right" VerticalAlignment="Center" Padding="4,0"/>
                </Border>
                <Border Grid.Column="4" Background="{Binding DiskReadBg}" CornerRadius="4" Margin="2,4">
                    <TextBlock Text="{Binding DiskReadText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#FFF4F4F6" HorizontalAlignment="Right" VerticalAlignment="Center" Padding="4,0"/>
                </Border>
                <Border Grid.Column="5" Background="{Binding DiskWriteBg}" CornerRadius="4" Margin="2,4">
                    <TextBlock Text="{Binding DiskWriteText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#FFF4F4F6" HorizontalAlignment="Right" VerticalAlignment="Center" Padding="4,0"/>
                </Border>
                <Border Grid.Column="6" Background="{Binding GpuBg}" CornerRadius="4" Margin="2,4">
                    <TextBlock Text="{Binding GpuText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#FFF4F4F6" HorizontalAlignment="Right" VerticalAlignment="Center" Padding="4,0"/>
                </Border>
                <TextBlock Grid.Column="7" Text="{Binding ThreadText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,4,0"/>
            </Grid>
        </DataTemplate>
        """;
        return (DataTemplate)XamlReader.Parse(xaml);
    }

    void OnProcExpandClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button btn || (string)btn.Tag != "exp" || btn.DataContext is not ProcRowVm vm) return;
        e.Handled = true;
        ToggleVmExpand(vm);
    }

    void OnProcDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_procList.SelectedItem is ProcRowVm vm && (vm.Kind == ProcRowKind.Section || vm.Kind == ProcRowKind.Group))
        {
            ToggleVmExpand(vm);
            e.Handled = true;
        }
    }

    void ToggleVmExpand(ProcRowVm vm)
    {
        if (vm.Kind == ProcRowKind.Section && !string.IsNullOrEmpty(vm.GroupKey))
        {
            if (!_collapsedSections.Add(vm.GroupKey)) _collapsedSections.Remove(vm.GroupKey);
            SyncProsesList(forceStructure: true);
        }
        else if (vm.Kind == ProcRowKind.Group && !string.IsNullOrEmpty(vm.GroupKey))
        {
            if (!_expandedGroups.Add(vm.GroupKey)) _expandedGroups.Remove(vm.GroupKey);
            SyncProsesList(forceStructure: true);
        }
    }

    void SyncProsesList(bool forceStructure = false)
    {
        if (!_procsLoaded)
        {
            _procEmptyTxt.Text = L.T("Memuat proses…");
            _procEmptyTxt.Visibility = Visibility.Visible;
            return;
        }

        string q = _searchBox.Text.Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _lastProcs
            : _lastProcs.Where(p =>
                p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Pid.ToString().Contains(q, StringComparison.Ordinal) ||
                (!string.IsNullOrEmpty(p.Path) && p.Path.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();

        UpdateProcHeaderTotals(filtered);

        // Pause reordering while mouse is over the list or context menu is open (unless user explicitly clicked expand/search/sort)
        if (!forceStructure && (_procList.IsMouseOver || _procContextOpen) && _procVms.Count > 0)
        {
            var byPid = new Dictionary<int, ProcRow>(_lastProcs.Count);
            foreach (var p in _lastProcs) byPid[p.Pid] = p;
            double totalBytes = Math.Max(1.0, _sysMon.MemTotalGb * 1073741824.0);
            for (int i = _procVms.Count - 1; i >= 0; i--)
            {
                var vm = _procVms[i];
                if (vm.Kind == ProcRowKind.Process && vm.RawRow != null)
                {
                    if (byPid.TryGetValue(vm.RawRow.Pid, out var cur) && cur.Started == vm.RawRow.Started) vm.UpdateFrom(cur, totalBytes);
                    else _procVms.RemoveAt(i);
                }
                else if (vm.MemberRows != null)
                {
                    var updated = new List<ProcRow>(vm.MemberRows.Count);
                    foreach (var m in vm.MemberRows) if (byPid.TryGetValue(m.Pid, out var curM) && curM.Started == m.Started) updated.Add(curM);
                    if (updated.Count > 0)
                    {
                        if (vm.Kind == ProcRowKind.Section) vm.UpdateSection(updated, totalBytes);
                        else vm.UpdateGroup(updated, totalBytes);
                    }
                    else
                    {
                        _procVms.RemoveAt(i);
                    }
                }
            }
            UpdateSidePanel();
            return;
        }

        var desired = BuildDesiredProcRows(filtered);
        _procEmptyTxt.Text = desired.Count == 0 ? L.T("Tidak ada proses yang cocok.") : "";
        _procEmptyTxt.Visibility = desired.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Remember selected keys so selection survives reconciliation
        var selectedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in _procList.SelectedItems)
            if (item is ProcRowVm svm) selectedKeys.Add(svm.RowKey);

        var existing = new Dictionary<string, ProcRowVm>(_procVms.Count);
        foreach (var vm in _procVms) existing[vm.RowKey] = vm;

        var desiredKeys = new HashSet<string>(desired.Count);
        foreach (var d in desired) desiredKeys.Add(d.RowKey);

        for (int i = _procVms.Count - 1; i >= 0; i--)
        {
            if (!desiredKeys.Contains(_procVms[i].RowKey))
                _procVms.RemoveAt(i);
        }

        for (int i = 0; i < desired.Count; i++)
        {
            var d = desired[i];
            if (existing.TryGetValue(d.RowKey, out var vm))
            {
                vm.CopyFrom(d);
                int curIdx = _procVms.IndexOf(vm);
                if (curIdx >= 0 && curIdx != i) _procVms.Move(curIdx, i);
            }
            else
            {
                int insertAt = Math.Min(i, _procVms.Count);
                _procVms.Insert(insertAt, d);
                if (selectedKeys.Contains(d.RowKey))
                    _procList.SelectedItems.Add(d);
            }
        }

        UpdateSidePanel();
    }

    static bool IsWindowsProc(ProcRow p) =>
        string.IsNullOrEmpty(p.Path) ||
        p.Path.StartsWith(WinDirPrefix, StringComparison.OrdinalIgnoreCase);

    string GetProcSectionKey(ProcRow p)
    {
        if (_windowedPids.Contains(p.Pid)) return "app";
        if (IsWindowsProc(p)) return "win";
        return "bg";
    }

    static string GetProcGroupKey(ProcRow p) =>
        !string.IsNullOrEmpty(p.Path) ? p.Path : "name:" + p.Name;

    List<ProcRowVm> BuildDesiredProcRows(List<ProcRow> rows)
    {
        double totalMemBytes = Math.Max(1.0, _sysMon.MemTotalGb * 1073741824.0);
        var outList = new List<ProcRowVm>(rows.Count + 12);

        if (_viewMode == ProcViewMode.Tree)
        {
            var byPid = new Dictionary<int, ProcRow>(rows.Count);
            foreach (var r in rows) byPid.TryAdd(r.Pid, r);

            var children = new Dictionary<int, List<ProcRow>>();
            var roots = new List<ProcRow>();
            foreach (var r in rows)
            {
                bool hasValidParent = r.ParentPid > 0 && r.ParentPid != r.Pid && byPid.TryGetValue(r.ParentPid, out var parent)
                    && (r.Started == DateTime.MinValue || parent.Started == DateTime.MinValue || r.Started >= parent.Started);
                if (hasValidParent)
                {
                    if (!children.TryGetValue(r.ParentPid, out var list)) children[r.ParentPid] = list = new List<ProcRow>();
                    list.Add(r);
                }
                else
                {
                    roots.Add(r);
                }
            }

            SortProcList(roots);
            foreach (var list in children.Values) SortProcList(list);

            var visited = new HashSet<int>();
            void Walk(ProcRow r, int depth)
            {
                if (!visited.Add(r.Pid)) return;
                outList.Add(ProcRowVm.FromSingle(r, totalMemBytes, depth * 16));
                if (children.TryGetValue(r.Pid, out var kids))
                    foreach (var k in kids) Walk(k, Math.Min(depth + 1, 6));
            }
            foreach (var root in roots) Walk(root, 0);
            return outList;
        }

        if (_viewMode == ProcViewMode.Group)
        {
            var appRows = new List<ProcRow>();
            var bgRows = new List<ProcRow>();
            var winRows = new List<ProcRow>();

            foreach (var r in rows)
            {
                switch (GetProcSectionKey(r))
                {
                    case "app": appRows.Add(r); break;
                    case "win": winRows.Add(r); break;
                    default: bgRows.Add(r); break;
                }
            }

            AppendSection("sec:app", "Aplikasi", appRows);
            AppendSection("sec:bg", "Proses latar belakang", bgRows);
            AppendSection("sec:win", "Windows", winRows);
            return outList;

            void AppendSection(string secKey, string title, List<ProcRow> secRows)
            {
                if (secRows.Count == 0) return;
                bool expanded = !_collapsedSections.Contains(secKey);
                outList.Add(ProcRowVm.FromSection(secKey, L.T(title), secRows, expanded, totalMemBytes));
                if (!expanded) return;

                var groups = secRows.GroupBy(GetProcGroupKey, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.ToList())
                    .ToList();
                groups.Sort(CompareProcGroups);

                foreach (var grp in groups)
                {
                    if (grp.Count == 1)
                    {
                        outList.Add(ProcRowVm.FromSingle(grp[0], totalMemBytes, 10));
                    }
                    else
                    {
                        string gKey = secKey + "|" + GetProcGroupKey(grp[0]);
                        bool grpExpanded = _expandedGroups.Contains(gKey);
                        outList.Add(ProcRowVm.FromGroup(gKey, grp, grpExpanded, totalMemBytes, 10));
                        if (grpExpanded)
                        {
                            SortProcList(grp);
                            foreach (var child in grp)
                                outList.Add(ProcRowVm.FromSingle(child, totalMemBytes, 28));
                        }
                    }
                }
            }
        }

        var flat = new List<ProcRow>(rows);
        SortProcList(flat);
        foreach (var r in flat) outList.Add(ProcRowVm.FromSingle(r, totalMemBytes, 0));
        return outList;
    }

    void SortProcList(List<ProcRow> list)
    {
        list.Sort((a, b) =>
        {
            int cmp = _procSort switch
            {
                ProcSort.Name => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                ProcSort.Pid => a.Pid.CompareTo(b.Pid),
                ProcSort.Cpu => a.Cpu.CompareTo(b.Cpu),
                ProcSort.Mem => a.MemBytes.CompareTo(b.MemBytes),
                ProcSort.DiskRead => a.DiskReadBps.CompareTo(b.DiskReadBps),
                ProcSort.DiskWrite => a.DiskWriteBps.CompareTo(b.DiskWriteBps),
                ProcSort.Gpu => a.Gpu.CompareTo(b.Gpu),
                ProcSort.Threads => a.Threads.CompareTo(b.Threads),
                _ => 0,
            };
            if (cmp == 0) cmp = a.Pid.CompareTo(b.Pid);
            return _procSortAsc ? cmp : -cmp;
        });
    }

    int CompareProcGroups(List<ProcRow> a, List<ProcRow> b)
    {
        int cmp = _procSort switch
        {
            ProcSort.Name => string.Compare(a[0].Name, b[0].Name, StringComparison.OrdinalIgnoreCase),
            ProcSort.Pid => a[0].Pid.CompareTo(b[0].Pid),
            ProcSort.Cpu => a.Sum(x => x.Cpu).CompareTo(b.Sum(x => x.Cpu)),
            ProcSort.Mem => a.Sum(x => x.MemBytes).CompareTo(b.Sum(x => x.MemBytes)),
            ProcSort.DiskRead => a.Sum(x => x.DiskReadBps).CompareTo(b.Sum(x => x.DiskReadBps)),
            ProcSort.DiskWrite => a.Sum(x => x.DiskWriteBps).CompareTo(b.Sum(x => x.DiskWriteBps)),
            ProcSort.Gpu => a.Max(x => x.Gpu).CompareTo(b.Max(x => x.Gpu)),
            ProcSort.Threads => a.Sum(x => x.Threads).CompareTo(b.Sum(x => x.Threads)),
            _ => 0,
        };
        if (cmp == 0) cmp = string.Compare(a[0].Name, b[0].Name, StringComparison.OrdinalIgnoreCase);
        return _procSortAsc ? cmp : -cmp;
    }

    void SelectProcessByPid(int pid)
    {
        if (pid <= 0) return;
        if (_activeTab != TabKind.Proses) SwitchTab(TabKind.Proses);

        var row = _lastProcs.FirstOrDefault(p => p.Pid == pid);
        if (row == null)
        {
            SetActionStatus(L.T("Proses tidak ditemukan."), false);
            return;
        }

        string q = _searchBox.Text.Trim();
        if (!string.IsNullOrEmpty(q) &&
            !row.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
            !row.Pid.ToString().Contains(q, StringComparison.Ordinal) &&
            (string.IsNullOrEmpty(row.Path) || !row.Path.Contains(q, StringComparison.OrdinalIgnoreCase)))
        {
            _searchBox.Clear();
        }

        if (_viewMode == ProcViewMode.Group)
        {
            string secPrefix = GetProcSectionKey(row);
            string secKey = "sec:" + secPrefix;
            _collapsedSections.Remove(secKey);
            string gKey = secKey + "|" + GetProcGroupKey(row);
            _expandedGroups.Add(gKey);
        }

        SyncProsesList(forceStructure: true);

        var vm = _procVms.FirstOrDefault(v => v.Kind == ProcRowKind.Process && v.RawRow?.Pid == pid);
        if (vm != null)
        {
            _procList.SelectedItems.Clear();
            _procList.SelectedItem = vm;
            _procList.ScrollIntoView(vm);
            UpdateSidePanel();
        }
    }

    List<ProcRow> SelectedProcTargets()
    {
        var seen = new HashSet<int>();
        var list = new List<ProcRow>();
        foreach (var obj in _procList.SelectedItems)
        {
            if (obj is not ProcRowVm vm) continue;
            if (vm.RawRow != null)
            {
                if (seen.Add(vm.RawRow.Pid)) list.Add(vm.RawRow);
            }
            else if (vm.MemberRows != null)
            {
                foreach (var m in vm.MemberRows)
                    if (seen.Add(m.Pid)) list.Add(m);
            }
        }
        return list;
    }

    ContextMenu BuildProsesContextMenu()
    {
        var cm = new ContextMenu();
        var mEnd = new MenuItem { Header = L.T("Akhiri"), InputGestureText = "Delete" };
        var mEndTree = new MenuItem { Header = L.T("Akhiri pohon"), InputGestureText = "Shift+Delete" };
        var mSusp = new MenuItem { Header = L.T("Tangguhkan") };
        var mRes = new MenuItem { Header = L.T("Lanjutkan") };
        var mPrio = new MenuItem { Header = L.T("Prioritas") };
        var mLoc = new MenuItem { Header = L.T("Buka lokasi file") };
        var mCopyPath = new MenuItem { Header = L.T("Salin path") };
        var mCopyPid = new MenuItem { Header = L.T("Salin PID") };
        var mSearch = new MenuItem { Header = L.T("Cari di internet") };

        mEnd.Click += (_, _) => RunEndAction(false);
        mEndTree.Click += (_, _) => RunEndAction(true);
        mSusp.Click += (_, _) => RunSuspendAction(true);
        mRes.Click += (_, _) => RunSuspendAction(false);

        foreach (var (lbl, cls) in new[]
        {
            ("Tinggi", ProcessPriorityClass.High),
            ("Di atas normal", ProcessPriorityClass.AboveNormal),
            ("Normal", ProcessPriorityClass.Normal),
            ("Di bawah normal", ProcessPriorityClass.BelowNormal),
            ("Rendah", ProcessPriorityClass.Idle),
        })
        {
            var c = cls;
            var sub = new MenuItem { Header = L.T(lbl) };
            sub.Click += (_, _) => RunPriorityAction(c);
            mPrio.Items.Add(sub);
        }

        mLoc.Click += (_, _) =>
        {
            var targets = SelectedProcTargets();
            var path = targets.FirstOrDefault(p => !string.IsNullOrEmpty(p.Path))?.Path;
            if (!string.IsNullOrEmpty(path))
            {
                try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
            }
        };
        mCopyPath.Click += (_, _) =>
        {
            var paths = SelectedProcTargets().Select(p => p.Path).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
            if (paths.Count > 0) try { Clipboard.SetText(string.Join(Environment.NewLine, paths)); } catch { }
        };
        mCopyPid.Click += (_, _) =>
        {
            var pids = SelectedProcTargets().Select(p => p.Pid.ToString()).ToList();
            if (pids.Count > 0) try { Clipboard.SetText(string.Join(", ", pids)); } catch { }
        };
        mSearch.Click += (_, _) =>
        {
            var first = SelectedProcTargets().FirstOrDefault();
            if (first != null)
            {
                try { Process.Start(new ProcessStartInfo($"https://www.google.com/search?q={Uri.EscapeDataString(first.Name)}") { UseShellExecute = true }); } catch { }
            }
        };

        cm.Items.Add(mEnd);
        cm.Items.Add(mEndTree);
        cm.Items.Add(mSusp);
        cm.Items.Add(mRes);
        cm.Items.Add(mPrio);
        cm.Items.Add(new Separator());
        cm.Items.Add(mLoc);
        cm.Items.Add(mCopyPath);
        cm.Items.Add(mCopyPid);
        cm.Items.Add(mSearch);

        cm.Opened += (_, _) =>
        {
            var targets = SelectedProcTargets();
            bool hasAny = targets.Count > 0;
            bool anyMutable = targets.Any(p => !TaskActions.IsProtected(p.Pid, p.Name));
            bool hasPath = targets.Any(p => !string.IsNullOrEmpty(p.Path));
            mEnd.IsEnabled = anyMutable;
            mEndTree.IsEnabled = anyMutable;
            mSusp.IsEnabled = anyMutable;
            mRes.IsEnabled = anyMutable;
            mPrio.IsEnabled = anyMutable;
            mLoc.IsEnabled = hasPath;
            mCopyPath.IsEnabled = hasPath;
            mCopyPid.IsEnabled = hasAny;
            mSearch.IsEnabled = hasAny;
        };

        return cm;
    }

    void OnProcListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            e.Handled = true;
            RunEndAction((Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        }
    }

    async void RunEndAction(bool tree)
    {
        var targets = SelectedProcTargets().Where(p => !TaskActions.IsProtected(p.Pid, p.Name)).ToList();
        if (targets.Count == 0)
        {
            if (SelectedProcTargets().Count > 0) SetActionStatus(L.T("Proses sistem dilindungi."), false);
            return;
        }

        string name = targets[0].Name;
        string msg = tree
            ? L.F("Akhiri pohon proses \"{0}\" ({1} proses dipilih)?", name, targets.Count)
            : L.F("Akhiri proses \"{0}\" ({1} proses dipilih)?", name, targets.Count);

        var confirm = MessageBox.Show(this, msg, L.T("Konfirmasi"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        var res = await Task.Run(() => RunEach(targets, p => TaskActions.End(p.Pid, tree, p.Started)));

        SetActionStatus(res.Msg, res.Ok);
        await SampleTickAsync();
    }

    async void RunSuspendAction(bool suspend)
    {
        var targets = SelectedProcTargets().Where(p => !TaskActions.IsProtected(p.Pid, p.Name)).ToList();
        if (targets.Count == 0)
        {
            if (SelectedProcTargets().Count > 0) SetActionStatus(L.T("Proses sistem dilindungi."), false);
            return;
        }

        if (suspend)
        {
            string msg = L.F("Tangguhkan proses \"{0}\" ({1} proses dipilih)?", targets[0].Name, targets.Count);
            var confirm = MessageBox.Show(this, msg, L.T("Konfirmasi"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;
        }

        var res = await Task.Run(() => RunEach(targets, p => suspend ? TaskActions.Suspend(p.Pid, p.Started) : TaskActions.Resume(p.Pid, p.Started)));

        SetActionStatus(res.Msg, res.Ok);
        await SampleTickAsync();
    }

    async void RunPriorityAction(ProcessPriorityClass cls)
    {
        var targets = SelectedProcTargets().Where(p => !TaskActions.IsProtected(p.Pid, p.Name)).ToList();
        if (targets.Count == 0) return;

        var res = await Task.Run(() => RunEach(targets, p => TaskActions.SetPriority(p.Pid, cls, p.Started)));

        SetActionStatus(res.Msg, res.Ok);
        if (res.Ok) _lastDetailPid = -1;
        UpdateSidePanel();
    }

    // one failure must not be hidden by a later success; "not found" only means it already exited (e.g. with its parent)
    static (bool Ok, string Msg) RunEach(List<ProcRow> targets, Func<ProcRow, (bool Ok, string Msg)> act)
    {
        (bool Ok, string Msg) done = (false, "Proses tidak ditemukan."), fail = default;
        foreach (var p in targets)
        {
            var r = act(p);
            if (r.Msg == "Izin admin dibatalkan.") return r;
            if (r.Ok) done = r;
            else if (r.Msg != "Proses tidak ditemukan." && r.Msg != "Proses sudah berganti (PID dipakai ulang).") fail = r;
            else if (!done.Ok && r.Msg == "Proses sudah berganti (PID dipakai ulang).") done = r;
        }
        return fail.Msg != null ? fail : done;
    }

    sealed class ProcRowVm : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        void Notify(string p) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(p));

        public string RowKey { get; init; }
        public string GroupKey { get; init; }
        public ProcRowKind Kind { get; init; }
        public ProcRow RawRow { get; private set; }
        public List<ProcRow> MemberRows { get; private set; }

        Brush _rowBg = Brushes.Transparent;
        public Brush RowBg { get => _rowBg; private set { if (!ReferenceEquals(_rowBg, value)) { _rowBg = value; Notify(nameof(RowBg)); } } }

        ImageSource _icon;
        public ImageSource Icon { get => _icon; private set { if (!ReferenceEquals(_icon, value)) { _icon = value; Notify(nameof(Icon)); } } }

        Visibility _iconVis = Visibility.Visible;
        public Visibility IconVis { get => _iconVis; private set { if (_iconVis != value) { _iconVis = value; Notify(nameof(IconVis)); } } }

        Visibility _sectionMarkerVis = Visibility.Collapsed;
        public Visibility SectionMarkerVis { get => _sectionMarkerVis; private set { if (_sectionMarkerVis != value) { _sectionMarkerVis = value; Notify(nameof(SectionMarkerVis)); } } }

        Brush _sectionMarkerBrush = Brushes.Transparent;
        public Brush SectionMarkerBrush { get => _sectionMarkerBrush; private set { if (!ReferenceEquals(_sectionMarkerBrush, value)) { _sectionMarkerBrush = value; Notify(nameof(SectionMarkerBrush)); } } }

        Thickness _indentMargin;
        public Thickness IndentMargin { get => _indentMargin; private set { if (_indentMargin != value) { _indentMargin = value; Notify(nameof(IndentMargin)); } } }

        Visibility _hasChildren = Visibility.Collapsed;
        public Visibility HasChildren { get => _hasChildren; private set { if (_hasChildren != value) { _hasChildren = value; Notify(nameof(HasChildren)); } } }

        string _expandGlyph = "\uE76C";
        public string ExpandGlyph { get => _expandGlyph; private set { if (_expandGlyph != value) { _expandGlyph = value; Notify(nameof(ExpandGlyph)); } } }

        string _displayName;
        public string DisplayName { get => _displayName; private set { if (_displayName != value) { _displayName = value; Notify(nameof(DisplayName)); } } }

        FontWeight _nameWeight = FontWeights.Normal;
        public FontWeight NameWeight { get => _nameWeight; private set { if (_nameWeight != value) { _nameWeight = value; Notify(nameof(NameWeight)); } } }

        Brush _nameBrush = UI.Fg;
        public Brush NameBrush { get => _nameBrush; private set { if (!ReferenceEquals(_nameBrush, value)) { _nameBrush = value; Notify(nameof(NameBrush)); } } }

        string _exeName = "";
        public string ExeName { get => _exeName; private set { if (_exeName != value) { _exeName = value; Notify(nameof(ExeName)); } } }

        Visibility _exeVis = Visibility.Collapsed;
        public Visibility ExeVis { get => _exeVis; private set { if (_exeVis != value) { _exeVis = value; Notify(nameof(ExeVis)); } } }

        string _groupCountText = "";
        public string GroupCountText { get => _groupCountText; private set { if (_groupCountText != value) { _groupCountText = value; Notify(nameof(GroupCountText)); } } }

        Visibility _groupCountVis = Visibility.Collapsed;
        public Visibility GroupCountVis { get => _groupCountVis; private set { if (_groupCountVis != value) { _groupCountVis = value; Notify(nameof(GroupCountVis)); } } }

        Visibility _suspendedVis = Visibility.Collapsed;
        public Visibility SuspendedVis { get => _suspendedVis; private set { if (_suspendedVis != value) { _suspendedVis = value; Notify(nameof(SuspendedVis)); } } }

        public string SuspendedLabel { get; } = L.T("Ditangguhkan");

        string _pidText;
        public string PidText { get => _pidText; private set { if (_pidText != value) { _pidText = value; Notify(nameof(PidText)); } } }

        string _cpuText;
        public string CpuText { get => _cpuText; private set { if (_cpuText != value) { _cpuText = value; Notify(nameof(CpuText)); } } }

        Brush _cpuBg = Brushes.Transparent;
        public Brush CpuBg { get => _cpuBg; private set { if (!ReferenceEquals(_cpuBg, value)) { _cpuBg = value; Notify(nameof(CpuBg)); } } }

        string _memText;
        public string MemText { get => _memText; private set { if (_memText != value) { _memText = value; Notify(nameof(MemText)); } } }

        Brush _memBg = Brushes.Transparent;
        public Brush MemBg { get => _memBg; private set { if (!ReferenceEquals(_memBg, value)) { _memBg = value; Notify(nameof(MemBg)); } } }

        string _diskReadText;
        public string DiskReadText { get => _diskReadText; private set { if (_diskReadText != value) { _diskReadText = value; Notify(nameof(DiskReadText)); } } }

        Brush _diskReadBg = Brushes.Transparent;
        public Brush DiskReadBg { get => _diskReadBg; private set { if (!ReferenceEquals(_diskReadBg, value)) { _diskReadBg = value; Notify(nameof(DiskReadBg)); } } }

        string _diskWriteText;
        public string DiskWriteText { get => _diskWriteText; private set { if (_diskWriteText != value) { _diskWriteText = value; Notify(nameof(DiskWriteText)); } } }

        Brush _diskWriteBg = Brushes.Transparent;
        public Brush DiskWriteBg { get => _diskWriteBg; private set { if (!ReferenceEquals(_diskWriteBg, value)) { _diskWriteBg = value; Notify(nameof(DiskWriteBg)); } } }

        string _gpuText;
        public string GpuText { get => _gpuText; private set { if (_gpuText != value) { _gpuText = value; Notify(nameof(GpuText)); } } }

        Brush _gpuBg = Brushes.Transparent;
        public Brush GpuBg { get => _gpuBg; private set { if (!ReferenceEquals(_gpuBg, value)) { _gpuBg = value; Notify(nameof(GpuBg)); } } }

        string _threadText;
        public string ThreadText { get => _threadText; private set { if (_threadText != value) { _threadText = value; Notify(nameof(ThreadText)); } } }

        public static ProcRowVm FromSection(string secKey, string title, List<ProcRow> members, bool expanded, double totalMemBytes)
        {
            var vm = new ProcRowVm
            {
                RowKey = secKey,
                GroupKey = secKey,
                Kind = ProcRowKind.Section,
                RowBg = UI.Card,
                IconVis = Visibility.Collapsed,
                SectionMarkerVis = Visibility.Visible,
                SectionMarkerBrush = secKey switch
                {
                    "sec:app" => UI.Info,
                    "sec:bg" => UI.Warn,
                    _ => UI.Dim,
                },
                HasChildren = Visibility.Visible,
                ExpandGlyph = expanded ? "\uE70D" : "\uE76C",
                DisplayName = title,
                NameWeight = FontWeights.SemiBold,
                NameBrush = UI.Fg,
                ExeVis = Visibility.Collapsed,
                GroupCountVis = Visibility.Visible,
                SuspendedVis = Visibility.Collapsed,
                IndentMargin = new Thickness(2, 0, 0, 0),
            };
            vm.UpdateSection(members, totalMemBytes);
            return vm;
        }

        public static ProcRowVm FromSingle(ProcRow r, double totalMemBytes, int indentPx)
        {
            var vm = new ProcRowVm
            {
                RowKey = $"P:{r.Pid}:{r.Started.Ticks}",
                Kind = ProcRowKind.Process,
                IndentMargin = new Thickness(indentPx, 0, 0, 0),
            };
            vm.UpdateFrom(r, totalMemBytes);
            return vm;
        }

        public static ProcRowVm FromGroup(string gKey, List<ProcRow> grp, bool expanded, double totalMemBytes, int indentPx)
        {
            var vm = new ProcRowVm
            {
                RowKey = "G:" + gKey,
                GroupKey = gKey,
                Kind = ProcRowKind.Group,
                HasChildren = Visibility.Visible,
                ExpandGlyph = expanded ? "\uE70D" : "\uE76C",
                IndentMargin = new Thickness(indentPx, 0, 0, 0),
            };
            vm.UpdateGroup(grp, totalMemBytes);
            return vm;
        }

        public void UpdateSection(List<ProcRow> members, double totalMemBytes)
        {
            RawRow = null;
            MemberRows = members;
            GroupCountText = members.Count.ToString();
            PidText = "";
            ApplyAggregates(members, totalMemBytes, isSection: true);
        }

        public void UpdateFrom(ProcRow r, double totalMemBytes)
        {
            RawRow = r;
            MemberRows = null;
            var (title, icon) = AppInfo.Get(r.Name, r.Path);
            Icon = icon;
            IconVis = Visibility.Visible;
            string friendly = string.IsNullOrEmpty(title) ? r.Name : title;
            string exe = !string.IsNullOrEmpty(r.Path) ? Path.GetFileName(r.Path) : r.Name;
            DisplayName = friendly;
            NameWeight = FontWeights.Normal;
            NameBrush = r.Suspended ? UI.Dim : UI.Fg;
            if (!string.Equals(friendly, exe, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(friendly, Path.GetFileNameWithoutExtension(exe), StringComparison.OrdinalIgnoreCase))
            {
                ExeName = exe;
                ExeVis = Visibility.Visible;
            }
            else
            {
                ExeName = "";
                ExeVis = Visibility.Collapsed;
            }
            GroupCountVis = Visibility.Collapsed;
            SuspendedVis = r.Suspended ? Visibility.Visible : Visibility.Collapsed;

            PidText = r.Pid.ToString();
            CpuText = $"{r.Cpu:0.0}%";
            CpuBg = HeatBrush(AmberHeat, r.Cpu / 100.0);
            MemText = FmtMem(r.MemBytes);
            MemBg = HeatBrush(AmberHeat, r.MemBytes / (totalMemBytes * 0.25));
            DiskReadText = r.DiskReadBps > 0 ? FmtRate(r.DiskReadBps) : "—";
            DiskReadBg = HeatBrush(AmberHeat, r.DiskReadBps / (50.0 * 1048576.0));
            DiskWriteText = r.DiskWriteBps > 0 ? FmtRate(r.DiskWriteBps) : "—";
            DiskWriteBg = HeatBrush(AmberHeat, r.DiskWriteBps / (50.0 * 1048576.0));
            GpuText = r.Gpu > 0 ? $"{r.Gpu:0}%" : "—";
            GpuBg = HeatBrush(AmberHeat, r.Gpu / 100.0);
            ThreadText = r.Threads.ToString();
        }

        public void UpdateGroup(List<ProcRow> grp, double totalMemBytes)
        {
            RawRow = null;
            MemberRows = grp;
            var first = grp[0];
            var (title, icon) = AppInfo.Get(first.Name, first.Path);
            Icon = icon;
            IconVis = Visibility.Visible;
            string friendly = string.IsNullOrEmpty(title) ? first.Name : title;
            string exe = !string.IsNullOrEmpty(first.Path) ? Path.GetFileName(first.Path) : first.Name;
            DisplayName = friendly;
            NameWeight = FontWeights.SemiBold;
            NameBrush = UI.Fg;
            if (!string.Equals(friendly, exe, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(friendly, Path.GetFileNameWithoutExtension(exe), StringComparison.OrdinalIgnoreCase))
            {
                ExeName = exe;
                ExeVis = Visibility.Visible;
            }
            else
            {
                ExeName = "";
                ExeVis = Visibility.Collapsed;
            }
            GroupCountText = grp.Count.ToString();
            GroupCountVis = Visibility.Visible;
            SuspendedVis = grp.All(x => x.Suspended) ? Visibility.Visible : Visibility.Collapsed;
            PidText = "—";
            ApplyAggregates(grp, totalMemBytes, isSection: false);
        }

        void ApplyAggregates(List<ProcRow> grp, double totalMemBytes, bool isSection)
        {
            double cpu = 0, dr = 0, dw = 0, gpu = 0;
            long mem = 0;
            int threads = 0;
            for (int i = 0; i < grp.Count; i++)
            {
                var x = grp[i];
                cpu += x.Cpu;
                mem += x.MemBytes;
                dr += x.DiskReadBps;
                dw += x.DiskWriteBps;
                if (x.Gpu > gpu) gpu = x.Gpu;
                threads += x.Threads;
            }

            CpuText = $"{cpu:0.0}%";
            CpuBg = isSection ? Brushes.Transparent : HeatBrush(AmberHeat, cpu / 100.0);
            MemText = FmtMem(mem);
            MemBg = isSection ? Brushes.Transparent : HeatBrush(AmberHeat, mem / (totalMemBytes * 0.25));
            DiskReadText = dr > 0 ? FmtRate(dr) : "—";
            DiskReadBg = isSection ? Brushes.Transparent : HeatBrush(AmberHeat, dr / (50.0 * 1048576.0));
            DiskWriteText = dw > 0 ? FmtRate(dw) : "—";
            DiskWriteBg = isSection ? Brushes.Transparent : HeatBrush(AmberHeat, dw / (50.0 * 1048576.0));
            GpuText = gpu > 0 ? $"{gpu:0}%" : "—";
            GpuBg = isSection ? Brushes.Transparent : HeatBrush(AmberHeat, gpu / 100.0);
            ThreadText = threads.ToString();
        }

        public void CopyFrom(ProcRowVm other)
        {
            RawRow = other.RawRow;
            MemberRows = other.MemberRows;
            RowBg = other.RowBg;
            Icon = other.Icon;
            IconVis = other.IconVis;
            SectionMarkerVis = other.SectionMarkerVis;
            SectionMarkerBrush = other.SectionMarkerBrush;
            IndentMargin = other.IndentMargin;
            HasChildren = other.HasChildren;
            ExpandGlyph = other.ExpandGlyph;
            DisplayName = other.DisplayName;
            NameWeight = other.NameWeight;
            NameBrush = other.NameBrush;
            ExeName = other.ExeName;
            ExeVis = other.ExeVis;
            GroupCountText = other.GroupCountText;
            GroupCountVis = other.GroupCountVis;
            SuspendedVis = other.SuspendedVis;
            PidText = other.PidText;
            CpuText = other.CpuText;
            CpuBg = other.CpuBg;
            MemText = other.MemText;
            MemBg = other.MemBg;
            DiskReadText = other.DiskReadText;
            DiskReadBg = other.DiskReadBg;
            DiskWriteText = other.DiskWriteText;
            DiskWriteBg = other.DiskWriteBg;
            GpuText = other.GpuText;
            GpuBg = other.GpuBg;
            ThreadText = other.ThreadText;
        }
    }
}
