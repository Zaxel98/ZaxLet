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

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{
    enum SvcSort { Name, DisplayName, State, Pid, StartType }
    enum SvcFilter { All, Running, Stopped }

    readonly ObservableCollection<ServiceRowVm> _svcVms = new();
    readonly ListBox _svcList = TaskManagerControls.MakeVirtListBox(SelectionMode.Single);
    readonly TextBlock _svcEmptyTxt = UI.T("Memuat daftar layanan…", 12, UI.Dim);
    readonly TextBlock _svcCountTxt = UI.T("0 layanan", 13, UI.Fg, true);
    readonly Dictionary<SvcSort, TextBlock> _svcHdrs = new();
    readonly Dictionary<SvcFilter, Border> _svcChips = new();
    List<ServiceRow> _svcRaw = new();
    bool _svcLoaded, _svcLoading;
    SvcSort _svcSort = SvcSort.DisplayName;
    bool _svcSortAsc = true;
    SvcFilter _svcFilter = SvcFilter.All;

    Grid BuildLayananPane()
    {
        var g = new Grid();
        var cardGrid = new Grid();
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Filter bar: count on left, state chips on right
        var topRow = new DockPanel { Margin = new Thickness(8, 2, 8, 6) };
        var chipBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (f, lbl) in new[]
        {
            (SvcFilter.All, "Semua"),
            (SvcFilter.Running, "Berjalan"),
            (SvcFilter.Stopped, "Berhenti"),
        })
        {
            var flt = f;
            var btn = MakeChipBtn(lbl, () => { _svcFilter = flt; UpdateChipStyles(_svcChips, _svcFilter); RenderServices(); });
            _svcChips[flt] = btn;
            chipBar.Children.Add(btn);
        }
        UpdateChipStyles(_svcChips, _svcFilter);
        DockPanel.SetDock(chipBar, Dock.Right);
        topRow.Children.Add(chipBar);

        Typography.SetNumeralAlignment(_svcCountTxt, FontNumeralAlignment.Tabular);
        topRow.Children.Add(_svcCountTxt);
        Grid.SetRow(topRow, 0);
        cardGrid.Children.Add(topRow);

        var hdr = BuildLayananHeader();
        Grid.SetRow(hdr, 1);
        cardGrid.Children.Add(hdr);

        _svcList.ItemsSource = _svcVms;
        _svcList.ItemTemplate = BuildLayananRowTemplate();
        _svcList.ContextMenu = BuildLayananContextMenu();

        var listHost = new Grid();
        listHost.Children.Add(_svcList);
        _svcEmptyTxt.HorizontalAlignment = HorizontalAlignment.Center;
        _svcEmptyTxt.VerticalAlignment = VerticalAlignment.Center;
        listHost.Children.Add(_svcEmptyTxt);
        Grid.SetRow(listHost, 2);
        cardGrid.Children.Add(listHost);

        g.Children.Add(new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(10),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 6, 6, 4),
            Child = cardGrid,
        });
        return g;
    }

    UIElement BuildLayananHeader()
    {
        var g = new Grid { Margin = new Thickness(8, 2, 12, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

        AddSvcSortHdr(g, "Nama", SvcSort.Name, 0, HorizontalAlignment.Left);
        AddSvcSortHdr(g, "Nama tampilan", SvcSort.DisplayName, 1, HorizontalAlignment.Left);
        AddSvcSortHdr(g, "Status", SvcSort.State, 2, HorizontalAlignment.Left);
        AddSvcSortHdr(g, "PID", SvcSort.Pid, 3, HorizontalAlignment.Right);
        AddSvcSortHdr(g, "Jenis startup", SvcSort.StartType, 4, HorizontalAlignment.Left);

        UpdateSvcHeaderLabels();
        return new Border { BorderBrush = UI.WinSep, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 3), Child = g };
    }

    void AddSvcSortHdr(Grid g, string title, SvcSort col, int idx, HorizontalAlignment align)
    {
        var tb = UI.T(title, 10.5, UI.Dim, true);
        tb.Tag = L.T(title);
        var btn = new Button
        {
            Content = tb,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
            HorizontalAlignment = align,
            Cursor = Cursors.Hand,
        };
        btn.Click += (_, _) =>
        {
            if (_svcSort == col) _svcSortAsc = !_svcSortAsc;
            else { _svcSort = col; _svcSortAsc = true; }
            UpdateSvcHeaderLabels();
            RenderServices();
        };
        _svcHdrs[col] = tb;
        Grid.SetColumn(btn, idx);
        g.Children.Add(btn);
    }

    void UpdateSvcHeaderLabels()
    {
        foreach (var (col, tb) in _svcHdrs)
        {
            string baseText = (string)tb.Tag;
            tb.Text = col == _svcSort ? baseText + (_svcSortAsc ? " ▲" : " ▼") : baseText;
            tb.Foreground = col == _svcSort ? UI.Fg : UI.Dim;
        }
    }

    static DataTemplate BuildLayananRowTemplate()
    {
        const string xaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Height="28" Margin="8,0">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="175"/>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="95"/>
                    <ColumnDefinition Width="70"/>
                    <ColumnDefinition Width="110"/>
                </Grid.ColumnDefinitions>
                <TextBlock Grid.Column="0" Text="{Binding Name}" FontSize="12" Foreground="#FFF4F4F6" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="1" Text="{Binding DisplayName}" FontSize="12" Foreground="#A6FFFFFF" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="2" Text="{Binding StateText}" FontSize="11.5" FontWeight="SemiBold" Foreground="{Binding StateBrush}" VerticalAlignment="Center"/>
                <TextBlock Grid.Column="3" Text="{Binding PidText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="4" Text="{Binding StartTypeText}" FontSize="11.5" Foreground="#8CFFFFFF" VerticalAlignment="Center" Margin="8,0,0,0"/>
            </Grid>
        </DataTemplate>
        """;
        return (DataTemplate)XamlReader.Parse(xaml);
    }

    ContextMenu BuildLayananContextMenu()
    {
        var cm = new ContextMenu();
        var mStart = new MenuItem { Header = L.T("Mulai") };
        var mStop = new MenuItem { Header = L.T("Hentikan") };
        var mRestart = new MenuItem { Header = L.T("Mulai ulang") };
        var mGoProc = new MenuItem { Header = L.T("Buka proses") };

        mStart.Click += (_, _) => RunServiceAction("start");
        mStop.Click += (_, _) => RunServiceAction("stop");
        mRestart.Click += (_, _) => RunServiceAction("restart");
        mGoProc.Click += (_, _) =>
        {
            if (_svcList.SelectedItem is ServiceRowVm vm && vm.Row.Pid > 0)
                SelectProcessByPid(vm.Row.Pid);
        };

        cm.Items.Add(mStart);
        cm.Items.Add(mStop);
        cm.Items.Add(mRestart);
        cm.Items.Add(new Separator());
        cm.Items.Add(mGoProc);

        cm.Opened += (_, _) =>
        {
            var sel = _svcList.SelectedItem as ServiceRowVm;
            bool has = sel != null;
            string st = sel?.Row.State ?? "";
            mStart.IsEnabled = has && st != "Running" && st != "Pending";
            mStop.IsEnabled = has && (st == "Running" || st == "Paused");
            mRestart.IsEnabled = has && st == "Running";
            mGoProc.IsEnabled = has && sel.Row.Pid > 0;
        };
        return cm;
    }

    async void RunServiceAction(string verb)
    {
        if (_svcList.SelectedItem is not ServiceRowVm vm) return;
        var row = vm.Row;

        if (verb is "stop" or "restart")
        {
            string msg = verb == "stop"
                ? L.F("Hentikan layanan \"{0}\" ({1})?", row.DisplayName, row.Name)
                : L.F("Mulai ulang layanan \"{0}\" ({1})?", row.DisplayName, row.Name);
            var confirm = MessageBox.Show(this, msg, L.T("Konfirmasi"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;
        }

        SetActionStatus(L.F("Menjalankan perintah pada {0}…", row.Name), null);
        var res = await Task.Run(() => ServiceList.Control(row.Name, verb));
        SetActionStatus(res.Msg, res.Ok);
        await LoadServicesAsync();
    }

    async Task LoadServicesAsync()
    {
        if (_svcLoading) return;
        _svcLoading = true;
        try
        {
            var list = await Task.Run(() => ServiceList.List());
            if (_closed || !IsLoaded) return;
            _svcRaw = list;
            _svcLoaded = true;
            RenderServices();
        }
        finally { _svcLoading = false; }
    }

    void RenderServices()
    {
        string selName = (_svcList.SelectedItem as ServiceRowVm)?.Name;
        _svcVms.Clear();
        if (!_svcLoaded)
        {
            _svcEmptyTxt.Text = L.T("Memuat daftar layanan…");
            _svcEmptyTxt.Visibility = Visibility.Visible;
            return;
        }

        string q = _searchBox.Text.Trim();
        IEnumerable<ServiceRow> query = _svcRaw;
        if (_svcFilter == SvcFilter.Running)
            query = query.Where(s => s.State == "Running");
        else if (_svcFilter == SvcFilter.Stopped)
            query = query.Where(s => s.State == "Stopped");

        if (!string.IsNullOrEmpty(q))
        {
            query = query.Where(s =>
                s.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.State.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var items = query.ToList();
        items.Sort((a, b) =>
        {
            int cmp = _svcSort switch
            {
                SvcSort.Name => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                SvcSort.DisplayName => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase),
                SvcSort.State => string.Compare(a.State, b.State, StringComparison.OrdinalIgnoreCase),
                SvcSort.Pid => a.Pid.CompareTo(b.Pid),
                SvcSort.StartType => string.Compare(a.StartType, b.StartType, StringComparison.OrdinalIgnoreCase),
                _ => 0,
            };
            return _svcSortAsc ? cmp : -cmp;
        });

        ServiceRowVm restore = null;
        foreach (var s in items)
        {
            var vm = new ServiceRowVm
            {
                Row = s,
                Name = s.Name,
                DisplayName = s.DisplayName,
                StateText = L.T(s.State switch
                {
                    "Running" => "Berjalan",
                    "Stopped" => "Berhenti",
                    "Paused" => "Dijeda",
                    "Pending" => "Menunggu",
                    _ => s.State
                }),
                StateBrush = s.State switch
                {
                    "Running" => UI.Good,
                    "Paused" or "Pending" => UI.Warn,
                    _ => UI.Dim,
                },
                PidText = s.Pid > 0 ? s.Pid.ToString() : "—",
                StartTypeText = string.IsNullOrEmpty(s.StartType) ? "—" : L.T(s.StartType switch
                {
                    "Boot" => "Boot",
                    "System" => "Sistem",
                    "Auto" => "Otomatis",
                    "Manual" => "Manual",
                    "Disabled" => "Dinonaktifkan",
                    _ => s.StartType
                }),
            };
            _svcVms.Add(vm);
            if (selName != null && string.Equals(vm.Name, selName, StringComparison.OrdinalIgnoreCase))
                restore = vm;
        }

        if (restore != null) _svcList.SelectedItem = restore;

        _svcCountTxt.Text = L.F("{0:N0} layanan", _svcVms.Count);
        _svcEmptyTxt.Text = _svcVms.Count == 0
            ? L.T(_svcRaw.Count == 0 ? "Tidak ada layanan ditemukan." : "Tidak ada layanan yang cocok.")
            : "";
        _svcEmptyTxt.Visibility = _svcVms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    sealed class ServiceRowVm
    {
        public ServiceRow Row { get; init; }
        public string Name { get; init; }
        public string DisplayName { get; init; }
        public string StateText { get; init; }
        public Brush StateBrush { get; init; }
        public string PidText { get; init; }
        public string StartTypeText { get; init; }
    }
}
