using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZaxLet;

/// <summary>Two-tab utility window for unlocking locked files (Restart Manager) and killing listening TCP ports.</summary>
public sealed class PortLockWindow : Window
{
    static PortLockWindow _cur;

    readonly Border _tabLock, _tabPort;
    readonly Grid _lockPane = new(), _portPane = new();
    readonly TextBlock _lockPathTxt = UI.T("Seret file ke sini atau klik Pilih file…", 12, UI.Dim);
    readonly TextBlock _lockStatus = UI.T("", 11.5, UI.Dim);
    readonly StackPanel _lockList = new(), _portList = new();
    readonly TextBox _portSearch = new()
    {
        Background = UI.WinCard,
        Foreground = UI.Fg,
        CaretBrush = UI.Fg,
        BorderThickness = new Thickness(1),
        BorderBrush = UI.Track,
        Padding = new Thickness(9, 6, 9, 6),
        FontSize = 12,
    };

    string _targetFile;
    bool _busy, _closed;
    System.Collections.Generic.List<PortLockTools.PortEntry> _ports = new();

    public static new void Show() => Show(null, null);

    public static void Show(string filePath, string reason = null)
    {
        if (_cur != null)
        {
            _cur.Activate();
            if (!string.IsNullOrWhiteSpace(filePath)) { _cur.Switch(false); _cur.InspectFile(filePath, reason); }
            return;
        }
        _cur = new PortLockWindow();
        ((Window)_cur).Show();
        if (!string.IsNullOrWhiteSpace(filePath)) _cur.InspectFile(filePath, reason);
    }

    PortLockWindow()
    {
        Title = L.T("Port & Kunci File — ZaxLet");
        Width = 640;
        Height = 460;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UI.WinBg;
        Foreground = UI.Fg;
        AllowDrop = true;

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        _tabLock = UI.Btn(UI.T("Kunci File", 12.5, UI.Fg, true), () => Switch(false), UI.AccentBg, 8, new Thickness(12, 6, 12, 6));
        _tabPort = UI.Btn(UI.T("Port TCP", 12.5, UI.Fg, true), () => Switch(true), UI.WinCard, 8, new Thickness(12, 6, 12, 6));
        _tabPort.Margin = new Thickness(8, 0, 0, 0);
        tabs.Children.Add(_tabLock);
        tabs.Children.Add(_tabPort);
        Grid.SetRow(tabs, 0);
        root.Children.Add(tabs);

        BuildLockPane();
        BuildPortPane();
        _portPane.Visibility = Visibility.Collapsed;
        Grid.SetRow(_lockPane, 1);
        Grid.SetRow(_portPane, 1);
        root.Children.Add(_lockPane);
        root.Children.Add(_portPane);

        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                Switch(false);
                InspectFile(files[0]);
            }
        };

        Content = root;
        Closed += (_, _) => { _closed = true; _cur = null; };
    }

    MessageBoxResult ShowMsg(string text, string caption, MessageBoxButton btn, MessageBoxImage img, MessageBoxResult def = MessageBoxResult.None) =>
        _closed || !IsLoaded ? MessageBox.Show(text, caption, btn, img, def) : MessageBox.Show(this, text, caption, btn, img, def);

    void Switch(bool port)
    {
        _lockPane.Visibility = port ? Visibility.Collapsed : Visibility.Visible;
        _portPane.Visibility = port ? Visibility.Visible : Visibility.Collapsed;
        _tabLock.Background = port ? UI.WinCard : UI.AccentBg;
        _tabPort.Background = port ? UI.AccentBg : UI.WinCard;
        if (port && _ports.Count == 0) RefreshPorts();
    }

    void BuildLockPane()
    {
        _lockPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _lockPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _lockPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var pickBtn = UI.Btn(UI.T("Pilih file…", 11.5, UI.Fg, true), () =>
        {
            // ValidateNames off: otherwise the dialog itself refuses a locked file ("in use"), which is the file we want
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Pilih file yang terkunci"), ValidateNames = false };
            if (dlg.ShowDialog() == true) InspectFile(dlg.FileName);
        }, UI.WinCard, 7, new Thickness(10, 6, 10, 6));
        btns.Children.Add(pickBtn);

        var delBtn = UI.Btn(UI.T("Lepas & hapus", 11.5, UI.Bad, true), UnlockAndDelete, UI.WinCard, 7, new Thickness(10, 6, 10, 6));
        delBtn.Margin = new Thickness(6, 0, 0, 0);
        btns.Children.Add(delBtn);
        DockPanel.SetDock(btns, Dock.Right);
        top.Children.Add(btns);

        _lockPathTxt.VerticalAlignment = VerticalAlignment.Center;
        _lockPathTxt.TextTrimming = TextTrimming.CharacterEllipsis;
        top.Children.Add(_lockPathTxt);
        Grid.SetRow(top, 0);
        _lockPane.Children.Add(top);

        _lockStatus.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(_lockStatus, 1);
        _lockPane.Children.Add(_lockStatus);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _lockList };
        Grid.SetRow(scroll, 2);
        _lockPane.Children.Add(scroll);
    }

    void BuildPortPane()
    {
        _portPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _portPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var reloadBtn = UI.Btn(UI.T("Muat ulang", 11.5, UI.Fg, true), RefreshPorts, UI.WinCard, 7, new Thickness(10, 6, 10, 6));
        reloadBtn.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(reloadBtn, Dock.Right);
        top.Children.Add(reloadBtn);

        _portSearch.TextChanged += (_, _) => RenderPorts();
        top.Children.Add(_portSearch);
        Grid.SetRow(top, 0);
        _portPane.Children.Add(top);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _portList };
        Grid.SetRow(scroll, 1);
        _portPane.Children.Add(scroll);
    }

    void InspectFile(string path, string reason = null)
    {
        _targetFile = path;
        _lockPathTxt.Text = path;
        _lockStatus.Foreground = string.IsNullOrWhiteSpace(reason) ? UI.Dim : UI.Bad;
        _lockStatus.Text = string.IsNullOrWhiteSpace(reason) ? L.T("Memeriksa proses pengunci…") : reason;
        _lockList.Children.Clear();
        _ = Task.Run(() => PortLockTools.FindLockers(path)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _lockList.Children.Clear();
            var list = t.IsFaulted ? new() : t.Result;
            if (list.Count == 0 && string.IsNullOrWhiteSpace(reason))
            {
                _lockStatus.Foreground = UI.Dim;
                _lockStatus.Text = L.T("Tidak ada proses yang mengunci file ini");
            }
            else if (list.Count > 0)
            {
                _lockStatus.Foreground = UI.Bad;
                _lockStatus.Text = string.IsNullOrWhiteSpace(reason)
                    ? L.F("{0} proses mengunci file ini", list.Count)
                    : reason + " " + L.F("({0} proses ditemukan)", list.Count);
            }
            foreach (var l in list)
            {
                var row = new DockPanel();
                var proc = l;
                var kill = UI.Btn(UI.T("Tutup proses", 11.5, UI.Bad, true), () => ConfirmAndKillLocker(proc),
                    UI.Track, 6, new Thickness(9, 5, 9, 5));
                DockPanel.SetDock(kill, Dock.Right);
                row.Children.Add(kill);

                var info = new StackPanel();
                info.Children.Add(UI.T($"{l.Name} (PID {l.Pid})", 12.5, UI.Fg, true));
                if (!string.IsNullOrWhiteSpace(l.AppName)) info.Children.Add(UI.T(l.AppName, 11, UI.Dim));
                row.Children.Add(info);

                _lockList.Children.Add(new Border
                {
                    Background = UI.WinCard,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 6),
                    Child = row,
                });
            }
        }));
    }

    async void ConfirmAndKillLocker(PortLockTools.LockProc proc)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (PortLockTools.IsSystemProcess(proc.Pid, proc.Name))
            {
                MessageBox.Show(this, L.T("Proses sistem atau ZaxLet tidak boleh dimatikan"), L.T("Ditolak"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var confirm = MessageBox.Show(this,
                L.F("Matikan proses \"{0}\" (PID {1})?", proc.Name, proc.Pid),
                L.T("Konfirmasi"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;

            _lockStatus.Foreground = UI.Dim;
            _lockStatus.Text = L.F("Mematikan {0} (PID {1})…", proc.Name, proc.Pid);
            var res = await Task.Run(() => PortLockTools.KillProcess(proc.Pid, proc.Name, proc.StartTimeUtc));
            if (!res.Ok)
            {
                _lockStatus.Foreground = UI.Bad;
                _lockStatus.Text = res.Msg;
                ShowMsg(res.Msg, L.T("Gagal"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            else InspectFile(_targetFile);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _lockStatus.Foreground = UI.Bad;
            _lockStatus.Text = ex.Message;
            ShowMsg(ex.Message, L.T("Gagal"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _busy = false; }
    }

    async void UnlockAndDelete()
    {
        if (_busy) return;
        var path = _targetFile;
        if (string.IsNullOrWhiteSpace(path)) return;

        _busy = true;
        try
        {
            _lockStatus.Foreground = UI.Dim;
            _lockStatus.Text = L.T("Memeriksa proses pengunci…");
            var lockers = await Task.Run(() => PortLockTools.FindLockers(path));

            var sys = lockers.FirstOrDefault(l => PortLockTools.IsSystemProcess(l.Pid, l.Name));
            if (sys != null)
            {
                var msg = L.F("Proses sistem {0} (PID {1}) tidak boleh dimatikan", sys.Name, sys.Pid);
                _lockStatus.Foreground = UI.Bad;
                _lockStatus.Text = msg;
                ShowMsg(msg, L.T("Ditolak"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_closed) return;

            string prompt = lockers.Count > 0
                ? L.F("Matikan proses pengunci ({0}) dan pindahkan \"{1}\" ke Recycle Bin?",
                    string.Join(", ", lockers.Select(l => $"{l.Name} (PID {l.Pid})")), Path.GetFileName(path))
                : L.F("Pindahkan \"{0}\" ke Recycle Bin?", Path.GetFileName(path));
            var confirm = ShowMsg(prompt, L.T("Konfirmasi"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;

            _lockStatus.Foreground = UI.Dim;
            _lockStatus.Text = L.T("Melepas kunci dan menghapus…");
            var res = await Task.Run(() => PortLockTools.UnlockAndDelete(path, lockers));
            if (!res.Ok)
            {
                _lockStatus.Foreground = UI.Bad;
                _lockStatus.Text = res.Msg;
                ShowMsg(res.Msg, L.T("Gagal"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            else
            {
                _lockStatus.Foreground = UI.Dim;
                _lockStatus.Text = L.T(res.Msg);
                _lockList.Children.Clear();
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _lockStatus.Foreground = UI.Bad;
            _lockStatus.Text = ex.Message;
            ShowMsg(ex.Message, L.T("Gagal"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _busy = false; }
    }

    void RefreshPorts()
    {
        _ = Task.Run(() => PortLockTools.ListListeningPorts()).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _ports = t.IsFaulted ? new() : t.Result;
            RenderPorts();
        }));
    }

    void RenderPorts()
    {
        _portList.Children.Clear();
        foreach (var p in PortLockTools.FilterPorts(_ports, _portSearch.Text))
        {
            var row = new DockPanel();
            var entry = p;
            var kill = UI.Btn(UI.T("Matikan", 11.5, UI.Bad, true), () => ConfirmAndKillPort(entry),
                UI.Track, 6, new Thickness(9, 5, 9, 5));
            DockPanel.SetDock(kill, Dock.Right);
            row.Children.Add(kill);

            var info = new StackPanel();
            info.Children.Add(UI.T($":{p.Port}   {p.ProcessName}", 12.5, UI.Fg, true));
            info.Children.Add(UI.T($"{p.LocalAddr} · PID {p.Pid}", 11, UI.Dim));
            row.Children.Add(info);

            _portList.Children.Add(new Border
            {
                Background = UI.WinCard,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Child = row,
            });
        }
    }

    async void ConfirmAndKillPort(PortLockTools.PortEntry entry)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (PortLockTools.IsSystemProcess(entry.Pid, entry.ProcessName))
            {
                MessageBox.Show(this, L.T("Proses sistem atau ZaxLet tidak boleh dimatikan"), L.T("Ditolak"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var confirm = MessageBox.Show(this,
                L.F("Matikan proses \"{0}\" (PID {1}) pada port {2}?", entry.ProcessName, entry.Pid, entry.Port),
                L.T("Konfirmasi"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;

            var res = await Task.Run(() => PortLockTools.KillProcess(entry.Pid, entry.ProcessName, entry.StartTimeUtc));
            if (!res.Ok) ShowMsg(res.Msg, L.T("Gagal"), MessageBoxButton.OK, MessageBoxImage.Error);
            else RefreshPorts();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            ShowMsg(ex.Message, L.T("Gagal"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _busy = false; }
    }
}
