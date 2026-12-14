using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace ZaxLet;

/// <summary>
/// The page of the "PDF Studio" tool inside the Tools window. Every page is a thumbnail: drag to reorder, delete, turn, crop,
/// preview large, save one page, insert or replace pages from other PDFs and pictures. Saving goes through one "Save as" dialog
/// (PDF, one PDF per page, PNG, JPG) and can add page numbers, a watermark, a password or compress to a target size.
/// Page work lives in <see cref="PageList"/> and <see cref="PdfSource"/>; this class is only the view.
/// </summary>
public sealed class PdfStudioView : Grid, IToolStudio
{
    const string PageFormat = "zaxlet-pdf-page";
    const string Pick = "PDF dan gambar|*.pdf;*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp";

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
    readonly bool _sync;
    PdfSource _main;
    readonly WrapPanel _wrap = new() { Margin = new Thickness(0, 0, 6, 0) };
    readonly ScrollViewer _sv;
    readonly TextBlock _sub, _msg, _emptyText;
    readonly Border _undoBtn, _saveBtn, _optPanel, _empty;
    readonly CheckBox _numCk, _wmCk, _pwCk, _zipCk;
    readonly TextBox _wmBox, _pwBox, _zipBox, _rangeBox;
    readonly TextBlock _numPos, _sigLabel;
    string _sigPath;
    readonly TextBox _sigPageBox;
    bool _busy, _armed, _closed;
    int _gap = -1, _run;
    Point _dragFrom;

    // preview and crop editor
    readonly Grid _ov = new() { Focusable = true };
    readonly Grid _pvHost = new();
    readonly Image _pvImg = new() { Stretch = Stretch.Fill };
    readonly Canvas _pvCanvas = new() { Background = Brushes.Transparent, Cursor = Cursors.Cross };
    readonly Rectangle _sel = new() { Stroke = ToolboxArt.Tint("PDF"), StrokeThickness = 2, Fill = ToolboxArt.Tint("PDF", 0x2E), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    readonly TextBlock _pvTitle, _pvHint;
    readonly UIElement _pvNormal, _pvCropBar;
    BitmapSource _pvFull;
    int _pv, _pvTok;
    bool _cropMode;
    Point _selFrom;
    Frac? _selFrac;   // the drawn area, as fractions of the displayed (turned) page

    public bool Dirty => _pl.Dirty;

    Window Owner => Window.GetWindow(this);

    // ---------- build ----------

    /// <param name="sync">Draws thumbnails on the calling thread (for <c>--ui-test</c>, which renders without a running dispatcher loop).</param>
    public PdfStudioView(bool sync = false)
    {
        _sync = sync;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Focusable = true;

        // toolbar
        var bar = UI.Cols(-1, 0, 0, 0, 0);
        _sub = UI.T("", 12.5, UI.Dim);
        _sub.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(_sub);
        _undoBtn = Btn("\uE7A7", "Urungkan", Undo);
        bar.Children.Add(_undoBtn.At(0, 1));
        bar.Children.Add(Btn("\uE710", "Tambah file", () => _ = AddFromPicker(int.MaxValue)).At(0, 2));
        bar.Children.Add(Btn("\uE713", "Opsi", () => _optPanel.Visibility = _optPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible).At(0, 3));
        _saveBtn = Btn("\uE74E", "Simpan sebagai…", () => _ = SaveDialog(_pl.Items.ToList(), true), true);
        bar.Children.Add(_saveBtn.At(0, 4));
        var barCard = new Border
        {
            Background = UI.WinCard, BorderBrush = UI.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 0, 0, 10), Child = bar
        };
        Children.Add(barCard.At(0));

        // options
        TextBox Field(double width, string name)
        {
            var t = new TextBox { Width = width, FontSize = 12.5, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = UI.Card, BorderBrush = UI.Track, BorderThickness = new Thickness(1), Padding = new Thickness(6, 3, 6, 3), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            AutomationProperties.SetName(t, L.T(name));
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
        var saveOpts = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        saveOpts.Children.Add(OptLabel("Saat disimpan sebagai PDF"));
        saveOpts.Children.Add(Check("Nomor halaman", out _numCk));
        _numPos = UI.T("Tengah", 12, UI.Fg, true);
        var posBtn = UI.Btn(_numPos, () => _numPos.Text = _numPos.Text == L.T("Tengah") ? L.T("Kanan") : L.T("Tengah"), UI.Card, 8, new Thickness(8, 3, 8, 3));
        posBtn.Margin = new Thickness(0, 0, 18, 0);
        posBtn.ToolTip = L.T("Posisi nomor");
        saveOpts.Children.Add(posBtn);
        saveOpts.Children.Add(Check("Watermark", out _wmCk));
        _wmBox = Field(110, "Teks watermark");
        _wmBox.Text = "DRAFT";
        saveOpts.Children.Add(_wmBox);
        saveOpts.Children.Add(Check("Sandi", out _pwCk));
        _pwBox = Field(110, "Sandi");
        saveOpts.Children.Add(_pwBox);
        saveOpts.Children.Add(Check("Kompres maks (KB)", out _zipCk));
        _zipBox = Field(70, "Ukuran maksimal dalam KB");
        _zipBox.Text = "500";
        saveOpts.Children.Add(_zipBox);
        _sigLabel = UI.T("Tanda tangan", 12, UI.Fg, true);
        var sigBtn = UI.Btn(_sigLabel, PickSignature, UI.Card, 8, new Thickness(8, 3, 8, 3));
        sigBtn.Margin = new Thickness(0, 0, 6, 0);
        saveOpts.Children.Add(sigBtn);
        _sigPageBox = Field(44, "Halaman tanda tangan (1..n)");
        _sigPageBox.Text = "1";
        saveOpts.Children.Add(_sigPageBox);

        var bulk = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        bulk.Children.Add(OptLabel("Semua halaman"));
        bulk.Children.Add(Pill("Putar semua", () => { if (_pl.Items.Count > 0) { _pl.Rotate(-1, 90); Rebuild(); } }));
        bulk.Children.Add(Pill("Balik urutan", () => { if (_pl.Items.Count > 1) { _pl.Reverse(); Rebuild(); } }));
        bulk.Children.Add(OptLabel("Halaman:"));
        _rangeBox = Field(110, "Daftar halaman, contoh 1,3,5-7");
        _rangeBox.Margin = new Thickness(0, 0, 8, 0);
        bulk.Children.Add(_rangeBox);
        bulk.Children.Add(Pill("Ambil saja", () => ApplyRange(true)));
        bulk.Children.Add(Pill("Buang", () => ApplyRange(false)));
        var optBox = new StackPanel();
        optBox.Children.Add(saveOpts);
        optBox.Children.Add(bulk);
        _optPanel = new Border
        {
            Background = UI.WinCard, BorderBrush = UI.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 10), Child = optBox, Visibility = Visibility.Collapsed
        };
        Children.Add(_optPanel.At(1));

        // pages and empty state
        _sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _wrap };
        _emptyText = UI.T("", 13, UI.Fg);
        _emptyText.TextWrapping = TextWrapping.Wrap;
        _emptyText.TextAlignment = TextAlignment.Center;
        _emptyText.Margin = new Thickness(0, 10, 0, 4);
        var accepts = UI.T("PDF, JPG, PNG, BMP, GIF, TIFF, WebP · bisa beberapa sekaligus", 11.5, UI.Dim);
        accepts.TextWrapping = TextWrapping.Wrap;
        accepts.TextAlignment = TextAlignment.Center;
        accepts.Margin = new Thickness(0, 0, 0, 14);
        var pickBtn = UI.Btn(UI.T("Pilih PDF atau gambar", 13, ToolboxArt.Ink, true), () => _ = AddFromPicker(int.MaxValue), ToolboxArt.Tint("PDF"), 8, new Thickness(18, 8, 18, 8));
        pickBtn.HorizontalAlignment = HorizontalAlignment.Center;
        var emptyCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 440 };
        var emptyBadge = ToolboxArt.Badge("PDF", "\uEA90", 44);
        emptyBadge.HorizontalAlignment = HorizontalAlignment.Center;
        emptyCol.Children.Add(emptyBadge);
        emptyCol.Children.Add(_emptyText);
        emptyCol.Children.Add(accepts);
        emptyCol.Children.Add(pickBtn);
        _empty = new Border
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Background = ToolboxArt.Tint("PDF", 0x14), BorderBrush = ToolboxArt.Tint("PDF", 0x66), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(28, 24, 28, 24), Child = emptyCol
        };
        var body = new Grid { Background = Brushes.Transparent };
        body.Children.Add(_sv);
        body.Children.Add(_empty);
        Children.Add(body.At(2));

        _msg = UI.T("", 11.5, UI.Dim);
        _msg.Margin = new Thickness(0, 8, 0, 0);
        _msg.TextWrapping = TextWrapping.Wrap;
        Children.Add(_msg.At(3));

        // preview and crop editor, over everything
        _ov.Visibility = Visibility.Collapsed;
        _ov.Background = UI.WinBg;
        _ov.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _ov.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _ov.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var pvBar = UI.Cols(0, 0, -1, 0, 0, 0);
        pvBar.Margin = new Thickness(12, 10, 12, 0);
        var prev = UI.IconBtn("\uE76B", () => StepPreview(-1), 13, UI.Card);
        prev.ToolTip = L.T("Halaman sebelumnya");
        var next = UI.IconBtn("\uE76C", () => StepPreview(1), 13, UI.Card);
        next.ToolTip = L.T("Halaman berikutnya");
        next.Margin = new Thickness(6, 0, 10, 0);
        pvBar.Children.Add(prev);
        pvBar.Children.Add(next.At(0, 1));
        _pvTitle = UI.T("", 14, UI.Fg, true);
        _pvTitle.Margin = new Thickness(0, 0, 10, 0);
        pvBar.Children.Add(_pvTitle.At(0, 2));
        var normal = new StackPanel { Orientation = Orientation.Horizontal };
        normal.Children.Add(Btn("\uE7AD", "Putar", () => { _pl.Rotate(_pv, 90); AfterEdit(); }));
        normal.Children.Add(Btn("\uE7A8", "Potong", EnterCrop));
        normal.Children.Add(Btn("\uE8C8", "Gandakan", () => { _pl.Duplicate(_pv); _pv++; AfterEdit(); }));
        normal.Children.Add(Btn("\uE74D", "Hapus", () => { _pl.Delete(_pv); _pv = Math.Min(_pv, _pl.Items.Count - 1); AfterEdit(); }));
        _pvNormal = normal;
        var cropBar = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        cropBar.Children.Add(Btn("\uE73E", "Terapkan potongan", ApplyCrop, true));
        cropBar.Children.Add(Btn("\uE894", "Hapus potongan", () => { _pl.Crop(_pv, null); ExitCrop(); AfterEdit(); }));
        cropBar.Children.Add(Btn("\uE711", "Batal", ExitCrop));
        _pvCropBar = cropBar;
        var pvTools = new Grid();
        pvTools.Children.Add(normal);
        pvTools.Children.Add(cropBar);
        pvBar.Children.Add(pvTools.At(0, 3));
        var pvClose = UI.IconBtn("\uE711", ClosePreview, 12, UI.Card);
        pvClose.Padding = new Thickness(6);
        pvClose.Margin = new Thickness(10, 0, 0, 0);
        pvClose.ToolTip = L.T("Tutup pratinjau");
        pvBar.Children.Add(pvClose.At(0, 5));
        _ov.Children.Add(pvBar.At(0));

        _pvHost.Children.Add(_pvImg);
        _pvHost.Children.Add(_pvCanvas);
        _pvCanvas.Children.Add(_sel);
        _pvCanvas.MouseLeftButtonDown += CropDown;
        _pvCanvas.MouseMove += CropMove;
        _pvCanvas.MouseLeftButtonUp += CropUp;
        _ov.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Margin = new Thickness(16, 12, 16, 12), Child = _pvHost }.At(1));
        _pvHint = UI.T("", 12, UI.Dim);
        _pvHint.HorizontalAlignment = HorizontalAlignment.Center;
        _pvHint.Margin = new Thickness(0, 0, 0, 10);
        _ov.Children.Add(_pvHint.At(2));
        Children.Add(_ov.At(0, 0));
        SetRowSpan(_ov, 4);

        // drag and drop from Explorer and between pages
        AllowDrop = true;
        _sv.AllowDrop = true; _wrap.AllowDrop = true; body.AllowDrop = true; _empty.AllowDrop = true;
        DragOver += OnDragOver;
        DragLeave += (_, _) => Marker(-1);
        Drop += OnDrop;
        KeyDown += (_, e) =>
        {
            if (_ov.Visibility == Visibility.Visible)
            {
                if (e.Key == Key.Left) { e.Handled = true; StepPreview(-1); }
                else if (e.Key == Key.Right) { e.Handled = true; StepPreview(1); }
            }
            else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Undo(); }
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _ = SaveDialog(_pl.Items.ToList(), true); }
        };

        Rebuild();
    }

    /// <summary>For <c>--ui-test</c>: a view with these files opened, thumbnails drawn.</summary>
    internal static PdfStudioView Preview(string[] paths, bool options)
    {
        var v = new PdfStudioView(true);
        foreach (var p in paths) v.Attach(PdfSource.Open(p));
        v.Rebuild();
        if (options) v._optPanel.Visibility = Visibility.Visible;
        v.Msg(null, null);
        return v;
    }

    // ---------- small pieces ----------

    Border Btn(string glyph, string text, Action click, bool primary = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var ic = UI.Icon(glyph, 13, primary ? ToolboxArt.Ink : UI.Fg);
        ic.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(ic);
        row.Children.Add(UI.T(text, 12, primary ? ToolboxArt.Ink : UI.Fg, primary));
        var b = UI.Btn(row, click, primary ? ToolboxArt.Tint("PDF") : UI.WinBg, 8, new Thickness(10, 5, 10, 5));
        b.BorderBrush = primary ? ToolboxArt.Tint("PDF") : UI.WinSep;
        b.BorderThickness = new Thickness(1);
        b.Margin = new Thickness(6, 0, 0, 0);
        b.VerticalAlignment = VerticalAlignment.Center;
        return b;
    }

    Border Pill(string text, Action click)
    {
        var b = UI.Btn(UI.T(text, 12, UI.Fg), click, UI.Card, 8, new Thickness(10, 4, 10, 4));
        b.Margin = new Thickness(0, 0, 8, 0);
        return b;
    }

    static TextBlock OptLabel(string text)
    {
        var t = UI.T(text, 11.5, UI.Faint, true);
        t.Margin = new Thickness(0, 0, 12, 0);
        return t;
    }

    void Msg(string text, Brush color)
    {
        _msg.Text = text ?? L.T("Seret halaman untuk mengurutkan. Seret PDF atau gambar dari Explorer ke sela halaman untuk menyisipkan. Klik dua kali untuk pratinjau. Ctrl+panah menggeser, Del menghapus.");
        _msg.Foreground = text == null ? UI.Faint : color ?? UI.Dim;
    }

    string Dir => _main != null ? Path.GetDirectoryName(Path.GetFullPath(_main.Path)) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    // ---------- leaving ----------

    /// <summary>Esc closes the crop editor, then the preview. False when there is nothing to close.</summary>
    public bool CloseTop()
    {
        if (_cropMode) { ExitCrop(); return true; }
        if (_ov.Visibility == Visibility.Visible) { ClosePreview(); return true; }
        return false;
    }

    /// <summary>False the first time when there are unsaved changes (the message asks to leave again).</summary>
    public bool CanLeave()
    {
        if (!_pl.Dirty || _armed) return true;
        _armed = true;
        Msg(L.T("Ada perubahan yang belum disimpan. Keluar sekali lagi untuk membuangnya."), UI.Warn);
        return false;
    }

    public void Release()
    {
        _closed = true;
        _run++;
        if (_busy) return;   // active save/render will see _closed and dispose _sources in finally
        foreach (var s in _sources) s.Dispose();
        _sources.Clear();
    }

    // ---------- the grid ----------

    void UpdateTop()
    {
        int n = _pl.Items.Count, files = _pl.Items.Select(p => p.Src).Distinct().Count();
        _sub.Text = _main == null ? L.T("Belum ada file") : L.F("{0} · {1} halaman · {2}", _main.Name, n, FileCompress.FmtSize(_main.Bytes)) + (files > 1 ? "  " + L.F("gabungan {0} file", files) : "");
        _undoBtn.IsEnabled = _pl.CanUndo;
        _undoBtn.Opacity = _pl.CanUndo ? 1 : .4;
        _saveBtn.IsEnabled = n > 0;
        _saveBtn.Opacity = n > 0 ? 1 : .4;
        _empty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        _emptyText.Text = _main == null ? L.T("Seret PDF atau gambar ke sini, atau pilih dari komputer. Beberapa file sekaligus akan digabung.") : L.T("Semua halaman dihapus. Urungkan, atau tambah file.");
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
        if (_sync) foreach (var c in _cells) { if (c.Img.Source == null) c.Img.Source = Shown(c.Ref, c.Ref.Src.Thumb(c.Ref.Index)); }
        else _ = FillThumbs();
    }

    static BitmapSource Shown(PdfPageRef r, BitmapSource thumb) => thumb == null ? null : PdfSource.Cut(thumb, r.Crop);

    async Task FillThumbs()
    {
        int run = ++_run;
        var todo = _cells.Where(c => c.Img.Source == null).Select(c => (c.Ref.Src, c.Ref.Index)).Distinct().ToList();
        foreach (var (src, idx) in todo)
        {
            if (run != _run || _closed) return;
            var t = await Task.Run(() => src.Thumb(idx));
            if (run != _run || _closed) return;
            if (t != null) foreach (var c in _cells) if (c.Ref.Src == src && c.Ref.Index == idx) c.Img.Source = Shown(c.Ref, t);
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

        c.Img = new Image { Stretch = Stretch.Uniform, Source = Shown(r, r.Src.CachedThumb(r.Index)) };
        if (r.Rot != 0) c.Img.LayoutTransform = new RotateTransform(r.Rot);
        var num = new Border
        {
            Background = UI.B("#B3000000"), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1, 7, 2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6),
            Child = UI.T("", 11.5, Brushes.White, true)
        };
        ((TextBlock)num.Child).Text = (i + 1).ToString();
        var host = new Grid { Width = 146, Height = 196, Background = UI.Card, ClipToBounds = true };
        host.Children.Add(c.Img);
        host.Children.Add(num);
        if (r.Crop != null)
        {
            var cut = new Border { Background = UI.B("#B3000000"), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0), Child = UI.Icon("\uE7A8", 11, Brushes.White) };
            cut.ToolTip = L.T("Halaman ini dipotong");
            host.Children.Add(cut);
        }

        c.Thumb = new Border { Child = host, CornerRadius = new CornerRadius(4), Focusable = true, FocusVisualStyle = null, Cursor = Cursors.SizeAll, Background = Brushes.Transparent };
        c.Thumb.ToolTip = L.F("Halaman {0}. Seret untuk memindahkan, klik dua kali untuk pratinjau.", i + 1);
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
        tools.Children.Add(Ico("\uE7B3", "Pratinjau besar, potong", () => OpenPreview(i)));
        tools.Children.Add(Ico("\uE710", "Sisipkan PDF atau gambar setelah halaman ini", () => _ = AddFromPicker(i + 1)));
        tools.Children.Add(Ico("\uE8AB", "Ganti halaman ini dengan PDF atau gambar lain", () => _ = AddFromPicker(i, replace: true)));
        tools.Children.Add(Ico("\uE7AD", "Putar halaman ini", () => { _pl.Rotate(i, 90); Rebuild(i); }));
        tools.Children.Add(Ico("\uE896", "Simpan halaman ini (PDF atau gambar)", () => _ = SaveDialog(new List<PdfPageRef> { r }, false)));
        tools.Children.Add(Ico("\uE74D", "Hapus halaman ini", () => Delete(i)));
        col.Children.Add(tools);

        c.Card = new Border { Background = UI.WinCard, BorderBrush = UI.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(6), Width = 160, Child = col };
        c.Root.Children.Add(c.Card.At(0, 1));

        // keyboard: Del removes, Ctrl+arrows move, Enter previews; focus shows as an accent border
        c.Thumb.GotKeyboardFocus += (_, _) => c.Card.BorderBrush = ToolboxArt.Tint("PDF");
        c.Thumb.LostKeyboardFocus += (_, _) => c.Card.BorderBrush = UI.Hairline;
        c.Thumb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete) { e.Handled = true; Delete(i); }
            else if (e.Key == Key.Enter) { e.Handled = true; OpenPreview(i); }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Left && _pl.Move(i, i - 1)) { e.Handled = true; Rebuild(i - 1); }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Right && _pl.Move(i, i + 2)) { e.Handled = true; Rebuild(i + 1); }
        };

        // drag out: a press that moves far enough starts it, so a plain click only focuses
        bool pressed = false;
        c.Thumb.PreviewMouseLeftButtonDown += (_, e) =>
        {
            pressed = true; _dragFrom = e.GetPosition(null); c.Thumb.Focus();
            if (e.ClickCount == 2) { pressed = false; OpenPreview(i); }
        };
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
        if (_ov.Visibility == Visibility.Visible) { if (_pl.Items.Count == 0) ClosePreview(); else { _pv = Math.Min(_pv, _pl.Items.Count - 1); LoadPreview(); } }
    }

    void ApplyRange(bool keep)
    {
        try
        {
            if (_pl.Items.Count == 0) return;
            var pages = ToolOps.Pages(_rangeBox.Text, _pl.Items.Count);
            var order = keep ? pages.Select(p => p - 1) : Enumerable.Range(0, _pl.Items.Count).Where(i => !pages.Contains(i + 1));
            if (!order.Any()) { Msg(L.T("Tidak ada halaman yang tersisa"), UI.Warn); return; }
            _pl.Keep(order);
            Rebuild();
            Msg(L.F("{0} halaman tersisa", _pl.Items.Count), UI.Good);
        }
        catch (FormatException ex) { Msg(ex.Message, UI.Warn); }
    }

    // ---------- preview and crop ----------

    void OpenPreview(int i)
    {
        if (i < 0 || i >= _pl.Items.Count) return;
        _pv = i;
        _cropMode = false;
        _ov.Visibility = Visibility.Visible;
        _ov.Focus();
        LoadPreview();
    }

    void ClosePreview()
    {
        _cropMode = false;
        _pvTok++;
        _ov.Visibility = Visibility.Collapsed;
        Focus();
    }

    void StepPreview(int d)
    {
        if (_cropMode) return;
        int n = Math.Clamp(_pv + d, 0, _pl.Items.Count - 1);
        if (n == _pv) return;
        _pv = n;
        LoadPreview();
    }

    /// <summary>After an edit made in the preview: the grid is rebuilt behind it, the page on screen follows.</summary>
    void AfterEdit()
    {
        Rebuild();
        if (_pl.Items.Count == 0) { ClosePreview(); return; }
        _pv = Math.Clamp(_pv, 0, _pl.Items.Count - 1);
        ShowPreview();
    }

    async void LoadPreview()
    {
        var r = _pl.Items[_pv];
        int tok = ++_pvTok;
        _pvFull = null;
        _pvTitle.Text = L.F("Halaman {0} dari {1}", _pv + 1, _pl.Items.Count);
        ShowPreview();
        BitmapSource big;
        try { big = _sync ? r.Src.Large(r.Index, 1100) : await Task.Run(() => r.Src.Large(r.Index, 1100)); }
        catch (Exception ex) { App.Log(ex); return; }
        if (tok != _pvTok || _closed) return;
        _pvFull = big;
        ShowPreview();
    }

    void ShowPreview()
    {
        var r = _pl.Items[_pv];
        _pvTitle.Text = L.F("Halaman {0} dari {1}", _pv + 1, _pl.Items.Count);
        _pvNormal.Visibility = _cropMode ? Visibility.Collapsed : Visibility.Visible;
        _pvCropBar.Visibility = _cropMode ? Visibility.Visible : Visibility.Collapsed;
        _pvHint.Text = _cropMode ? L.T("Seret di atas halaman untuk memilih area yang dipertahankan. Halaman lain tidak berubah.") : (r.Crop != null ? L.T("Halaman ini dipotong. Pilih Potong untuk mengubahnya.") : "");
        _sel.Visibility = Visibility.Collapsed;
        _selFrac = null;
        // the thumbnail stands in until the large render arrives
        BitmapSource src = _pvFull ?? r.Src.CachedThumb(r.Index);
        if (src == null) { _pvImg.Source = null; return; }
        if (!_cropMode) src = PdfSource.Cut(src, r.Crop);
        if (r.Rot != 0) { var t = new TransformedBitmap(src, new RotateTransform(r.Rot)); t.Freeze(); src = t; }
        _pvImg.Source = src;
        _pvHost.Width = _pvImg.Width = _pvCanvas.Width = src.PixelWidth;
        _pvHost.Height = _pvImg.Height = _pvCanvas.Height = src.PixelHeight;
    }

    void EnterCrop()
    {
        if (_pvFull == null) return;
        _cropMode = true;
        ShowPreview();
    }

    void ExitCrop()
    {
        _cropMode = false;
        if (_ov.Visibility == Visibility.Visible) ShowPreview();
    }

    void ApplyCrop()
    {
        if (_selFrac is not { } f) { _pvHint.Text = L.T("Seret di atas halaman dulu untuk memilih area."); return; }
        var r = _pl.Items[_pv];
        _pl.Crop(_pv, f.Unturn(r.Rot));   // stored relative to the page before the user's turn
        _cropMode = false;
        AfterEdit();
    }

    void CropDown(object s, MouseButtonEventArgs e)
    {
        if (!_cropMode) return;
        _selFrom = e.GetPosition(_pvCanvas);
        _pvCanvas.CaptureMouse();
        _sel.Visibility = Visibility.Visible;
        CropMove(s, e);
    }

    void CropMove(object s, MouseEventArgs e)
    {
        if (!_cropMode || !_pvCanvas.IsMouseCaptured) return;
        var p = e.GetPosition(_pvCanvas);
        double w = _pvCanvas.Width, h = _pvCanvas.Height;
        double x1 = Math.Clamp(Math.Min(_selFrom.X, p.X), 0, w), x2 = Math.Clamp(Math.Max(_selFrom.X, p.X), 0, w);
        double y1 = Math.Clamp(Math.Min(_selFrom.Y, p.Y), 0, h), y2 = Math.Clamp(Math.Max(_selFrom.Y, p.Y), 0, h);
        Canvas.SetLeft(_sel, x1); Canvas.SetTop(_sel, y1);
        _sel.Width = x2 - x1; _sel.Height = y2 - y1;
        _selFrac = x2 - x1 > w * .03 && y2 - y1 > h * .03 ? new Frac(x1 / w, y1 / h, (x2 - x1) / w, (y2 - y1) / h) : null;
    }

    void CropUp(object s, MouseButtonEventArgs e)
    {
        if (!_pvCanvas.IsMouseCaptured) return;
        _pvCanvas.ReleaseMouseCapture();
        if (_selFrac == null) _sel.Visibility = Visibility.Collapsed;
    }

    // ---------- drag and drop (inside the view and from Explorer) ----------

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
            _cells[i].Left.Background = i == gap ? ToolboxArt.Tint("PDF") : Brushes.Transparent;
            _cells[i].Right.Background = i == _cells.Count - 1 && gap == _cells.Count ? ToolboxArt.Tint("PDF") : Brushes.Transparent;
        }
    }

    static bool HasFiles(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Any(PdfSource.Takes);

    void OnDragOver(object s, DragEventArgs e)
    {
        bool page = e.Data.GetDataPresent(PageFormat);
        if (_ov.Visibility == Visibility.Visible || (!page && !HasFiles(e))) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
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

    // ---------- adding files ----------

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
        var pb = new PasswordBox { FontSize = 13, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = UI.Card, BorderBrush = UI.Track, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 10, 0, 10) };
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
        col.Children.Add(UI.T(wrong ? "Sandi salah, coba lagi." : "PDF ini dikunci dengan sandi.", 11.5, wrong ? UI.Bad : UI.Dim));
        col.Children.Add(pb);
        col.Children.Add(row);
        w.Content = new Border { Background = UI.WinBg, BorderBrush = UI.Track, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 14, 16, 14), Child = col };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        w.Loaded += (_, _) => pb.Focus();
        w.ShowDialog();
        return result;
    }

    async Task AddFromPicker(int gap, bool replace = false)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T(Pick.Split('|')[0]) + "|" + Pick.Split('|')[1], Multiselect = true };
        if (dlg.ShowDialog(Owner) == true) await AddFiles(dlg.FileNames, gap, replace);
    }

    /// <summary>Adds an already opened source (first one names the output).</summary>
    void Attach(PdfSource s)
    {
        _main ??= s;
        _sources.Add(s);
        _pl.Items.AddRange(s.Pages());
    }

    /// <summary>Opens files and puts all their pages at a gap (int.MaxValue = the end), or in place of one page.</summary>
    public async Task AddFiles(string[] paths, int gap = int.MaxValue, bool replace = false)
    {
        var files = paths.Where(PdfSource.Takes).ToArray();
        if (files.Length == 0) { Msg(L.T("Hanya PDF dan gambar yang bisa ditambahkan"), UI.Warn); return; }
        if (_busy) return;
        _busy = true;
        Msg(L.T("Membuka file…"), UI.Dim);
        var opened = new List<PdfSource>();
        try
        {
            foreach (var f in files) opened.Add(await OpenAsync(f, Owner));
            if (_closed) return;
            var pages = opened.SelectMany(s => s.Pages()).ToList();
            _main ??= opened[0];
            _sources.AddRange(opened);
            opened.Clear();
            int at = Math.Min(gap, _pl.Items.Count);
            if (replace) _pl.Replace(gap, pages);
            else if (_pl.Dirty || _pl.CanUndo || _pl.Items.Count > 0) _pl.Insert(at, pages);
            else { _pl.Items.AddRange(pages); at = 0; }   // the very first files: not an edit, nothing to undo
            Rebuild(replace ? gap : at);
            Msg(L.F("{0} halaman ditambahkan", pages.Count), UI.Good);
        }
        catch (OperationCanceledException) { Msg(null, null); }
        catch (Exception ex) { App.Log(ex); Msg(ex is FormatException ? L.T(ex.Message) : ex.Message, UI.Bad); }
        finally { foreach (var s in opened) s.Dispose(); _busy = false; }
    }

    // ---------- saving ----------

    public FrameworkElement Element => this;
    Task IToolStudio.AddFiles(string[] paths) => AddFiles(paths);
    public void SelectMode(string mode)
    {
        if (mode == "pdf-sign") _optPanel.Visibility = Visibility.Visible;
    }

    void PickSignature()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Gambar tanda tangan") + "|*.png;*.jpg;*.jpeg" };
        if (dlg.ShowDialog() != true) { _sigPath = null; _sigLabel.Text = L.T("Tanda tangan"); return; }
        _sigPath = dlg.FileName;
        _sigLabel.Text = Path.GetFileName(_sigPath);
    }

    PdfSaveOptions Options() => new(
        _numCk.IsChecked == true ? (_numPos.Text == L.T("Kanan") ? "Kanan" : "Tengah") : null,
        _wmCk.IsChecked == true ? _wmBox.Text : null,
        _pwCk.IsChecked == true ? _pwBox.Text : null,
        _sigPath,
        int.TryParse(_sigPageBox.Text, out var sp) ? Math.Max(0, sp - 1) : 0);

    /// <summary>One dialog for everything: name and place, and the type (PDF, one PDF per page, PNG, JPG).</summary>
    async Task SaveDialog(List<PdfPageRef> pages, bool whole)
    {
        if (_busy || pages.Count == 0) return;
        if (whole && _wmCk.IsChecked == true && string.IsNullOrWhiteSpace(_wmBox.Text)) { Msg(L.T("Isi teks watermark"), UI.Warn); return; }
        int zipKb = 0;
        if (whole && _zipCk.IsChecked == true)
        {
            if (_pwCk.IsChecked == true) { Msg(L.T("Kompres dan sandi tidak bisa sekaligus: simpan dengan kompres dulu, lalu beri sandi."), UI.Warn); return; }
            if (!int.TryParse(_zipBox.Text.Trim(), out zipKb) || zipKb < 20) { Msg(L.T("Ukuran kompres minimal 20 KB"), UI.Warn); return; }
        }
        var types = new List<(string Label, string Ext, string Kind)> { ("PDF", ".pdf", "pdf") };
        if (pages.Count > 1) types.Add(("PDF, satu file per halaman", ".pdf", "split"));
        types.Add(("Gambar PNG", ".png", "png"));
        types.Add(("Gambar JPG", ".jpg", "jpg"));
        string stem = _main != null ? Path.GetFileNameWithoutExtension(_main.Name) : "dokumen";
        string suggest = whole ? stem + "_susun" : stem + "_hal" + (pages[0].Index + 1);
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("Simpan sebagai"), Filter = string.Join("|", types.Select(t => L.T(t.Label) + "|*" + t.Ext)),
            FileName = Path.GetFileName(ToolFiles.Free(Dir, suggest, ".pdf")), InitialDirectory = Dir, AddExtension = true, DefaultExt = ".pdf"
        };
        if (dlg.ShowDialog(Owner) != true) return;
        var kind = types[dlg.FilterIndex - 1];
        string folder = Path.GetDirectoryName(dlg.FileName), name = Path.GetFileNameWithoutExtension(dlg.FileName);
        string single = Path.ChangeExtension(dlg.FileName, kind.Ext);
        if (!string.Equals(single, dlg.FileName, StringComparison.OrdinalIgnoreCase) && File.Exists(single)) single = ToolFiles.Free(folder, name, kind.Ext);   // the dialog only vetted the typed name

        _busy = true;
        Msg(L.T("Menyimpan…"), UI.Dim);
        var made = new List<string>();
        string note = null;
        try
        {
            var opt = whole && kind.Kind == "pdf" ? Options() : null;
            await Task.Run(() =>
            {
                switch (kind.Kind)
                {
                    case "pdf":
                        note = WritePdf(pages, single, opt, zipKb);
                        made.Add(single);
                        break;
                    case "split":
                    case "png":
                    case "jpg":
                        bool onePage = kind.Kind != "split" && pages.Count == 1;
                        int digits = Math.Max(3, pages.Count.ToString().Length);
                        for (int i = 0; i < pages.Count; i++)
                        {
                            string path = onePage ? single : ToolFiles.Free(folder, name + "_" + (i + 1).ToString($"D{digits}"), kind.Ext);
                            if (kind.Kind == "split") PdfSource.Write(new[] { pages[i] }, path);
                            else PdfSource.SaveImage(pages[i], 150, path, kind.Kind == "png");
                            made.Add(path);
                        }
                        break;
                }
            });
            if (whole && kind.Kind == "pdf") { _pl.MarkSaved(); _armed = false; }
            foreach (var m in made.Take(1)) Shelf.Add(m);
            var text = made.Count == 1 ? L.F("Tersimpan: {0}", Path.GetFileName(made[0])) : L.F("Tersimpan: {0} file di {1}", made.Count, folder);
            Msg(note == null ? text : text + "  " + note, note == null ? UI.Good : UI.Warn);
            IslandWindow.Instance?.Alert(text, 6, null, false);
            if (made.Count > 1) { try { Process.Start("explorer.exe", $"/select,\"{made[0]}\""); } catch (Exception ex) { App.Log(ex); } }
        }
        catch (Exception ex)
        {
            App.Log(ex);
            foreach (var m in made) { try { File.Delete(m); } catch { } }
            Msg(ex is FormatException ? L.T(ex.Message) : ex.Message, UI.Bad);
        }
        finally
        {
            _busy = false;
            if (_closed) { foreach (var s in _sources) s.Dispose(); _sources.Clear(); }
        }
    }

    /// <summary>Writes the PDF; with a target size it is compressed afterwards, and when that cannot reach the target the plain file is kept and the reason returned.</summary>
    static string WritePdf(List<PdfPageRef> pages, string path, PdfSaveOptions opt, int zipKb)
    {
        if (zipKb == 0) { PdfSource.Write(pages, path, opt); return null; }
        var tmp = Path.Combine(Path.GetTempPath(), "zaxlet-studio-" + Guid.NewGuid().ToString("N") + ".pdf");
        string small = null;
        try
        {
            PdfSource.Write(pages, tmp, opt);
            try
            {
                small = FileCompress.PdfToTarget(tmp, zipKb * 1024L, CancellationToken.None);
                File.Move(small, path, true);
                small = null;
                return null;
            }
            catch (InvalidOperationException ex)
            {
                File.Move(tmp, path, true);
                return L.T("Tidak dikompres: ") + ex.Message;
            }
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
            if (small != null) { try { File.Delete(small); } catch { } }
        }
    }
}
