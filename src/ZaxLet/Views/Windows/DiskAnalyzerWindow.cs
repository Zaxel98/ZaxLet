using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace ZaxLet;

/// <summary>Folder Size Explorer-style disk analyzer window with parallel scanner, virtualized list, and auto-Locksmith.</summary>
public sealed class DiskAnalyzerWindow : Window
{
    static DiskAnalyzerWindow _cur;

    public sealed class DiskRowVm
    {
        public DiskAnalyzer.DiskEntry Entry { get; init; }
        public string Glyph { get; init; }
        public Brush IconBrush { get; init; }
        public FontWeight NameWeight { get; init; }
        public string Name => Entry.Name;
        public string SizeText { get; init; }
        public Brush SizeBrush { get; init; }
        public string FilesText { get; init; }
        public string DirsText { get; init; }
        public string ModText { get; init; }
        public GridLength BarFill { get; init; }
        public GridLength BarRest { get; init; }
        public Brush BarBrush { get; init; }
    }

    sealed record DriveCard(string Root, string Label, long Used, long Total, double Frac);

    readonly TextBox _pathBox = new()
    {
        Background = UI.WinCard,
        Foreground = UI.Fg,
        CaretBrush = UI.Fg,
        BorderBrush = UI.WinSep,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(9, 5, 9, 5),
        FontSize = 12,
        VerticalContentAlignment = VerticalAlignment.Center,
    };
    readonly StackPanel _drives = new();
    readonly ListBox _list = new()
    {
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };
    readonly TextBlock _statusTxt = UI.T("", 11.5, UI.Dim);
    readonly Dictionary<string, Border> _unitBtns = new();
    readonly Stack<string> _back = new(), _fwd = new();

    string _dir, _unit = "Auto";
    CancellationTokenSource _cts;
    List<DiskAnalyzer.DiskEntry> _items = new();
    List<DriveCard> _driveCache = new();
    Stopwatch _sw;
    int _uiQueued;
    bool _mftDeclined;

    public static void Show(string dir = null)
    {
        if (_cur != null)
        {
            if (!string.IsNullOrWhiteSpace(dir)) _cur.Navigate(dir, pushHistory: true);
            _cur.Activate();
            return;
        }
        _cur = new DiskAnalyzerWindow(dir);
        ((Window)_cur).Show();
    }

    DiskAnalyzerWindow(string initialDir)
    {
        Title = L.T("Analisis Ruang Disk — ZaxLet");
        Width = 880;
        Height = 560;
        MinWidth = 680;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UI.WinBg;
        Foreground = UI.Fg;

        VirtualizingPanel.SetIsVirtualizing(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.ItemContainerStyle = RowItemStyle();
        _list.ItemTemplate = BuildRowTemplate();
        _list.MouseDoubleClick += (_, e) =>
        {
            if (_list.SelectedItem is DiskRowVm vm && vm.Entry.IsDir) Navigate(vm.Entry.Path, pushHistory: true);
        };
        _list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowActionClick));

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var navBtns = new StackPanel { Orientation = Orientation.Horizontal };
        navBtns.Children.Add(NavBtn("←", GoBack, "Mundur"));
        navBtns.Children.Add(NavBtn("→", GoForward, "Maju"));
        navBtns.Children.Add(NavBtn("↑", GoUp, "Naik"));
        navBtns.Children.Add(NavBtn("↻", () => { _mftDeclined = false; Scan(force: true); }, "Pindai ulang"));
        DockPanel.SetDock(navBtns, Dock.Left);
        bar.Children.Add(navBtns);

        var unitRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
        foreach (var u in new[] { "Auto", "MB", "GB" })
        {
            var unit = u;
            var ub = UI.Btn(UI.T(u, 11, UI.Fg, true), () => SetUnit(unit), UI.WinCard, 6, new Thickness(8, 5, 8, 5));
            ub.Margin = new Thickness(4, 0, 0, 0);
            _unitBtns[u] = ub;
            unitRow.Children.Add(ub);
        }
        DockPanel.SetDock(unitRow, Dock.Right);
        bar.Children.Add(unitRow);

        _pathBox.Margin = new Thickness(8, 0, 0, 0);
        _pathBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Navigate(_pathBox.Text.Trim(), pushHistory: true); }
        };
        bar.Children.Add(_pathBox);
        Grid.SetRow(bar, 0);
        root.Children.Add(bar);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var sideWrap = new StackPanel();
        var pcLbl = UI.T("This PC", 11, UI.Dim, true);
        pcLbl.Margin = new Thickness(4, 0, 0, 8);
        sideWrap.Children.Add(pcLbl);
        sideWrap.Children.Add(_drives);
        var sideBox = new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sideWrap },
        };
        Grid.SetColumn(sideBox, 0);
        body.Children.Add(sideBox);

        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var hdr = BuildHeader();
        Grid.SetRow(hdr, 0);
        mainGrid.Children.Add(hdr);

        Grid.SetRow(_list, 1);
        mainGrid.Children.Add(_list);

        var mainBox = new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 6, 8, 6),
            Child = mainGrid,
        };
        Grid.SetColumn(mainBox, 2);
        body.Children.Add(mainBox);

        Grid.SetRow(body, 1);
        root.Children.Add(body);

        _statusTxt.Margin = new Thickness(2, 8, 0, 0);
        Grid.SetRow(_statusTxt, 2);
        root.Children.Add(_statusTxt);

        Content = root;
        Closed += (_, _) => { _cts?.Cancel(); _cts?.Dispose(); _cur = null; };

        SetUnit("Auto");
        _statusTxt.Text = L.T("Memuat daftar drive…");

        Loaded += (_, _) =>
        {
            var startDir = !string.IsNullOrWhiteSpace(initialDir) ? initialDir : "C:\\";
            Navigate(startDir, pushHistory: false);

            _ = Task.Run(() =>
            {
                var list = new List<DriveCard>();
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType is DriveType.Network or DriveType.CDRom) continue;
                        if (!d.IsReady) continue;
                        long total = Math.Max(1, d.TotalSize);
                        long used = Math.Max(0, total - d.TotalFreeSpace);
                        var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel;
                        list.Add(new DriveCard(d.RootDirectory.FullName, label, used, total, Math.Clamp((double)used / total, 0.02, 1.0)));
                    }
                    catch { }
                }
                return list;
            }).ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                if (!IsLoaded) return;
                _driveCache = t.IsFaulted ? new() : t.Result;
                RenderDrives();
            }));
        };
    }

    static Style RowItemStyle()
    {
        var st = new Style(typeof(ListBoxItem));
        st.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
        st.Setters.Add(new Setter(MarginProperty, new Thickness(0)));
        st.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        st.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        st.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        var tpl = new ControlTemplate(typeof(ListBoxItem));
        tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        st.Setters.Add(new Setter(TemplateProperty, tpl));
        return st;
    }

    static DataTemplate BuildRowTemplate()
    {
        const string xaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Border CornerRadius="6" Padding="8,5" Margin="0,1" Background="Transparent">
                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="*"/>
                        <ColumnDefinition Width="90"/>
                        <ColumnDefinition Width="68"/>
                        <ColumnDefinition Width="62"/>
                        <ColumnDefinition Width="84"/>
                        <ColumnDefinition Width="62"/>
                    </Grid.ColumnDefinitions>
                    <Grid Grid.Column="0" VerticalAlignment="Center">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="Auto"/>
                            <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>
                        <TextBlock Text="{Binding Glyph}" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="13" Foreground="{Binding IconBrush}" Margin="0,0,8,0" VerticalAlignment="Center"/>
                        <StackPanel Grid.Column="1" VerticalAlignment="Center">
                            <TextBlock Text="{Binding Name}" FontSize="12" FontWeight="{Binding NameWeight}" Foreground="#FFE8EAED" TextTrimming="CharacterEllipsis"/>
                            <Grid Height="3" Margin="0,3,10,0" Background="#26FFFFFF" ClipToBounds="True">
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="{Binding BarFill}"/>
                                    <ColumnDefinition Width="{Binding BarRest}"/>
                                </Grid.ColumnDefinitions>
                                <Border Background="{Binding BarBrush}" CornerRadius="1.5"/>
                            </Grid>
                        </StackPanel>
                    </Grid>
                    <TextBlock Grid.Column="1" Text="{Binding SizeText}" FontSize="11.5" Foreground="{Binding SizeBrush}" HorizontalAlignment="Right" VerticalAlignment="Center"/>
                    <TextBlock Grid.Column="2" Text="{Binding FilesText}" FontSize="11" Foreground="#99FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center"/>
                    <TextBlock Grid.Column="3" Text="{Binding DirsText}" FontSize="11" Foreground="#99FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center"/>
                    <TextBlock Grid.Column="4" Text="{Binding ModText}" FontSize="11" Foreground="#99FFFFFF" HorizontalAlignment="Right" VerticalAlignment="Center"/>
                    <StackPanel Grid.Column="5" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Center">
                        <Button Tag="exp" Background="#26FFFFFF" BorderThickness="0" Padding="6,4" Cursor="Hand">
                            <TextBlock Text="&#xE8A7;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="12" Foreground="#CCFFFFFF" IsHitTestVisible="False"/>
                        </Button>
                        <Button Tag="del" Background="#26FFFFFF" BorderThickness="0" Padding="6,4" Margin="4,0,0,0" Cursor="Hand">
                            <TextBlock Text="&#xE74D;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="12" Foreground="#FFFF6161" IsHitTestVisible="False"/>
                        </Button>
                    </StackPanel>
                </Grid>
            </Border>
        </DataTemplate>
        """;
        return (DataTemplate)XamlReader.Parse(xaml);
    }

    void OnRowActionClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button btn || btn.DataContext is not DiskRowVm vm) return;
        e.Handled = true;
        if ((string)btn.Tag == "exp")
        {
            try { Process.Start("explorer.exe", $"/select,\"{vm.Entry.Path}\""); } catch { }
        }
        else if ((string)btn.Tag == "del")
        {
            DeleteItem(vm.Entry);
        }
    }

    static Border NavBtn(string text, Action click, string tip)
    {
        var b = UI.Btn(UI.T(text, 12.5, UI.Fg, true), click, UI.WinCard, 7, new Thickness(9, 4, 9, 4));
        b.Margin = new Thickness(0, 0, 4, 0);
        b.ToolTip = L.T(tip);
        return b;
    }

    void SetUnit(string unit)
    {
        _unit = unit;
        foreach (var (k, b) in _unitBtns) b.Background = k == unit ? UI.AccentBg : UI.WinCard;
        RenderItems();
    }

    void RenderDrives()
    {
        _drives.Children.Clear();
        foreach (var d in _driveCache)
        {
            var root = d.Root;
            var card = new StackPanel();
            card.Children.Add(UI.T($"{d.Label} ({root.TrimEnd('\\')})", 11.5, UI.Fg, true));
            var sub = UI.T($"{DiskAnalyzer.FormatSize(d.Used)} / {DiskAnalyzer.FormatSize(d.Total)}", 10, UI.Dim);
            sub.Margin = new Thickness(0, 2, 0, 4);
            card.Children.Add(sub);

            var barBg = new Grid { Height = 3, Background = UI.Track, ClipToBounds = true };
            barBg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(d.Frac, GridUnitType.Star) });
            barBg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1 - d.Frac), GridUnitType.Star) });
            barBg.Children.Add(new Border { Background = d.Frac > 0.9 ? UI.Bad : UI.Accent, CornerRadius = new CornerRadius(1.5) });
            card.Children.Add(barBg);

            bool active = !string.IsNullOrEmpty(_dir) && _dir.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            var btn = UI.Btn(card, () => Navigate(root, pushHistory: true), active ? UI.AccentBg : Brushes.Transparent, 7, new Thickness(8, 6, 8, 6));
            btn.Margin = new Thickness(0, 0, 0, 4);
            _drives.Children.Add(btn);
        }
    }

    static UIElement BuildHeader()
    {
        var g = new Grid { Margin = new Thickness(8, 2, 8, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        AddHdr(g, "Nama (klik 2x folder)", 0, HorizontalAlignment.Left);
        AddHdr(g, "Ukuran", 1, HorizontalAlignment.Right);
        AddHdr(g, "File", 2, HorizontalAlignment.Right);
        AddHdr(g, "Folder", 3, HorizontalAlignment.Right);
        AddHdr(g, "Diubah", 4, HorizontalAlignment.Right);
        return new Border { BorderBrush = UI.WinSep, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 4), Child = g };
    }

    static void AddHdr(Grid g, string text, int col, HorizontalAlignment align)
    {
        var t = UI.T(text, 10.5, UI.Dim, true);
        t.HorizontalAlignment = align;
        Grid.SetColumn(t, col);
        g.Children.Add(t);
    }

    void Navigate(string dir, bool pushHistory)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
        var norm = Path.GetFullPath(dir);
        if (pushHistory && !string.IsNullOrEmpty(_dir) && !string.Equals(_dir, norm, StringComparison.OrdinalIgnoreCase))
        {
            _back.Push(_dir);
            _fwd.Clear();
        }
        _dir = norm;
        _pathBox.Text = _dir;
        RenderDrives();
        Scan(force: false);
    }

    void GoBack()
    {
        if (_back.Count == 0) return;
        _fwd.Push(_dir);
        Navigate(_back.Pop(), pushHistory: false);
    }

    void GoForward()
    {
        if (_fwd.Count == 0) return;
        _back.Push(_dir);
        Navigate(_fwd.Pop(), pushHistory: false);
    }

    void GoUp()
    {
        var p = Directory.GetParent(_dir);
        if (p != null) Navigate(p.FullName, pushHistory: true);
    }

    void Scan(bool force)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var target = _dir;
        _sw = Stopwatch.StartNew();
        _statusTxt.Text = L.T("Memindai…");

        List<DiskAnalyzer.DiskEntry> latestItems = null;
        long latestTotal = 0;
        int latestFiles = 0, latestDirs = 0;
        bool latestDone = false;

        _ = Task.Run(() =>
        {
            bool mftUsed = false;
            bool wantMft = (force || (!DiskAnalyzer.HasCachedDrive(target) && !_mftDeclined)) && NtfsMftScanner.IsNtfsDrive(target);
            if (wantMft)
            {
                Dispatcher.BeginInvoke(() => { if (!token.IsCancellationRequested) _statusTxt.Text = L.T("Memindai semua drive NTFS (MFT)…"); });
                if (!NtfsMftScanner.TryScanAllElevated(token)) _mftDeclined = true;
                else { force = false; mftUsed = true; }
            }

            DiskAnalyzer.ScanProgressive(target, (items, total, files, dirs, done) =>
            {
                if (token.IsCancellationRequested) return;
                Volatile.Write(ref latestItems, items);
                latestTotal = total;
                latestFiles = files;
                latestDirs = dirs;
                latestDone = done;
                if (Interlocked.Exchange(ref _uiQueued, 1) == 0 || done)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        Interlocked.Exchange(ref _uiQueued, 0);
                        if (token.IsCancellationRequested) return;
                        _items = Volatile.Read(ref latestItems) ?? new();
                        RenderItems();
                        var sec = _sw.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                        var timing = mftUsed && !string.IsNullOrEmpty(NtfsMftScanner.LastTiming) ? $" ({NtfsMftScanner.LastTiming})" : "";
                        _statusTxt.Text = latestDone
                            ? L.F("{0:N0} item · Total {1} · {2:N0} file · {3:N0} folder · {4} dtk{5}", _items.Count, DiskAnalyzer.FormatSize(latestTotal, _unit), latestFiles, latestDirs, sec, timing)
                            : L.F("Memindai… {0} · {1:N0} file ({2} dtk)", DiskAnalyzer.FormatSize(latestTotal, _unit), latestFiles, sec);
                    });
                }
            }, forceRescan: force, skipUncachedDirs: mftUsed || DiskAnalyzer.HasCachedDrive(target), ct: token);
        }, token);
    }

    void RenderItems()
    {
        long maxBytes = _items.Count > 0 ? Math.Max(1, _items[0].Bytes) : 1;
        var vms = new List<DiskRowVm>(_items.Count);
        foreach (var item in _items)
        {
            double frac = item.Pending ? 0.02 : Math.Clamp((double)item.Bytes / maxBytes, 0.02, 1.0);
            vms.Add(new DiskRowVm
            {
                Entry = item,
                Glyph = item.IsDir ? "\uE8B7" : "\uE8A5",
                IconBrush = item.IsDir ? UI.Accent : UI.Dim,
                NameWeight = item.IsDir ? FontWeights.SemiBold : FontWeights.Normal,
                SizeText = item.Pending ? "…" : DiskAnalyzer.FormatSize(item.Bytes, _unit),
                SizeBrush = item.Pending ? UI.Dim : UI.Fg,
                FilesText = item.Pending ? "…" : item.Files.ToString("N0"),
                DirsText = item.IsDir ? (item.Pending ? "…" : item.Dirs.ToString("N0")) : "—",
                ModText = item.Modified > DateTime.MinValue ? item.Modified.ToString("dd/MM/yy") : "—",
                BarFill = new GridLength(frac, GridUnitType.Star),
                BarRest = new GridLength(Math.Max(0, 1 - frac), GridUnitType.Star),
                BarBrush = item.Pending ? UI.Dim : UI.Accent,
            });
        }
        _list.ItemsSource = vms;
    }

    void DeleteItem(DiskAnalyzer.DiskEntry item)
    {
        var confirm = MessageBox.Show(this,
            L.F("Pindahkan \"{0}\" ke Recycle Bin?", item.Name),
            L.T("Konfirmasi hapus"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var res = DiskAnalyzer.DeleteToRecycleBin(item.Path);
        if (res.Ok)
        {
            Scan(force: false);
            return;
        }

        _statusTxt.Text = L.T("Gagal menghapus — memeriksa proses pengunci…");
        _ = Task.Run(() => PortLockTools.FindLockers(item.Path)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            var lockers = t.IsFaulted ? new() : t.Result;
            if (lockers.Count > 0)
            {
                PortLockWindow.Show(item.Path, L.F("Gagal menghapus ({0}) — {1} proses pengunci ditemukan:", res.Msg, lockers.Count));
            }
            else
            {
                MessageBox.Show(this, res.Msg, L.T("Gagal"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }));
    }
}
