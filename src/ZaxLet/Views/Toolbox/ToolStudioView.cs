using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Art = ZaxLet.ToolboxArt;

namespace ZaxLet;

public sealed class ToolStudioView : Grid, IToolStudio
{
    readonly ToolDef _studio;
    readonly IReadOnlyList<ToolDef> _modes;
    readonly Dictionary<string, Border> _modeBtns = new();
    readonly WrapPanel _modeBar = new() { Margin = new Thickness(0, 0, 0, 8) };
    readonly WrapPanel _optsBar = new() { Margin = new Thickness(0, 6, 0, 6) };
    readonly TextBlock _hint = UI.T("", 12, UI.Dim);
    readonly List<Func<string>> _optValues = new();
    readonly Stack<string> _textUndo = new();
    readonly Stack<string[]> _fileUndo = new();
    readonly List<string> _files = new();
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(250) };

    ToolDef _mode;
    TextBox _inBox, _secBox, _outBox;
    TextBlock _secLabel, _status, _fileListTxt;
    Image _preview;
    Border _runBtn, _copyBtn, _openFileBtn, _openDirBtn;
    string _lastPath;
    bool _busy;

    public FrameworkElement Element => this;
    public bool CloseTop() => false;
    public bool CanLeave() => true;
    public void Release() => _debounce.Stop();

    public ToolStudioView(ToolDef studio, IReadOnlyList<ToolDef> modes, string initialMode = null)
    {
        _studio = studio;
        _modes = modes;
        _debounce.Tick += (_, _) => { _debounce.Stop(); RunText(); };

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = UI.Cols(-1, 0);
        foreach (var m in _modes)
        {
            var id = m.Id;
            var btn = UI.Btn(UI.T(m.Name, 11.5, UI.Fg, true), () => SelectMode(id), UI.Card, 8, new Thickness(9, 4, 9, 4));
            btn.Margin = new Thickness(0, 0, 6, 6);
            _modeBtns[id] = btn;
            _modeBar.Children.Add(btn);
        }
        top.Children.Add(_modeBar);
        var undoBtn = UI.Btn(UI.T("Urungkan", 11.5, UI.Dim), Undo, UI.Card, 8, new Thickness(9, 4, 9, 4));
        undoBtn.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(undoBtn.At(0, 1));
        Children.Add(top.At(0));

        var info = new StackPanel();
        _hint.TextWrapping = TextWrapping.Wrap;
        info.Children.Add(_hint);
        info.Children.Add(_optsBar);
        Children.Add(info.At(1));

        if (_studio.Filter != null) BuildFileBody();
        else BuildTextBody();

        _status = UI.T("", 12, UI.Dim);
        _status.Margin = new Thickness(0, 8, 0, 0);
        _status.TextWrapping = TextWrapping.Wrap;
        Children.Add(_status.At(3));

        SelectMode(initialMode ?? (_modes.Count > 0 ? _modes[0].Id : null));
    }

    void BuildFileBody()
    {
        var body = UI.Cols(-1, 12, -1);
        var left = new StackPanel();
        var pickRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        pickRow.Children.Add(UI.Btn(UI.T("Tambah file…", 12, UI.Fg, true), PickFiles, UI.Card, 8, new Thickness(12, 6, 12, 6)));
        var clr = UI.Btn(UI.T("Bersihkan", 12, UI.Dim), () => { PushFileUndo(); _files.Clear(); RefreshFiles(); }, UI.Card, 8, new Thickness(10, 6, 10, 6));
        clr.Margin = new Thickness(6, 0, 0, 0);
        pickRow.Children.Add(clr);
        left.Children.Add(pickRow);

        _fileListTxt = UI.T("Seret file ke sini atau klik Tambah file.", 12, UI.Dim);
        _fileListTxt.TextWrapping = TextWrapping.Wrap;
        left.Children.Add(new Border { Background = UI.Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = _fileListTxt, MinHeight = 140 });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        _runBtn = UI.Btn(UI.T("Jalankan", 12.5, Art.Ink, true), () => _ = RunFileAsync(), Art.Tint(_studio.Cat), 8, new Thickness(14, 7, 14, 7));
        actions.Children.Add(_runBtn);
        _openFileBtn = UI.Btn(UI.T("Buka hasil", 12, UI.Fg), () => { if (_lastPath != null) try { Process.Start(new ProcessStartInfo(_lastPath) { UseShellExecute = true }); } catch { } }, UI.Card, 8, new Thickness(10, 7, 10, 7));
        _openFileBtn.Margin = new Thickness(8, 0, 0, 0); _openFileBtn.Visibility = Visibility.Collapsed;
        actions.Children.Add(_openFileBtn);
        _openDirBtn = UI.Btn(UI.T("Buka folder", 12, UI.Fg), () => { if (_lastPath != null) try { Process.Start("explorer.exe", $"/select,\"{_lastPath}\""); } catch { } }, UI.Card, 8, new Thickness(10, 7, 10, 7));
        _openDirBtn.Margin = new Thickness(6, 0, 0, 0); _openDirBtn.Visibility = Visibility.Collapsed;
        actions.Children.Add(_openDirBtn);
        left.Children.Add(actions);

        body.Children.Add(left);
        _preview = new Image { Stretch = Stretch.Uniform, MaxHeight = 260 };
        body.Children.Add(new Border { Background = UI.Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(8), Child = _preview }.At(0, 2));
        Children.Add(body.At(2));
    }

    void BuildTextBody()
    {
        var body = UI.Cols(-1, 12, -1);
        var left = new DockPanel();
        _secLabel = UI.T("", 11.5, UI.Dim);
        _secLabel.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(_secLabel, Dock.Top);
        _secBox = DarkBox(false);
        _secBox.Height = 64;
        _secBox.Margin = new Thickness(0, 4, 0, 8);
        _secBox.Visibility = Visibility.Collapsed;
        _secBox.TextChanged += (_, _) => ScheduleText();
        DockPanel.SetDock(_secBox, Dock.Top);

        _inBox = DarkBox(false);
        _inBox.TextChanged += (_, _) => ScheduleText();
        left.Children.Add(_secLabel);
        left.Children.Add(_secBox);
        left.Children.Add(_inBox);
        body.Children.Add(left);

        var right = new DockPanel();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        _runBtn = UI.Btn(UI.T("Jalankan", 12, Art.Ink, true), RunText, Art.Tint(_studio.Cat), 8, new Thickness(12, 5, 12, 5));
        bar.Children.Add(_runBtn);
        _copyBtn = UI.Btn(UI.T("Salin", 12, UI.Fg), () => { if (!string.IsNullOrEmpty(_outBox.Text)) try { Clipboard.SetText(_outBox.Text); } catch { } }, UI.Card, 8, new Thickness(12, 5, 12, 5));
        _copyBtn.Margin = new Thickness(6, 0, 0, 0);
        bar.Children.Add(_copyBtn);
        DockPanel.SetDock(bar, Dock.Top);
        _outBox = DarkBox(true);
        right.Children.Add(bar);
        right.Children.Add(_outBox);
        body.Children.Add(right.At(0, 2));
        Children.Add(body.At(2));
    }

    static TextBox DarkBox(bool ro) => new()
    {
        IsReadOnly = ro, AcceptsReturn = !ro, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontSize = 12.5, Foreground = UI.Fg, CaretBrush = Brushes.White,
        Background = UI.Card, BorderBrush = UI.Track, BorderThickness = new Thickness(1),
        Padding = new Thickness(10), MinHeight = 140
    };

    public void SelectMode(string mode)
    {
        var next = _modes.FirstOrDefault(m => m.Id == mode) ?? _modes.FirstOrDefault();
        if (next == null) return;
        _mode = next;
        foreach (var (id, btn) in _modeBtns)
            btn.Background = id == _mode.Id ? Art.Tint(_studio.Cat, 0x66) : UI.Card;
        _hint.Text = L.T(_mode.Hint);

        _optsBar.Children.Clear();
        _optValues.Clear();
        foreach (var (label, val) in _mode.Opts)
        {
            var lbl = UI.T(label + ":", 11.5, UI.Dim);
            lbl.VerticalAlignment = VerticalAlignment.Center;
            lbl.Margin = new Thickness(0, 0, 6, 4);
            _optsBar.Children.Add(lbl);
            if (val.Contains('|'))
            {
                var choices = val.Split('|');
                int idx = 0;
                var txt = UI.T(choices[0], 11.5, UI.Fg, true);
                var b = UI.Btn(txt, () =>
                {
                    idx = (idx + 1) % choices.Length;
                    txt.Text = L.T(choices[idx]);
                    ScheduleText();
                }, UI.Card, 7, new Thickness(8, 3, 8, 3));
                b.Margin = new Thickness(0, 0, 12, 4);
                _optsBar.Children.Add(b);
                _optValues.Add(() => choices[idx]);
            }
            else
            {
                var tb = new TextBox
                {
                    Text = val, MinWidth = 70, FontSize = 12, Foreground = UI.Fg, CaretBrush = Brushes.White,
                    Background = UI.Card, BorderBrush = UI.Track, BorderThickness = new Thickness(1),
                    Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 12, 4)
                };
                tb.TextChanged += (_, _) => ScheduleText();
                _optsBar.Children.Add(tb);
                _optValues.Add(() => tb.Text);
            }
        }

        if (_studio.Filter == null)
        {
            bool hasSec = !string.IsNullOrEmpty(_mode.Second);
            _secLabel.Text = hasSec ? L.T(_mode.Second) : "";
            _secLabel.Visibility = _secBox.Visibility = hasSec ? Visibility.Visible : Visibility.Collapsed;
            RunText();
        }
        else
        {
            _status.Text = "";
        }
    }

    void ScheduleText()
    {
        if (_studio.Filter != null || _mode == null) return;
        _debounce.Stop();
        _debounce.Start();
    }

    void RunText()
    {
        if (_mode == null || _mode.Run == null) return;
        if (string.IsNullOrEmpty(_inBox.Text) && _mode.Text && _mode.Id is not ("timestamp" or "qr")) { _outBox.Text = ""; _status.Text = ""; return; }
        try
        {
            if (_textUndo.Count == 0 || _textUndo.Peek() != _inBox.Text) _textUndo.Push(_inBox.Text);
            var opts = _optValues.Select(f => f()).ToArray();
            var res = _mode.Run(new ToolInput(_inBox.Text, _secBox.Text, Array.Empty<string>(), opts));
            _outBox.Text = res.Text ?? (res.Path ?? "");
            _status.Text = res.Path != null ? L.F("Tersimpan: {0}", Path.GetFileName(res.Path)) : "";
            _status.Foreground = UI.Good;
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
            _status.Foreground = UI.Bad;
        }
    }

    public Task AddFiles(string[] paths)
    {
        if (paths == null || paths.Length == 0 || _studio.Filter == null) return Task.CompletedTask;
        PushFileUndo();
        foreach (var p in paths)
            if ((File.Exists(p) || Directory.Exists(p)) && !_files.Contains(p, StringComparer.OrdinalIgnoreCase))
                _files.Add(p);
        RefreshFiles();
        return Task.CompletedTask;
    }

    void PickFiles()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = _studio.Filter };
        if (dlg.ShowDialog() == true) _ = AddFiles(dlg.FileNames);
    }

    void RefreshFiles()
    {
        _fileListTxt.Text = _files.Count == 0
            ? L.T("Seret file ke sini atau klik Tambah file.")
            : string.Join(Environment.NewLine, _files.Select(Path.GetFileName));
        _preview.Source = null;
        var img = _files.FirstOrDefault(p => File.Exists(p) && PdfSource.IsImage(p));
        if (img != null)
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 360;
                bi.UriSource = new Uri(img); bi.EndInit(); bi.Freeze();
                _preview.Source = bi;
            }
            catch { }
        }
    }

    async Task RunFileAsync()
    {
        if (_busy || _mode == null) return;
        if (_mode.Launch != null)
        {
            if (_files.Count > 0 && _mode.Id == "compress") CompressPopup.Show(_files[0]);
            else if (_files.Count > 0 && _mode.Id == "duplicates") DupWindow.Show(_files[0]);
            else _mode.Launch();
            return;
        }
        if (_files.Count == 0) { _status.Text = L.T("Tambahkan file terlebih dahulu."); _status.Foreground = UI.Warn; return; }
        _busy = true;
        _status.Text = L.T("Memproses…"); _status.Foreground = UI.Dim;
        var files = _files.ToArray();
        var opts = _optValues.Select(f => f()).ToArray();
        try
        {
            var res = await Task.Run(() => _mode.Run(new ToolInput("", "", files, opts)));
            _lastPath = res.Path;
            _openFileBtn.Visibility = _openDirBtn.Visibility = _lastPath != null ? Visibility.Visible : Visibility.Collapsed;
            _status.Text = res.Text ?? (_lastPath != null ? L.F("Tersimpan: {0}", Path.GetFileName(_lastPath)) : "OK");
            _status.Foreground = UI.Good;
            if (_lastPath != null && File.Exists(_lastPath)) Shelf.Add(_lastPath);
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
            _status.Foreground = UI.Bad;
        }
        finally { _busy = false; }
    }

    void PushFileUndo() => _fileUndo.Push(_files.ToArray());

    void Undo()
    {
        if (_studio.Filter == null)
        {
            if (_textUndo.Count > 1) { _textUndo.Pop(); _inBox.Text = _textUndo.Peek(); }
        }
        else if (_fileUndo.Count > 0)
        {
            _files.Clear();
            _files.AddRange(_fileUndo.Pop());
            RefreshFiles();
        }
    }
}
