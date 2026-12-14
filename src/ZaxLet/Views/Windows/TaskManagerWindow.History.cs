using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

    sealed class AppHistEntry
    {
        public string Name;
        public double CpuSeconds;
        public long PeakMemBytes;
        public long DiskReadBytes;
        public long DiskWriteBytes;
    }

    readonly Dictionary<string, AppHistEntry> _appHist = new(StringComparer.OrdinalIgnoreCase);
    DateTime _histSince = DateTime.Now;
    long _lastHistStamp;

    readonly ObservableCollection<HistRowVm> _histVms = new();
    readonly ListBox _histList = TaskManagerControls.MakeVirtListBox(SelectionMode.Single);
    readonly TextBlock _histEmptyTxt = UI.T("Belum ada data riwayat.", 12, UI.Dim);
    readonly TextBlock _histSinceTxt = UI.T("", 12, UI.Dim);
    readonly Dictionary<HistSort, TextBlock> _histHdrs = new();
    HistSort _histSort = HistSort.CpuTime;
    bool _histSortAsc;

    Grid BuildRiwayatPane()
    {
        var g = new Grid();
        var cardGrid = new Grid();
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var topRow = new DockPanel { Margin = new Thickness(8, 2, 8, 6) };
        var resetBtn = UI.Btn(UI.T("Reset", 11, UI.Fg, true), ResetAppHistory, UI.WinBg, 6, new Thickness(10, 4, 10, 4));
        resetBtn.BorderBrush = UI.WinSep;
        resetBtn.BorderThickness = new Thickness(1);
        DockPanel.SetDock(resetBtn, Dock.Right);
        topRow.Children.Add(resetBtn);

        _histSinceTxt.Text = L.F("Sejak {0:HH:mm}", _histSince);
        Typography.SetNumeralAlignment(_histSinceTxt, FontNumeralAlignment.Tabular);
        topRow.Children.Add(_histSinceTxt);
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
            if (_histSort == col) _histSortAsc = !_histSortAsc;
            else { _histSort = col; _histSortAsc = col == HistSort.App; }
            UpdateHistHeaderLabels();
            RenderHistory();
        };
        _histHdrs[col] = tb;
        Grid.SetColumn(btn, idx);
        g.Children.Add(btn);
    }

    void UpdateHistHeaderLabels()
    {
        foreach (var (col, tb) in _histHdrs)
        {
            string baseText = (string)tb.Tag;
            tb.Text = col == _histSort ? baseText + (_histSortAsc ? " ▲" : " ▼") : baseText;
            tb.Foreground = col == _histSort ? UI.Fg : UI.Dim;
        }
    }

    static DataTemplate BuildRiwayatRowTemplate()
    {
        const string xaml = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Height="28" Margin="8,0">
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

    void RenderHistory()
    {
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
}
