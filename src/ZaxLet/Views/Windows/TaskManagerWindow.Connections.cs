using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{
    enum ConnSort { Proto, Local, Remote, State, Process, Pid }
    enum ConnFilter { All, Listening, Established }

    readonly ObservableCollection<ConnRowVm> _connVms = new();
    readonly ListBox _connList = TaskManagerControls.MakeVirtListBox(SelectionMode.Single);
    readonly TextBlock _connEmptyTxt = UI.T("Memuat koneksi jaringan…", 12, UI.Dim);
    readonly TextBlock _connCountTxt = UI.T("0 koneksi", 13, UI.Fg, true);
    readonly Dictionary<ConnSort, TextBlock> _connHdrs = new();
    readonly Dictionary<ConnFilter, Border> _connChips = new();
    readonly DispatcherTimer _connTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    List<(ConnRow Row, string ProcName, ImageSource Icon)> _connRaw = new();
    bool _connLoaded, _connLoading;
    ConnSort _connSort = ConnSort.Proto;
    bool _connSortAsc = true;
    ConnFilter _connFilter = ConnFilter.All;

    Grid BuildKoneksiPane()
    {
        _connTimer.Tick += async (_, _) =>
        {
            if (_activeTab == TabKind.Koneksi && !_paused && WindowState != WindowState.Minimized)
                await LoadConnectionsAsync();
        };

        var g = new Grid();
        var cardGrid = new Grid();
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var seg = MakeSegmentedFilter(_connChips, new[]
        {
            (ConnFilter.All, "Semua"),
            (ConnFilter.Listening, "Listening"),
            (ConnFilter.Established, "Established"),
        }, _connFilter, flt => { _connFilter = flt; UpdateChipStyles(_connChips, _connFilter); RenderConnections(); });
        var topRow = BuildPageHeader(_connCountTxt, seg);
        Grid.SetRow(topRow, 0);
        cardGrid.Children.Add(topRow);

        var hdr = BuildKoneksiHeader();
        Grid.SetRow(hdr, 1);
        cardGrid.Children.Add(hdr);

        _connList.ItemsSource = _connVms;
        _connList.ItemTemplate = BuildKoneksiRowTemplate();
        _connList.ContextMenu = BuildKoneksiContextMenu();

        var listHost = new Grid();
        listHost.Children.Add(_connList);
        _connEmptyTxt.HorizontalAlignment = HorizontalAlignment.Center;
        _connEmptyTxt.VerticalAlignment = VerticalAlignment.Center;
        listHost.Children.Add(_connEmptyTxt);
        Grid.SetRow(listHost, 2);
        cardGrid.Children.Add(listHost);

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

    UIElement BuildKoneksiHeader()
    {
        var g = new Grid { Margin = new Thickness(8, 2, 12, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

        AddConnSortHdr(g, "Proses", ConnSort.Process, 0, HorizontalAlignment.Left);
        AddConnSortHdr(g, "Protokol", ConnSort.Proto, 1, HorizontalAlignment.Left);
        AddConnSortHdr(g, "Lokal", ConnSort.Local, 2, HorizontalAlignment.Left);
        AddConnSortHdr(g, "Remote", ConnSort.Remote, 3, HorizontalAlignment.Left);
        AddConnSortHdr(g, "Status", ConnSort.State, 4, HorizontalAlignment.Left);
        AddConnSortHdr(g, "PID", ConnSort.Pid, 5, HorizontalAlignment.Right);

        UpdateConnHeaderLabels();
        return new Border { BorderBrush = UI.WinSep, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 3), Child = g };
    }

    void AddConnSortHdr(Grid g, string title, ConnSort col, int idx, HorizontalAlignment align)
    {
        AddSortHdr(g, _connHdrs, title, col, idx, align, () =>
        {
            if (_connSort == col) _connSortAsc = !_connSortAsc;
            else { _connSort = col; _connSortAsc = true; }
            UpdateConnHeaderLabels();
            RenderConnections();
        });
    }

    void UpdateConnHeaderLabels() => UpdateSortHdrLabels(_connHdrs, _connSort, _connSortAsc);

    static DataTemplate BuildKoneksiRowTemplate()
    {
        const string xaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Height="32" Margin="8,0">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="175"/>
                    <ColumnDefinition Width="68"/>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="110"/>
                    <ColumnDefinition Width="64"/>
                </Grid.ColumnDefinitions>
                <Grid Grid.Column="0" Margin="0,0,8,0" VerticalAlignment="Center">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="Auto"/>
                        <ColumnDefinition Width="*"/>
                    </Grid.ColumnDefinitions>
                    <Image Grid.Column="0" Source="{Binding Icon}" Width="16" Height="16" Margin="0,0,7,0" VerticalAlignment="Center"/>
                    <TextBlock Grid.Column="1" Text="{Binding ProcessName}" FontSize="12" FontWeight="SemiBold" Foreground="#FFF4F4F6" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
                </Grid>
                <TextBlock Grid.Column="1" Text="{Binding Proto}" FontSize="11.5" FontWeight="SemiBold" Foreground="#FFF4F4F6" VerticalAlignment="Center" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="2" Text="{Binding LocalText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#FFF4F4F6" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="3" Text="{Binding RemoteText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0"/>
                <StackPanel Grid.Column="4" Orientation="Horizontal" VerticalAlignment="Center" Margin="0,0,8,0">
                    <Ellipse Width="6" Height="6" Fill="{Binding StateBrush}" VerticalAlignment="Center" Margin="0,0,6,0"/>
                    <TextBlock Text="{Binding StateText}" FontSize="11.5" Foreground="{Binding StateTextBrush}" VerticalAlignment="Center"/>
                </StackPanel>
                <TextBlock Grid.Column="5" Text="{Binding PidText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center"/>
            </Grid>
        </DataTemplate>
        """;
        return (DataTemplate)XamlReader.Parse(xaml);
    }

    ContextMenu BuildKoneksiContextMenu()
    {
        var cm = new ContextMenu();
        var mGoProc = new MenuItem { Header = L.T("Buka proses") };
        var mEnd = new MenuItem { Header = L.T("Akhiri proses") };
        var mCopyLocal = new MenuItem { Header = L.T("Salin alamat lokal") };
        var mCopyRemote = new MenuItem { Header = L.T("Salin alamat remote") };

        mGoProc.Click += (_, _) =>
        {
            if (_connList.SelectedItem is ConnRowVm vm && vm.Row.Pid > 0)
                SelectProcessByPid(vm.Row.Pid);
        };

        mEnd.Click += async (_, _) =>
        {
            if (_connList.SelectedItem is not ConnRowVm vm || vm.Row.Pid <= 0) return;
            int pid = vm.Row.Pid;
            string name = vm.ProcessName;
            DateTime? started = _lastProcs.FirstOrDefault(p => p.Pid == pid)?.Started;
            if (TaskActions.IsProtected(pid, name))
            {
                SetActionStatus(L.T("Proses sistem dilindungi."), false);
                return;
            }
            string msg = L.F("Akhiri proses \"{0}\" (PID {1})?", name, pid);
            var confirm = MessageBox.Show(this, msg, L.T("Konfirmasi"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;

            var res = await Task.Run(() => TaskActions.End(pid, false, started));
            SetActionStatus(res.Msg, res.Ok);
            await SampleTickAsync();
            await LoadConnectionsAsync();
        };

        mCopyLocal.Click += (_, _) =>
        {
            if (_connList.SelectedItem is not ConnRowVm vm) return;
            try
            {
                Clipboard.SetText(vm.LocalText);
                SetActionStatus(L.T("Alamat disalin."), true);
            }
            catch { }
        };

        mCopyRemote.Click += (_, _) =>
        {
            if (_connList.SelectedItem is not ConnRowVm vm || vm.RemoteText == "—") return;
            try
            {
                Clipboard.SetText(vm.RemoteText);
                SetActionStatus(L.T("Alamat disalin."), true);
            }
            catch { }
        };

        cm.Items.Add(mGoProc);
        cm.Items.Add(mEnd);
        cm.Items.Add(new Separator());
        cm.Items.Add(mCopyLocal);
        cm.Items.Add(mCopyRemote);

        cm.Opened += (_, _) =>
        {
            var sel = _connList.SelectedItem as ConnRowVm;
            bool has = sel != null;
            bool validPid = has && sel.Row.Pid > 0;
            bool isProt = !validPid || TaskActions.IsProtected(sel.Row.Pid, sel.ProcessName);
            mGoProc.IsEnabled = validPid;
            mEnd.IsEnabled = validPid && !isProt;
            mCopyLocal.IsEnabled = has;
            mCopyRemote.IsEnabled = has && sel.RemoteText != "—";
        };
        return cm;
    }

    async Task LoadConnectionsAsync()
    {
        if (_connLoading) return;
        _connLoading = true;
        try
        {
            var pidInfo = new Dictionary<int, (string Name, string Path)>(_lastProcs.Count);
            foreach (var p in _lastProcs) pidInfo[p.Pid] = (p.Name, p.Path);

            var enriched = await Task.Run(() =>
            {
                var list = NetTable.List();
                var res = new List<(ConnRow Row, string ProcName, ImageSource Icon)>(list.Count);
                foreach (var r in list)
                {
                    string pname = r.Pid == 0 ? "System Idle"
                        : r.Pid == 4 ? "System"
                        : pidInfo.TryGetValue(r.Pid, out var info) ? info.Name : $"PID {r.Pid}";
                    ImageSource icon = null;
                    if (r.Pid > 4 && pidInfo.TryGetValue(r.Pid, out var pInfo) && !string.IsNullOrEmpty(pInfo.Path))
                        icon = AppInfo.Get(pInfo.Name, pInfo.Path).Icon;
                    res.Add((r, pname, icon));
                }
                return res;
            });
            if (_closed || !IsLoaded) return;

            _connRaw = enriched;
            _connLoaded = true;
            RenderConnections();
        }
        finally { _connLoading = false; }
    }

    void RenderConnections()
    {
        var sel = (_connList.SelectedItem as ConnRowVm)?.Row;
        _connVms.Clear();
        if (!_connLoaded)
        {
            _connEmptyTxt.Text = L.T("Memuat koneksi jaringan…");
            _connEmptyTxt.Visibility = Visibility.Visible;
            return;
        }

        string q = _searchBox.Text.Trim();
        IEnumerable<(ConnRow Row, string ProcName, ImageSource Icon)> query = _connRaw;
        if (_connFilter == ConnFilter.Listening)
            query = query.Where(x => x.Row.State == "LISTEN");
        else if (_connFilter == ConnFilter.Established)
            query = query.Where(x => x.Row.State == "ESTABLISHED");

        if (!string.IsNullOrEmpty(q))
        {
            query = query.Where(x =>
                x.Row.Proto.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Row.Local.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Row.Remote.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Row.State.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.ProcName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Row.Pid.ToString().Contains(q, StringComparison.Ordinal));
        }

        var items = query.ToList();
        items.Sort((a, b) =>
        {
            int cmp = _connSort switch
            {
                ConnSort.Proto => string.Compare(a.Row.Proto, b.Row.Proto, StringComparison.OrdinalIgnoreCase),
                ConnSort.Local => string.Compare(a.Row.Local, b.Row.Local, StringComparison.OrdinalIgnoreCase) is int lc && lc != 0 ? lc : a.Row.LocalPort.CompareTo(b.Row.LocalPort),
                ConnSort.Remote => string.Compare(a.Row.Remote, b.Row.Remote, StringComparison.OrdinalIgnoreCase) is int rc && rc != 0 ? rc : a.Row.RemotePort.CompareTo(b.Row.RemotePort),
                ConnSort.State => string.Compare(a.Row.State, b.Row.State, StringComparison.OrdinalIgnoreCase),
                ConnSort.Process => string.Compare(a.ProcName, b.ProcName, StringComparison.OrdinalIgnoreCase),
                ConnSort.Pid => a.Row.Pid.CompareTo(b.Row.Pid),
                _ => 0,
            };
            return _connSortAsc ? cmp : -cmp;
        });

        ConnRowVm restore = null;
        foreach (var (r, pname, icon) in items)
        {
            string local = FormatEndpoint(r.Local, r.LocalPort, _privacyMode);
            string remote = r.RemotePort == 0   // listeners and UDP have no peer
                ? "—"
                : FormatEndpoint(r.Remote, r.RemotePort, _privacyMode);

            var vm = new ConnRowVm
            {
                Row = r,
                Icon = icon,
                Proto = r.Proto,
                LocalText = local,
                RemoteText = remote,
                StateText = string.IsNullOrEmpty(r.State) ? "—" : r.State,
                StateBrush = r.State switch
                {
                    "ESTABLISHED" => UI.Good,
                    "LISTEN" => UI.Accent,
                    "SYN_SENT" or "SYN_RCVD" or "CLOSE_WAIT" => UI.Warn,
                    _ => UI.Dim,
                },
                StateTextBrush = r.State is "ESTABLISHED" or "LISTEN" or "SYN_SENT" or "SYN_RCVD" or "CLOSE_WAIT" ? UI.Fg : UI.Dim,
                ProcessName = pname,
                PidText = r.Pid.ToString(),
            };
            _connVms.Add(vm);

            if (sel != null &&
                r.Pid == sel.Pid &&
                r.Proto == sel.Proto &&
                r.LocalPort == sel.LocalPort &&
                r.RemotePort == sel.RemotePort &&
                r.Local == sel.Local &&
                r.Remote == sel.Remote)
            {
                restore = vm;
            }
        }

        if (restore != null) _connList.SelectedItem = restore;

        _connCountTxt.Text = L.F("{0:N0} koneksi", _connVms.Count);
        _connEmptyTxt.Text = _connVms.Count == 0
            ? L.T(_connRaw.Count == 0 ? "Tidak ada koneksi aktif." : "Tidak ada koneksi yang cocok.")
            : "";
        _connEmptyTxt.Visibility = _connVms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    static string FormatEndpoint(string addr, int port, bool privacy)
    {
        if (string.IsNullOrEmpty(addr)) return port > 0 ? $":{port}" : "—";
        string host = privacy ? MaskIp(addr) : addr;
        if (host.Contains(':')) return $"[{host}]:{port}";
        return $"{host}:{port}";
    }

    sealed class ConnRowVm
    {
        public ConnRow Row { get; init; }
        public ImageSource Icon { get; init; }
        public string Proto { get; init; }
        public string LocalText { get; init; }
        public string RemoteText { get; init; }
        public string StateText { get; init; }
        public Brush StateBrush { get; init; }
        public Brush StateTextBrush { get; init; }
        public string ProcessName { get; init; }
        public string PidText { get; init; }
    }
}
