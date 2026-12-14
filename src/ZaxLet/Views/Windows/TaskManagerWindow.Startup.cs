using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
    enum StartupSort { Name, Publisher, Source, Command, Status }
    enum StartupFilter { All, Enabled, Disabled }

    readonly ObservableCollection<StartupRowVm> _startupVms = new();
    readonly ListBox _startupList = TaskManagerControls.MakeVirtListBox(SelectionMode.Single);
    readonly TextBlock _startupEmptyTxt = UI.T("Memuat item startup…", 12, UI.Dim);
    readonly TextBlock _startupCountTxt = UI.T("0 item", 13, UI.Fg, true);
    readonly Dictionary<StartupSort, TextBlock> _startupHdrs = new();
    readonly Dictionary<StartupFilter, Border> _startupChips = new();
    List<(StartupEntry Entry, ImageSource Icon)> _startupRaw = new();
    bool _startupLoaded, _startupLoading;
    StartupSort _startupSort = StartupSort.Name;
    bool _startupSortAsc = true;
    StartupFilter _startupFilter = StartupFilter.All;

    Grid BuildStartupPane()
    {
        var g = new Grid();
        var cardGrid = new Grid();
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var seg = MakeSegmentedFilter(_startupChips, new[]
        {
            (StartupFilter.All, "Semua"),
            (StartupFilter.Enabled, "Aktif"),
            (StartupFilter.Disabled, "Nonaktif"),
        }, _startupFilter, flt => { _startupFilter = flt; UpdateChipStyles(_startupChips, _startupFilter); RenderStartup(); });
        var topRow = BuildPageHeader(_startupCountTxt, seg);
        Grid.SetRow(topRow, 0);
        cardGrid.Children.Add(topRow);

        var hdr = BuildStartupHeader();
        Grid.SetRow(hdr, 1);
        cardGrid.Children.Add(hdr);

        _startupList.ItemsSource = _startupVms;
        _startupList.ItemTemplate = BuildStartupRowTemplate();
        _startupList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnStartupActionClick));
        _startupList.ContextMenu = BuildStartupContextMenu();

        var listHost = new Grid();
        listHost.Children.Add(_startupList);
        _startupEmptyTxt.HorizontalAlignment = HorizontalAlignment.Center;
        _startupEmptyTxt.VerticalAlignment = VerticalAlignment.Center;
        listHost.Children.Add(_startupEmptyTxt);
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

    UIElement BuildStartupHeader()
    {
        var hdr = new Grid { Margin = new Thickness(8, 2, 12, 6) };
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });

        AddStartupSortHdr(hdr, "Nama", StartupSort.Name, 0, HorizontalAlignment.Left);
        AddStartupSortHdr(hdr, "Penerbit", StartupSort.Publisher, 1, HorizontalAlignment.Left);
        AddStartupSortHdr(hdr, "Sumber", StartupSort.Source, 2, HorizontalAlignment.Left);
        AddStartupSortHdr(hdr, "Perintah", StartupSort.Command, 3, HorizontalAlignment.Left);
        AddStartupSortHdr(hdr, "Status", StartupSort.Status, 4, HorizontalAlignment.Left);
        AddStaticHdr(hdr, "Aksi", 5, HorizontalAlignment.Right);

        UpdateStartupHeaderLabels();
        return new Border { BorderBrush = UI.WinSep, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 3), Child = hdr };
    }

    void AddStartupSortHdr(Grid g, string title, StartupSort col, int idx, HorizontalAlignment align)
    {
        AddSortHdr(g, _startupHdrs, title, col, idx, align, () =>
        {
            if (_startupSort == col) _startupSortAsc = !_startupSortAsc;
            else { _startupSort = col; _startupSortAsc = true; }
            UpdateStartupHeaderLabels();
            RenderStartup();
        });
    }

    void UpdateStartupHeaderLabels() => UpdateSortHdrLabels(_startupHdrs, _startupSort, _startupSortAsc);

    static DataTemplate BuildStartupRowTemplate()
    {
        const string xaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Height="32" Margin="8,0">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="185"/>
                    <ColumnDefinition Width="150"/>
                    <ColumnDefinition Width="140"/>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="82"/>
                    <ColumnDefinition Width="76"/>
                </Grid.ColumnDefinitions>
                <Grid Grid.Column="0" Margin="0,0,8,0" VerticalAlignment="Center">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="Auto"/>
                        <ColumnDefinition Width="*"/>
                    </Grid.ColumnDefinitions>
                    <Image Grid.Column="0" Source="{Binding Icon}" Width="16" Height="16" Margin="0,0,7,0" VerticalAlignment="Center"/>
                    <TextBlock Grid.Column="1" Text="{Binding Name}" FontSize="12" FontWeight="SemiBold" Foreground="#FFF4F4F6" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
                </Grid>
                <TextBlock Grid.Column="1" Text="{Binding Publisher}" FontSize="11.5" Foreground="#A6FFFFFF" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="2" Text="{Binding Source}" FontSize="11.5" Foreground="#A6FFFFFF" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0"/>
                <TextBlock Grid.Column="3" Text="{Binding Command}" FontSize="11.5" Foreground="#8CFFFFFF" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" Margin="0,0,8,0" ToolTip="{Binding Command}"/>
                <StackPanel Grid.Column="4" Orientation="Horizontal" VerticalAlignment="Center">
                    <Ellipse Width="6" Height="6" Fill="{Binding StatusBrush}" VerticalAlignment="Center" Margin="0,0,6,0"/>
                    <TextBlock Text="{Binding StatusText}" FontSize="11.5" Foreground="{Binding StatusTextBrush}" VerticalAlignment="Center"/>
                </StackPanel>
                <Button Grid.Column="5" Tag="toggle" HorizontalAlignment="Right" VerticalAlignment="Center" Background="Transparent" BorderThickness="0" Padding="4,2" Cursor="Hand" ToolTip="{Binding BtnText}" AutomationProperties.Name="{Binding ToggleA11yName}">
                    <Button.Template>
                        <ControlTemplate TargetType="Button">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </ControlTemplate>
                    </Button.Template>
                    <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                        <TextBlock Text="&#xEA18;" Visibility="{Binding AdminVis}" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="11" Foreground="#FFFFC533" VerticalAlignment="Center" Margin="0,0,6,0"/>
                        <Border Width="32" Height="18" CornerRadius="9" Background="{Binding SwitchTrackBg}" BorderBrush="{Binding SwitchTrackBorder}" BorderThickness="1" VerticalAlignment="Center">
                            <Ellipse Width="12" Height="12" Fill="{Binding SwitchThumbBg}" HorizontalAlignment="{Binding SwitchThumbAlign}" VerticalAlignment="Center" Margin="2,0"/>
                        </Border>
                    </StackPanel>
                </Button>
            </Grid>
        </DataTemplate>
        """;
        return (DataTemplate)XamlReader.Parse(xaml);
    }

    ContextMenu BuildStartupContextMenu()
    {
        var cm = new ContextMenu();
        var mToggle = new MenuItem { Header = L.T("Nonaktifkan") };
        var mLoc = new MenuItem { Header = L.T("Buka lokasi file") };
        var mCopy = new MenuItem { Header = L.T("Salin perintah") };

        mToggle.Click += async (_, _) =>
        {
            if (_startupList.SelectedItem is not StartupRowVm vm) return;
            var entry = vm.Entry;
            var res = await Task.Run(() => StartupList.SetEnabled(entry, !entry.Enabled));
            SetActionStatus(res.Msg, res.Ok);
            await LoadStartupAsync();
        };

        mLoc.Click += (_, _) =>
        {
            if (_startupList.SelectedItem is not StartupRowVm vm) return;
            string path = ResolveStartupFilePath(vm.Entry.Command);
            if (!string.IsNullOrEmpty(path))
            {
                try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
            }
            else
            {
                SetActionStatus(L.T("Lokasi file tidak ditemukan."), false);
            }
        };

        mCopy.Click += (_, _) =>
        {
            if (_startupList.SelectedItem is not StartupRowVm vm) return;
            try
            {
                Clipboard.SetText(_privacyMode ? MaskCommandLine(vm.Entry.Command) : vm.Entry.Command);
                SetActionStatus(L.T("Perintah disalin."), true);
            }
            catch { }
        };

        cm.Items.Add(mToggle);
        cm.Items.Add(new Separator());
        cm.Items.Add(mLoc);
        cm.Items.Add(mCopy);

        cm.Opened += (_, _) =>
        {
            var sel = _startupList.SelectedItem as StartupRowVm;
            bool has = sel != null;
            mToggle.IsEnabled = has;
            if (has) mToggle.Header = L.T(sel.Entry.Enabled ? "Nonaktifkan" : "Aktifkan");
            mLoc.IsEnabled = has && !string.IsNullOrEmpty(ResolveStartupFilePath(sel.Entry.Command));
            mCopy.IsEnabled = has && !string.IsNullOrEmpty(sel.Entry.Command);
        };

        return cm;
    }

    static string ResolveStartupFilePath(string command) => StartupList.ResolveFilePath(command);

    async void OnStartupActionClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button btn || (string)btn.Tag != "toggle" || btn.DataContext is not StartupRowVm vm) return;
        e.Handled = true;
        btn.IsEnabled = false;
        try
        {
            var entry = vm.Entry;
            var res = await Task.Run(() => StartupList.SetEnabled(entry, !entry.Enabled));
            SetActionStatus(res.Msg, res.Ok);
            await LoadStartupAsync();
        }
        finally
        {
            btn.IsEnabled = true;
        }
    }

    async Task LoadStartupAsync()
    {
        if (_startupLoading) return;
        _startupLoading = true;
        try
        {
            var list = await Task.Run(() =>
            {
                var entries = StartupList.List();
                var enriched = new List<(StartupEntry Entry, ImageSource Icon)>(entries.Count);
                foreach (var e in entries)
                {
                    ImageSource icon = null;
                    string path = StartupList.ResolveFilePath(e.Command);
                    if (!string.IsNullOrEmpty(path))
                    {
                        icon = AppInfo.Get(path, path).Icon;
                    }
                    enriched.Add((e, icon));
                }
                return enriched;
            });
            if (_closed || !IsLoaded) return;
            _startupRaw = list;
            _startupLoaded = true;
            RenderStartup();
        }
        finally { _startupLoading = false; }
    }

    void RenderStartup()
    {
        var sel = _startupList.SelectedItem as StartupRowVm;
        string selName = sel?.Entry.Name;
        string selSource = sel?.Entry.Source;

        _startupVms.Clear();
        if (!_startupLoaded)
        {
            _startupEmptyTxt.Text = L.T("Memuat item startup…");
            _startupEmptyTxt.Visibility = Visibility.Visible;
            return;
        }

        string q = _searchBox.Text.Trim();
        IEnumerable<(StartupEntry Entry, ImageSource Icon)> query = _startupRaw;
        if (_startupFilter == StartupFilter.Enabled)
            query = query.Where(x => x.Entry.Enabled);
        else if (_startupFilter == StartupFilter.Disabled)
            query = query.Where(x => !x.Entry.Enabled);

        if (!string.IsNullOrEmpty(q))
        {
            query = query.Where(x =>
                x.Entry.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Entry.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Entry.Source.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Entry.Command.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var items = query.ToList();
        items.Sort((a, b) =>
        {
            int cmp = _startupSort switch
            {
                StartupSort.Name => string.Compare(a.Entry.Name, b.Entry.Name, StringComparison.OrdinalIgnoreCase),
                StartupSort.Publisher => string.Compare(a.Entry.Publisher, b.Entry.Publisher, StringComparison.OrdinalIgnoreCase),
                StartupSort.Source => string.Compare(a.Entry.Source, b.Entry.Source, StringComparison.OrdinalIgnoreCase),
                StartupSort.Command => string.Compare(a.Entry.Command, b.Entry.Command, StringComparison.OrdinalIgnoreCase),
                StartupSort.Status => a.Entry.Enabled.CompareTo(b.Entry.Enabled),
                _ => 0,
            };
            return _startupSortAsc ? cmp : -cmp;
        });

        StartupRowVm restore = null;
        foreach (var (e, icon) in items)
        {
            string btnText = L.T(e.Enabled ? "Nonaktifkan" : "Aktifkan");
            var vm = new StartupRowVm
            {
                Entry = e,
                Icon = icon,
                Name = e.Name,
                Publisher = e.Publisher,
                Source = e.Source,
                Command = _privacyMode ? MaskCommandLine(e.Command) : e.Command,
                StatusText = L.T(e.Enabled ? "Aktif" : "Nonaktif"),
                StatusBrush = e.Enabled ? UI.Good : UI.Dim,
                StatusTextBrush = e.Enabled ? UI.Fg : UI.Dim,
                BtnText = btnText,
                ToggleA11yName = $"{btnText}: {e.Name}",
                AdminVis = e.NeedsAdmin ? Visibility.Visible : Visibility.Collapsed,
                SwitchTrackBg = e.Enabled ? UI.Accent : UI.WinBg,
                SwitchTrackBorder = e.Enabled ? UI.Accent : UI.WinSep,
                SwitchThumbBg = e.Enabled ? Brushes.White : UI.Dim,
                SwitchThumbAlign = e.Enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            _startupVms.Add(vm);
            if (selName != null &&
                string.Equals(e.Name, selName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.Source, selSource, StringComparison.OrdinalIgnoreCase))
            {
                restore = vm;
            }
        }

        if (restore != null) _startupList.SelectedItem = restore;

        _startupCountTxt.Text = L.F("{0:N0} item", _startupVms.Count);
        _startupEmptyTxt.Text = _startupVms.Count == 0
            ? L.T(_startupRaw.Count == 0 ? "Tidak ada item startup." : "Tidak ada item startup yang cocok.")
            : "";
        _startupEmptyTxt.Visibility = _startupVms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    sealed class StartupRowVm
    {
        public StartupEntry Entry { get; init; }
        public ImageSource Icon { get; init; }
        public string Name { get; init; }
        public string Publisher { get; init; }
        public string Source { get; init; }
        public string Command { get; init; }
        public string StatusText { get; init; }
        public Brush StatusBrush { get; init; }
        public Brush StatusTextBrush { get; init; }
        public string BtnText { get; init; }
        public string ToggleA11yName { get; init; }
        public Visibility AdminVis { get; init; }
        public Brush SwitchTrackBg { get; init; }
        public Brush SwitchTrackBorder { get; init; }
        public Brush SwitchThumbBg { get; init; }
        public HorizontalAlignment SwitchThumbAlign { get; init; }
    }
}
