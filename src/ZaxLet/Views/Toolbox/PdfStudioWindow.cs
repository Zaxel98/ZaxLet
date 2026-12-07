using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZaxLet;

/// <summary>
/// One window for everything about a PDF: every page as a thumbnail, drag to reorder, per-page delete / turn / save,
/// insert or replace pages from other PDFs and pictures, then save the result with optional page numbers, watermark and password.
/// The page list and file work live in <see cref="PageList"/> and <see cref="PdfSource"/>; this class is only the view.
/// </summary>
public sealed class PdfStudioWindow : Window
{
    const string PageFormat = "zaxlet-pdf-page";
    const string Filter = "PDF dan gambar|*.pdf;*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp";
    static PdfStudioWindow _cur;

    sealed class Cell
    {
        public Grid Root;
        public Border Left, Right, Card, Thumb;
        public Image Img;
        public PdfPageRef Ref;
    }

    readonly PageList _pl = new();
    readonly List<PdfSource> _sources = new();
    readonly List<Cell> _cells = new();
    readonly PdfSource _main;
    readonly WrapPanel _wrap = new() { Margin = new Thickness(0, 0, 6, 0) };
    readonly ScrollViewer _sv;
    readonly TextBlock _sub, _msg, _empty;
    readonly Border _undoBtn, _saveBtn, _optPanel;
    readonly CheckBox _numCk, _wmCk, _pwCk;
    readonly TextBox _wmBox, _pwBox;
    readonly TextBlock _numPos;
    bool _busy, _armed, _closed, _sync;
    int _gap = -1, _run;
    Point _dragFrom;

    // ---------- opening ----------

    /// <summary>Opens PDFs and pictures (the first one names the output). A window that is already open takes them at its end instead.</summary>
    public static async void Show(string[] paths)
    {
        UsageHook.Hit("pdf-studio");
        try
        {
            var files = paths.Where(PdfSource.Takes).ToArray();
            if (files.Length == 0) { IslandWindow.Instance?.Alert(L.T("Hanya PDF dan gambar yang bisa dibuka"), 6, null, false); return; }
            if (_cur != null) { _cur.Activate(); await _cur.AddFiles(files, int.MaxValue); return; }
            var opened = new List<PdfSource>();
            try { foreach (var f in files) opened.Add(await OpenAsync(f, null)); }
            catch { foreach (var s in opened) s.Dispose(); throw; }
            if (_cur != null) { _cur.Activate(); await _cur.AddFiles(files, int.MaxValue); foreach (var s in opened) s.Dispose(); return; }
            _cur = new PdfStudioWindow(opened);
            _cur.Show();
            _cur.Activate();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Say(ex); }
    }

    static void Say(Exception ex)
    {
        App.Log(ex);
        IslandWindow.Instance?.Alert(ex is FormatException ? L.T(ex.Message) : ex.Message, 6, null, false);
    }

    /// <summary>Opens off the UI thread, asking for the password as often as the file wants one. Cancel throws OperationCanceledException.</summary>
    static async Task<PdfSource> OpenAsync(string path, Window owner)
    {
        string pw = null;
        while (true)
        {
            var tryPw = pw;
            try { return await Task.Run(() => PdfSource.Open(path, tryPw)); }
            catch (PdfPasswordException)
            {
                pw = AskPassword(owner, Path.GetFileName(path), tryPw != null);
                if (pw == null) throw new OperationCanceledException();
            }
        }
    }

    static string AskPassword(Window owner, string file, bool wrong)
    {
        string result = null;
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height, Width = 340,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner, Owner = owner
        };
        var pb = new PasswordBox { FontSize = 13, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = UI.Card, BorderBrush = UI.Track, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 10, 0, 6) };
        var note = UI.T(wrong ? "Sandi salah, coba lagi." : "PDF ini dikunci dengan sandi.", 11.5, wrong ? UI.Bad : UI.Dim);
        void Ok() { result = pb.Password; w.Close(); }
        pb.KeyDown += (_, e) => { if (e.Key == Key.Enter && pb.Password.Length > 0) { e.Handled = true; Ok(); } };
        var row = UI.Cols(-1, 0, 0);
        row.Children.Add(UI.Btn(UI.T("Batal", 12, UI.Fg), w.Close, UI.Card, 8, new Thickness(12, 6, 12, 6)).At(0, 1));
        var ok = UI.Btn(UI.T("Buka", 12, Brushes.Black, true), () => { if (pb.Password.Length > 0) Ok(); }, UI.Accent, 8, new Thickness(14, 6, 14, 6));
        ok.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(ok.At(0, 2));
        var col = new StackPanel();
        var name = UI.T("", 13.5, UI.Fg, true);
        name.Text = file;
        col.Children.Add(name);
        col.Children.Add(note);
        col.Children.Add(pb);
        col.Children.Add(row);
        w.Content = new Border { Background = UI.WinBg, BorderBrush = UI.Track, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 14, 16, 14), Child = col };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        w.Loaded += (_, _) => pb.Focus();
        w.ShowDialog();
        return result;
    }

    // ---------- window ----------

    PdfStudioWindow(List<PdfSource> opened, bool sync = false)
    {
        _sync = sync;
        _main = opened[0];
        _sources.AddRange(opened);
        foreach (var s in opened) _pl.Items.AddRange(s.Pages());

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        AllowDrop = true;
        Width = 1040;
        Height = Math.Min(700, SystemParameters.WorkArea.Height - 60);
        Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2;
        Top = SystemParameters.WorkArea.Top + 30;
        IslandWindow.Instance?.KeepOpen(true);

        var root = UI.Rows(0, 0, -1, 0);

        // Header: titles on the left, actions on the right. Dragging the header moves the window.
        var head = UI.Cols(-1, 0, 0, 0, 0, 0, 0);
        head.Margin = new Thickness(0, 0, 0, 10);
        head.Background = Brushes.Transparent;
        head.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(UI.T("Studio PDF", 15, UI.Fg, true));
        _sub = UI.T("", 12, UI.Dim);
        titles.Children.Add(_sub);
        head.Children.Add(titles);

        Border Top_(string glyph, string text, Action click, Brush bg = null, Brush fg = null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = UI.Icon(glyph, 13, fg ?? UI.Fg);
            ic.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(ic);
            row.Children.Add(UI.T(text, 12, fg ?? UI.Fg, bg != null));
            var b = UI.Btn(row, click, bg ?? UI.Card, 8, new Thickness(10, 5, 10, 5));
            b.Margin = new Thickness(6, 0, 0, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            b.MouseLeftButtonDown += (_, e) => e.Handled = true;
            return b;
        }
        _undoBtn = Top_("", "Urungkan", Undo);
        head.Children.Add(_undoBtn.At(0, 1));
        head.Children.Add(Top_("", "Tambah file", () => _ = AddFromPicker(int.MaxValue)).At(0, 2));
        head.Children.Add(Top_("", "Putar semua", () => { if (_pl.Items.Count > 0) { _pl.Rotate(-1, 90); Rebuild(); } }).At(0, 3));
        head.Children.Add(Top_("", "Opsi", () => _optPanel.Visibility = _optPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible).At(0, 4));
        _saveBtn = Top_("", "Simpan", () => _ = SaveAll(), UI.Accent, Brushes.Black);
        head.Children.Add(_saveBtn.At(0, 5));
        var close = UI.IconBtn("", Close, 12, UI.Card);
        close.Padding = new Thickness(6);
        close.Margin = new Thickness(8, 0, 0, 0);
        close.VerticalAlignment = VerticalAlignment.Center;
        close.ToolTip = L.T("Tutup");
        close.MouseLeftButtonDown += (_, e) => e.Handled = true;
        head.Children.Add(close.At(0, 6));
        root.Children.Add(head.At(0));

        // Options: applied to the whole file when saving.
        TextBox Field(double width)
        {
            var t = new TextBox { Width = width, FontSize = 12.5, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = UI.Card, BorderBrush = UI.Track, BorderThickness = new Thickness(1), Padding = new Thickness(6, 3, 6, 3), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            return t;
        }
        UIElement Check(string text, out CheckBox box)
        {
            var c = new CheckBox { Template = DupWindow.DarkCheckTemplate(), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(c, L.T(text));
            var label = UI.T(text, 12, UI.Fg);
            label.Margin = new Thickness(8, 0, 12, 0);
            label.Cursor = Cursors.Hand;
            label.MouseLeftButtonUp += (_, _) => c.IsChecked = c.IsChecked != true;
            box = c;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(c);
            row.Children.Add(label);
            return row;
        }
        var opts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        opts.Children.Add(Check("Nomor halaman", out _numCk));
        _numPos = UI.T("Tengah", 12, UI.Fg, true);
        var posBtn = UI.Btn(_numPos, () => _numPos.Text = _numPos.Text == L.T("Tengah") ? L.T("Kanan") : L.T("Tengah"), UI.Card, 8, new Thickness(8, 3, 8, 3));
        posBtn.Margin = new Thickness(0, 0, 18, 0);
        posBtn.ToolTip = L.T("Posisi nomor");
        opts.Children.Add(posBtn);
        opts.Children.Add(Check("Watermark", out _wmCk));
        _wmBox = Field(120);
        _wmBox.Text = "DRAFT";
        AutomationProperties.SetName(_wmBox, L.T("Teks watermark"));
        opts.Children.Add(_wmBox);
        opts.Children.Add(Check("Sandi", out _pwCk));
        _pwBox = Field(120);
        AutomationProperties.SetName(_pwBox, L.T("Sandi"));
        opts.Children.Add(_pwBox);
        var splitRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        splitRow.Children.Add(Pill("Simpan tiap halaman terpisah", () => _ = Batch("_halaman", ".pdf", (p, path, _) => PdfSource.Write(new[] { p }, path))));
        splitRow.Children.Add(Pill("Simpan semua sebagai gambar", () => _ = Batch("_gambar", ".png", (p, path, _) => p.Src.SavePng(p.Index, p.Rot, 150, path))));
        var optBox = new StackPanel();
        optBox.Children.Add(opts);
        optBox.Children.Add(splitRow);
        _optPanel = new Border
        {
            Background = UI.WinCard, BorderBrush = UI.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 10), Child = optBox, Visibility = Visibility.Collapsed
        };
        root.Children.Add(_optPanel.At(1));

        // Pages
        _sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _wrap, AllowDrop = true };
        _wrap.AllowDrop = true;
        _empty = UI.T("Semua halaman dihapus. Urungkan, atau tambah file.", 13, UI.Faint);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.Visibility = Visibility.Collapsed;
        var body = new Grid { AllowDrop = true, Background = Brushes.Transparent };
        body.Children.Add(_sv);
        body.Children.Add(_empty);
        root.Children.Add(body.At(2));

        _msg = UI.T("", 11.5, UI.Dim);
        _msg.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(_msg.At(3));

        Content = new Border { Background = UI.WinBg, BorderBrush = UI.Track, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 14, 16, 12), Child = root };

        DragOver += OnDragOver;
        DragLeave += (_, _) => Marker(-1);
        Drop += OnDrop;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Undo(); }
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _ = SaveAll(); }
        };
        Closing += (_, e) =>
        {
            if (_pl.Dirty && !_armed && !_closed)
            {
                e.Cancel = true;
                _armed = true;
                Msg(L.T("Ada perubahan yang belum disimpan. Tutup sekali lagi untuk membuangnya."), UI.Warn);
            }
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _run++;
            foreach (var s in _sources) s.Dispose();
            IslandWindow.Instance?.KeepOpen(false);
            if (_cur == this) _cur = null;
        };

        Rebuild();
    }

    /// <summary>For <c>--ui-test</c>: the window content with thumbnails drawn, not shown.</summary>
    internal static FrameworkElement Preview(string[] paths, bool options)
    {
        var w = new PdfStudioWindow(paths.Select(p => PdfSource.Open(p)).ToList(), true);
        if (options) w._optPanel.Visibility = Visibility.Visible;
        w.Msg(L.T("Seret halaman untuk mengurutkan."), null);
        var c = (FrameworkElement)w.Content;
        w.Content = null;
        return c;
    }

    // ---------- the grid ----------

    Border Pill(string text, Action click)
    {
        var b = UI.Btn(UI.T(text, 12, UI.Fg), click, UI.Card, 8, new Thickness(10, 4, 10, 4));
        b.Margin = new Thickness(0, 0, 8, 0);
        return b;
    }

    void Msg(string text, Brush color)
    {
        _msg.Text = text ?? L.T("Seret halaman untuk mengurutkan. Seret PDF atau gambar dari Explorer ke sela halaman untuk menyisipkan. Ctrl+panah menggeser, Del menghapus.");
        _msg.Foreground = text == null ? UI.Faint : color ?? UI.Dim;
        _msg.TextWrapping = TextWrapping.Wrap;
    }

    void UpdateTop()
    {
        int n = _pl.Items.Count, files = _pl.Items.Select(p => p.Src).Distinct().Count();
        _sub.Text = L.F("{0} · {1} halaman · {2}", _main.Name, n, FileCompress.FmtSize(_main.Bytes)) + (files > 1 ? "  " + L.F("gabungan {0} file", files) : "");
        _undoBtn.IsEnabled = _pl.CanUndo;
        _undoBtn.Opacity = _pl.CanUndo ? 1 : .4;
        _saveBtn.IsEnabled = n > 0;
        _saveBtn.Opacity = n > 0 ? 1 : .4;
        _empty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Rebuild(int focus = -1)
    {
        _armed = false;
        double off = _sv.VerticalOffset;
        _wrap.Children.Clear();
        _cells.Clear();
        for (int i = 0; i < _pl.Items.Count; i++)
        {
            var c = MakeCell(i, _pl.Items[i]);
            _cells.Add(c);
            _wrap.Children.Add(c.Root);
        }
        Msg(null, null);
        UpdateTop();
        _sv.UpdateLayout();
        _sv.ScrollToVerticalOffset(off);
        if (focus >= 0 && focus < _cells.Count) { _cells[focus].Thumb.Focus(); _cells[focus].Root.BringIntoView(); }
        if (_sync) foreach (var c in _cells) { if (c.Img.Source == null) c.Img.Source = c.Ref.Src.Thumb(c.Ref.Index); }
        else _ = FillThumbs();
    }

    async Task FillThumbs()
    {
        int run = ++_run;
        var todo = _cells.Where(c => c.Img.Source == null).Select(c => (c.Ref.Src, c.Ref.Index)).Distinct().ToList();
        foreach (var (src, idx) in todo)
        {
            if (run != _run || _closed) return;
            var t = await Task.Run(() => src.Thumb(idx));
            if (run != _run || _closed) return;
            if (t != null) foreach (var c in _cells) if (c.Ref.Src == src && c.Ref.Index == idx) c.Img.Source = t;
        }
    }

    Border Ico(string glyph, string tip, Action click)
    {
        var b = UI.IconBtn(glyph, click, 12);
        b.Padding = new Thickness(6);
        b.ToolTip = L.T(tip);
        AutomationProperties.SetName(b, L.T(tip));
        return b;
    }

    Cell MakeCell(int i, PdfPageRef r)
    {
        var c = new Cell { Ref = r };
        c.Root = new Grid { Margin = new Thickness(2, 0, 2, 10) };
        c.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
        c.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        c.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
        Border Bar() => new() { Width = 3, CornerRadius = new CornerRadius(2), Background = Brushes.Transparent, Margin = new Thickness(1, 6, 1, 6) };
        c.Left = Bar();
        c.Right = Bar();
        c.Root.Children.Add(c.Left.At(0, 0));
        c.Root.Children.Add(c.Right.At(0, 2));

        c.Img = new Image { Stretch = Stretch.Uniform, Source = r.Src.CachedThumb(r.Index) };
        if (r.Rot != 0) c.Img.LayoutTransform = new RotateTransform(r.Rot);
        var num = new Border
        {
            Background = UI.B("#B3000000"), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1, 7, 2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6),
            Child = UI.T("", 11.5, Brushes.White, true)
        };
        ((TextBlock)num.Child).Text = (i + 1).ToString();
        var host = new Grid { Width = 134, Height = 184, Background = UI.Card, ClipToBounds = true };
        host.Children.Add(c.Img);
        host.Children.Add(num);

        c.Thumb = new Border { Child = host, CornerRadius = new CornerRadius(4), Focusable = true, FocusVisualStyle = null, Cursor = Cursors.SizeAll, Background = Brushes.Transparent };
        c.Thumb.ToolTip = L.F("Halaman {0}. Seret untuk memindahkan.", i + 1);
        AutomationProperties.SetName(c.Thumb, L.F("Halaman {0}", i + 1));

        var col = new StackPanel();
        col.Children.Add(c.Thumb);
        var cap = UI.T("", 11, UI.Dim);
        cap.Margin = new Thickness(2, 5, 2, 0);
        if (r.Src != _main || r.Index != i)
        {
            cap.Text = r.Src == _main ? L.F("dari hal. {0}", r.Index + 1) : L.F("{0} hal. {1}", r.Src.Name, r.Index + 1);
            cap.ToolTip = r.Src.Path;
        }
        else cap.Text = " ";
        col.Children.Add(cap);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
        tools.Children.Add(Ico("", "Sisipkan PDF atau gambar setelah halaman ini", () => _ = AddFromPicker(i + 1)));
        tools.Children.Add(Ico("", "Ganti halaman ini dengan PDF atau gambar lain", () => _ = AddFromPicker(i, replace: true)));
        tools.Children.Add(Ico("", "Putar halaman ini", () => { _pl.Rotate(i, 90); Rebuild(i); }));
        tools.Children.Add(Ico("", "Simpan halaman ini sebagai PDF", () => _ = SaveAs(new List<PdfPageRef> { r }, Path.GetFileNameWithoutExtension(r.Src.Name) + "_hal" + (r.Index + 1) + ".pdf", false)));
        tools.Children.Add(Ico("", "Hapus halaman ini", () => Delete(i)));
        col.Children.Add(tools);

        c.Card = new Border { Background = UI.WinCard, BorderBrush = UI.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(6), Width = 148, Child = col };
        c.Root.Children.Add(c.Card.At(0, 1));

        // keyboard: Del removes, Ctrl+arrows move; focus shows as an accent border
        c.Thumb.GotKeyboardFocus += (_, _) => c.Card.BorderBrush = UI.Accent;
        c.Thumb.LostKeyboardFocus += (_, _) => c.Card.BorderBrush = UI.Hairline;
        c.Thumb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete) { e.Handled = true; Delete(i); }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Left && _pl.Move(i, i - 1)) { e.Handled = true; Rebuild(i - 1); }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Right && _pl.Move(i, i + 2)) { e.Handled = true; Rebuild(i + 1); }
        };

        // drag out: a press that moves far enough starts it, so a plain click only focuses
        bool pressed = false;
        c.Thumb.PreviewMouseLeftButtonDown += (_, e) => { pressed = true; _dragFrom = e.GetPosition(null); c.Thumb.Focus(); };
        c.Thumb.MouseLeftButtonUp += (_, _) => pressed = false;
        c.Thumb.MouseMove += (_, e) =>
        {
            if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(null) - _dragFrom;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = false;
            c.Card.Opacity = .45;
            try { DragDrop.DoDragDrop(c.Thumb, new DataObject(PageFormat, i), DragDropEffects.Move); }
            finally { c.Card.Opacity = 1; Marker(-1); }
        };

        SetDrop(c.Root);
        return c;
    }

    static void SetDrop(DependencyObject d)
    {
        if (d is UIElement u) u.AllowDrop = true;
        for (int k = 0, n = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(d) : 0; k < n; k++) SetDrop(VisualTreeHelper.GetChild(d, k));
    }

    void Delete(int i)
    {
        if (i < 0 || i >= _pl.Items.Count) return;
        _pl.Delete(i);
        Rebuild(Math.Min(i, _pl.Items.Count - 1));
        Msg(L.T("Halaman dihapus. Ctrl+Z atau Urungkan membatalkan."), UI.Dim);
    }

    void Undo()
    {
        if (!_pl.CanUndo) return;
        _pl.Undo();
        Rebuild();
    }

    // ---------- drag and drop (inside the window and from Explorer) ----------

    /// <summary>The gap (0..n) nearest to a point in the page grid: before a page on its left half, after it on its right half.</summary>
    int GapAt(Point p)
    {
        int lastInRow = -1;
        for (int i = 0; i < _cells.Count; i++)
        {
            var o = _cells[i].Root.TranslatePoint(new Point(0, 0), _wrap);
            double w = _cells[i].Root.ActualWidth, h = _cells[i].Root.ActualHeight;
            if (p.Y >= o.Y && p.Y <= o.Y + h)
            {
                if (p.X < o.X + w / 2) return i;
                lastInRow = i;
            }
            else if (p.Y < o.Y) return lastInRow >= 0 ? lastInRow + 1 : i;
        }
        return _cells.Count;
    }

    void Marker(int gap)
    {
        _gap = gap;
        for (int i = 0; i < _cells.Count; i++)
        {
            _cells[i].Left.Background = i == gap ? UI.Accent : Brushes.Transparent;
            _cells[i].Right.Background = i == _cells.Count - 1 && gap == _cells.Count ? UI.Accent : Brushes.Transparent;
        }
    }

    static bool HasFiles(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Any(PdfSource.Takes);

    void OnDragOver(object s, DragEventArgs e)
    {
        bool page = e.Data.GetDataPresent(PageFormat);
        if (!page && !HasFiles(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        e.Effects = page ? DragDropEffects.Move : DragDropEffects.Copy;
        Marker(GapAt(e.GetPosition(_wrap)));
        var v = e.GetPosition(_sv);
        if (v.Y < 36) _sv.ScrollToVerticalOffset(_sv.VerticalOffset - 24);
        else if (v.Y > _sv.ActualHeight - 36) _sv.ScrollToVerticalOffset(_sv.VerticalOffset + 24);
        e.Handled = true;
    }

    void OnDrop(object s, DragEventArgs e)
    {
        int gap = _gap >= 0 ? _gap : GapAt(e.GetPosition(_wrap));
        Marker(-1);
        e.Handled = true;
        if (e.Data.GetDataPresent(PageFormat))
        {
            int from = (int)e.Data.GetData(PageFormat);
            if (_pl.Move(from, gap)) { int to = gap > from ? gap - 1 : gap; Rebuild(to); Msg(L.F("Halaman dipindah ke posisi {0}", to + 1), UI.Good); }
        }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files) _ = AddFiles(files, gap);
    }

    // ---------- adding, saving ----------

    async Task AddFromPicker(int gap, bool replace = false)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T(Filter.Split('|')[0]) + "|" + Filter.Split('|')[1], Multiselect = true };
        if (dlg.ShowDialog(this) == true) await AddFiles(dlg.FileNames, gap, replace);
    }

    /// <summary>Opens files and puts all their pages at a gap (int.MaxValue = the end), or in place of one page.</summary>
    async Task AddFiles(string[] paths, int gap, bool replace = false)
    {
        var files = paths.Where(PdfSource.Takes).ToArray();
        if (files.Length == 0) { Msg(L.T("Hanya PDF dan gambar yang bisa ditambahkan"), UI.Warn); return; }
        if (_busy) return;
        _busy = true;
        Msg(L.T("Membuka file…"), UI.Dim);
        var opened = new List<PdfSource>();
        try
        {
            foreach (var f in files) opened.Add(await OpenAsync(f, this));
            var pages = opened.SelectMany(s => s.Pages()).ToList();
            _sources.AddRange(opened);
            opened.Clear();
            int at = Math.Min(gap, _pl.Items.Count);
            if (replace) _pl.Replace(gap, pages); else _pl.Insert(at, pages);
            Rebuild(replace ? gap : at);
            Msg(L.F("{0} halaman ditambahkan", pages.Count), UI.Good);
        }
        catch (OperationCanceledException) { Msg(null, null); }
        catch (Exception ex) { App.Log(ex); Msg(ex is FormatException ? L.T(ex.Message) : ex.Message, UI.Bad); }
        finally { foreach (var s in opened) s.Dispose(); _busy = false; }
    }

    PdfSaveOptions Options() => new(
        _numCk.IsChecked == true ? (_numPos.Text == L.T("Kanan") ? "Kanan" : "Tengah") : null,
        _wmCk.IsChecked == true ? _wmBox.Text : null,
        _pwCk.IsChecked == true ? _pwBox.Text : null);

    Task SaveAll()
    {
        var o = Options();
        if (_wmCk.IsChecked == true && string.IsNullOrWhiteSpace(_wmBox.Text)) { Msg(L.T("Isi teks watermark"), UI.Warn); return Task.CompletedTask; }
        var dir = Path.GetDirectoryName(Path.GetFullPath(_main.Path));
        var name = Path.GetFileName(ToolFiles.Free(dir, Path.GetFileNameWithoutExtension(_main.Name) + "_susun", ".pdf"));
        return SaveAs(_pl.Items.ToList(), name, true, o);
    }

    async Task SaveAs(List<PdfPageRef> pages, string suggest, bool whole, PdfSaveOptions opt = null)
    {
        if (_busy || pages.Count == 0) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "PDF|*.pdf", DefaultExt = ".pdf", AddExtension = true, FileName = suggest,
            InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(_main.Path))
        };
        if (dlg.ShowDialog(this) != true) return;
        _busy = true;
        Msg(L.T("Menyimpan…"), UI.Dim);
        try
        {
            await Task.Run(() => PdfSource.Write(pages, dlg.FileName, opt));
            if (whole) _pl.MarkSaved();
            Shelf.Add(dlg.FileName);
            var text = L.F("Tersimpan: {0}", Path.GetFileName(dlg.FileName));
            Msg(text, UI.Good);
            IslandWindow.Instance?.Alert(text, 6, null, false);
        }
        catch (Exception ex) { App.Log(ex); Msg(ex is FormatException ? L.T(ex.Message) : ex.Message, UI.Bad); }
        finally { _busy = false; }
    }

    /// <summary>One file per page in a new folder beside the first PDF (PDFs or PNGs).</summary>
    async Task Batch(string folderSuffix, string ext, Action<PdfPageRef, string, int> one)
    {
        if (_busy || _pl.Items.Count == 0) return;
        _busy = true;
        var pages = _pl.Items.ToList();
        var stem = Path.GetFileNameWithoutExtension(_main.Name);
        var dir = ToolFiles.Free(Path.GetDirectoryName(Path.GetFullPath(_main.Path)), stem + folderSuffix, "");
        Msg(L.T("Menyimpan…"), UI.Dim);
        try
        {
            Directory.CreateDirectory(dir);
            int digits = Math.Max(3, pages.Count.ToString().Length);
            await Task.Run(() =>
            {
                for (int i = 0; i < pages.Count; i++)
                    one(pages[i], Path.Combine(dir, (ext == ".pdf" ? stem + "_" : "") + (i + 1).ToString($"D{digits}") + ext), i);
            });
            var text = L.F("Tersimpan: {0}", Path.GetFileName(dir));
            Msg(text, UI.Good);
            IslandWindow.Instance?.Alert(text, 6, null, false);
            try { Process.Start("explorer.exe", $"\"{dir}\""); } catch (Exception ex) { App.Log(ex); }
        }
        catch (Exception ex)
        {
            App.Log(ex);
            try { Directory.Delete(dir, true); } catch { }
            Msg(ex is FormatException ? L.T(ex.Message) : ex.Message, UI.Bad);
        }
        finally { _busy = false; }
    }
}
