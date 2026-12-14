using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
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
    enum SvcSort { Name, DisplayName, State, Pid, StartType, Description }
    enum SvcFilter { All, Running, Stopped }

    readonly ObservableCollection<ServiceRowVm> _svcVms = new();
    readonly ListBox _svcList = TaskManagerControls.MakeVirtListBox(SelectionMode.Single);
    readonly TextBlock _svcEmptyTxt = UI.T("Memuat daftar layanan…", 12, UI.Dim);
    readonly TextBlock _svcCountTxt = UI.T("0 layanan", 13, UI.Fg, true);
    readonly Dictionary<SvcSort, TextBlock> _svcHdrs = new();
    readonly Dictionary<SvcFilter, Border> _svcChips = new();
    List<(ServiceRow Row, ImageSource Icon)> _svcRaw = new();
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

        // Filter bar: count on left, segmented state filter on right
        var seg = MakeSegmentedFilter(_svcChips, new[]
        {
            (SvcFilter.All, "Semua"),
            (SvcFilter.Running, "Berjalan"),
            (SvcFilter.Stopped, "Berhenti"),
        }, _svcFilter, flt => { _svcFilter = flt; UpdateChipStyles(_svcChips, _svcFilter); RenderServices(); });
        var topRow = BuildPageHeader(_svcCountTxt, seg);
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
            CornerRadius = new CornerRadius(8),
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
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        AddSvcSortHdr(g, "Nama", SvcSort.Name, 0, HorizontalAlignment.Left);
        AddSvcSortHdr(g, "Nama tampilan", SvcSort.DisplayName, 1, HorizontalAlignment.Left);
        AddSvcSortHdr(g, "Status", SvcSort.State, 2, HorizontalAlignment.Left);
        AddSvcSortHdr(g, "PID", SvcSort.Pid, 3, HorizontalAlignment.Right);
        AddSvcSortHdr(g, "Jenis startup", SvcSort.StartType, 4, HorizontalAlignment.Left);
        AddSvcSortHdr(g, "Deskripsi", SvcSort.Description, 5, HorizontalAlignment.Left);

        UpdateSvcHeaderLabels();
        return new Border { BorderBrush = UI.WinSep, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 3), Child = g };
    }

    void AddSvcSortHdr(Grid g, string title, SvcSort col, int idx, HorizontalAlignment align)
    {
        AddSortHdr(g, _svcHdrs, title, col, idx, align, () =>
        {
            if (_svcSort == col) _svcSortAsc = !_svcSortAsc;
            else { _svcSort = col; _svcSortAsc = true; }
            UpdateSvcHeaderLabels();
            RenderServices();
        });
    }

    void UpdateSvcHeaderLabels() => UpdateSortHdrLabels(_svcHdrs, _svcSort, _svcSortAsc);

    static DataTemplate BuildLayananRowTemplate()
    {
        const string xaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Height="32" Margin="8,0">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="170"/>
                    <ColumnDefinition Width="210"/>
                    <ColumnDefinition Width="90"/>
                    <ColumnDefinition Width="64"/>
                    <ColumnDefinition Width="105"/>
                    <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>
                <Grid Grid.Column="0" Margin="0,0,8,0" VerticalAlignment="Center">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="Auto"/>
                        <ColumnDefinition Width="*"/>
                    </Grid.ColumnDefinitions>
                    <Image Grid.Column="0" Source="{Binding Icon}" Width="16" Height="16" Margin="0,0,7,0" VerticalAlignment="Center"/>
                    <TextBlock Grid.Column="1" Text="{Binding Name}" FontSize="12" Foreground="#FFF4F4F6" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
                </Grid>
                <TextBlock Grid.Column="1" Text="{Binding DisplayName}" FontSize="12" Foreground="#A6FFFFFF" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0"/>
                <StackPanel Grid.Column="2" Orientation="Horizontal" VerticalAlignment="Center">
                    <Ellipse Width="6" Height="6" Fill="{Binding StateBrush}" VerticalAlignment="Center" Margin="0,0,6,0"/>
                    <TextBlock Text="{Binding StateText}" FontSize="11.5" Foreground="{Binding StateTextBrush}" VerticalAlignment="Center"/>
                </StackPanel>
                <TextBlock Grid.Column="3" Text="{Binding PidText}" FontSize="11.5" Typography.NumeralAlignment="Tabular" Foreground="#A6FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="4" Text="{Binding StartTypeText}" FontSize="11.5" Foreground="#8CFFFFFF" VerticalAlignment="Center" Margin="8,0,8,0"/>
                <TextBlock Grid.Column="5" Text="{Binding Description}" FontSize="11.5" Foreground="#8CFFFFFF" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" ToolTip="{Binding Description}"/>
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
            var list = await Task.Run(() =>
            {
                var rows = ServiceList.List();
                var enriched = new List<(ServiceRow Row, ImageSource Icon)>(rows.Count);
                foreach (var s in rows)
                {
                    ImageSource icon = null;
                    if (!string.IsNullOrEmpty(s.BinaryPath))
                    {
                        icon = AppInfo.Get(s.BinaryPath, s.BinaryPath).Icon;
                    }
                    enriched.Add((s, icon));
                }
                return enriched;
            });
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
        IEnumerable<(ServiceRow Row, ImageSource Icon)> query = _svcRaw;
        if (_svcFilter == SvcFilter.Running)
            query = query.Where(s => s.Row.State == "Running");
        else if (_svcFilter == SvcFilter.Stopped)
            query = query.Where(s => s.Row.State == "Stopped");

        if (!string.IsNullOrEmpty(q))
        {
            query = query.Where(s =>
                s.Row.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.Row.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.Row.State.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.Row.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var items = query.ToList();
        items.Sort((a, b) =>
        {
            int cmp = _svcSort switch
            {
                SvcSort.Name => string.Compare(a.Row.Name, b.Row.Name, StringComparison.OrdinalIgnoreCase),
                SvcSort.DisplayName => string.Compare(a.Row.DisplayName, b.Row.DisplayName, StringComparison.OrdinalIgnoreCase),
                SvcSort.State => string.Compare(a.Row.State, b.Row.State, StringComparison.OrdinalIgnoreCase),
                SvcSort.Pid => a.Row.Pid.CompareTo(b.Row.Pid),
                SvcSort.StartType => string.Compare(a.Row.StartType, b.Row.StartType, StringComparison.OrdinalIgnoreCase),
                SvcSort.Description => string.Compare(a.Row.Description, b.Row.Description, StringComparison.OrdinalIgnoreCase),
                _ => 0,
            };
            return _svcSortAsc ? cmp : -cmp;
        });

        ServiceRowVm restore = null;
        foreach (var (s, icon) in items)
        {
            var vm = new ServiceRowVm
            {
                Row = s,
                Icon = icon,
                Name = s.Name,
                DisplayName = s.DisplayName,
                Description = s.Description,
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
                StateTextBrush = s.State is "Running" or "Paused" or "Pending" ? UI.Fg : UI.Dim,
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
        public ImageSource Icon { get; init; }
        public string Name { get; init; }
        public string DisplayName { get; init; }
        public string Description { get; init; }
        public string StateText { get; init; }
        public Brush StateBrush { get; init; }
        public Brush StateTextBrush { get; init; }
        public string PidText { get; init; }
        public string StartTypeText { get; init; }
    }
}
