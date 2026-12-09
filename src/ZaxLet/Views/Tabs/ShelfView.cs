using System;
using Path = System.IO.Path;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SD = System.Drawing;

namespace ZaxLet;

public sealed class ShelfView : TabView
{
    public override string Key => "shelf";
    public override string Glyph => "";
    public override string Label => "Shelf";
    public override bool CenterV => false;
    public override double H => 188;

    readonly TextBlock _fileSeg = UI.T("File", 12, null, true), _clipSeg = UI.T("Clipboard", 12, null, true);
    readonly Border _fileBtn, _clipBtn;
    readonly ClipboardView _clip = new();
    readonly Border _chip;
    readonly TextBlock _chipText = UI.T("Sambung HP", 12), _camText = UI.T("Kamera", 12), _flipText = UI.T("", 12);
    readonly Border _camChip, _flipChip, _textChip;
    readonly Grid _body = new();
    bool _phone = ShareServer.I.On;
    readonly System.Collections.Generic.HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    public int RenderCount { get; private set; }

    public void ShowFiles()
    {
        if (!Settings.Cur.ShelfClip) return;
        Settings.Cur.ShelfClip = false;
        Section();
    }

    public ShelfView()
    {
        var root = UI.Rows(0, -1);
        var head = UI.Cols(0, -1, 0, 0, 0, 0);
        head.Margin = new Thickness(0, 0, 0, 8);
        _fileBtn = UI.Btn(_fileSeg, () => Pick(false), Brushes.Transparent, 8, new Thickness(12, 3, 12, 3));
        _clipBtn = UI.Btn(_clipSeg, () => Pick(true), Brushes.Transparent, 8, new Thickness(12, 3, 12, 3));
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        seg.Children.Add(_fileBtn);
        seg.Children.Add(_clipBtn);
        head.Children.Add(new Border { Background = UI.Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(2), Child = seg });
        // File section: [camera · flip] [phone]; Clipboard section: [text to phone]. 12px gap between groups, 6px within a group
        _camChip = UI.Btn(_camText, ToggleCam, UI.CardOn, 8, new Thickness(10, 4, 10, 4));
        _camChip.Margin = new Thickness(0, 0, 6, 0);
        _textChip = UI.Btn(UI.T("Teks ke HP", 12), SendText, UI.CardOn, 8, new Thickness(10, 4, 10, 4));
        _textChip.ToolTip = L.T("Kirim teks yang ada di clipboard PC ke clipboard HP");
        head.Children.Add(_textChip.At(0, 2));
        head.Children.Add(_camChip.At(0, 3));
        _flipChip = UI.Btn(_flipText, FlipCam, UI.CardOn, 8, new Thickness(10, 4, 10, 4));
        _flipChip.Margin = new Thickness(0, 0, 12, 0);
        head.Children.Add(_flipChip.At(0, 4));
        _chip = UI.Btn(_chipText, TogglePhone, UI.CardOn, 8, new Thickness(10, 4, 10, 4));
        head.Children.Add(_chip.At(0, 5));
        root.Children.Add(head);
        _body.AllowDrop = true;
        _body.Background = Brushes.Transparent;
        _body.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        _body.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped)
            {
                string firstDir = null;
                foreach (var p in dropped)
                {
                    if (Directory.Exists(p)) firstDir ??= p;
                    else Shelf.Add(p);
                }
                if (firstDir != null) DupWindow.Show(firstDir);
                e.Handled = true;
            }
        };
        root.Children.Add(_body.At(1));
        root.Children.Add(_clip.At(1));
        Children.Add(root);
    }

    readonly System.Windows.Threading.DispatcherTimer _camT = new() { Interval = TimeSpan.FromSeconds(1) };
    public override void OnShow() { Shelf.Changed += Render; _camT.Tick -= CamTick; _camT.Tick += CamTick; _camT.Start(); Section(); }
    public override void OnHide() { Shelf.Changed -= Render; _camT.Stop(); _clip.OnHide(); }

    void Pick(bool clip)
    {
        if (Settings.Cur.ShelfClip == clip) return;
        Settings.Cur.ShelfClip = clip;
        UsageHook.Hit(clip ? "shelf:clipboard" : "shelf:file");
        Section();
    }

    // clipboard history is only watched while its section is on screen
    void Section()
    {
        _clip.OnHide();
        if (Settings.Cur.ShelfClip) _clip.OnShow();
        Render();
    }
    void CamTick(object s, EventArgs e) => RefreshCam();

    // phone camera: toggle on/off and switch front/back directly from the tab
    void ToggleCam()
    {
        if (PhoneCam.Active) ShareServer.I.Command("cam off"); else CameraWindow.CamOn();
        Render();
    }

    void FlipCam()
    {
        Settings.Cur.CamFront = !Settings.Cur.CamFront;
        Settings.Save();
        if (PhoneCam.Active) CameraWindow.CamOn();   // camera is currently on: switch camera without stopping the service
        Render();
    }

    void RefreshCam()
    {
        bool clip = Settings.Cur.ShelfClip;
        _textChip.Visibility = _phone && clip ? Visibility.Visible : Visibility.Collapsed;
        _camChip.Visibility = _flipChip.Visibility = _phone && !clip ? Visibility.Visible : Visibility.Collapsed;
        _chip.Visibility = clip ? Visibility.Collapsed : Visibility.Visible;
        _camText.Text = L.T(PhoneCam.Active ? "Matikan kamera" : "Nyalakan kamera");
        _flipText.Text = L.T(Settings.Cur.CamFront ? "Depan" : "Belakang") + " ⇄";
        _camChip.Background = PhoneCam.Active ? UI.AccentBg : UI.CardOn;
    }

    void SendText()
    {
        int n = PhoneText.SendClipboard();
        IslandWindow.Instance?.Alert(L.T(n < 0 ? "Clipboard tidak berisi teks (atau terlalu besar)" : n == 0 ? "HP tidak tersambung" : "Teks terkirim ke HP"), 3, null, false);
    }

    void TogglePhone()
    {
        if (!ShareServer.I.On) VirtualCam.EnsureFirewall(() => { ShareServer.I.Start(); PhoneGuide.Show(false); Render(); });   // firewall permission first (single UAC), then phone connection guide shows automatically the first time
        else { ShareServer.I.Stop(); Render(); }
    }

    void Render()
    {
        _phone = ShareServer.I.On;
        RenderCount++;
        var items = Shelf.Snapshot();
        _selected.IntersectWith(items);
        bool clip = Settings.Cur.ShelfClip;
        _fileSeg.Text = items.Count == 0 ? "File" : $"File · {items.Count}";
        _fileSeg.Foreground = clip ? UI.Dim : UI.Fg;
        _clipSeg.Foreground = clip ? UI.Fg : UI.Dim;
        _fileBtn.Background = clip ? Brushes.Transparent : UI.AccentBg;
        _clipBtn.Background = clip ? UI.AccentBg : Brushes.Transparent;
        _body.Visibility = clip ? Visibility.Collapsed : Visibility.Visible;
        _clip.Visibility = clip ? Visibility.Visible : Visibility.Collapsed;
        _chipText.Text = L.T(_phone ? "Putuskan HP" : "Sambung HP");
        _chip.Background = _phone ? UI.AccentBg : UI.CardOn;
        RefreshCam();
        _body.Children.Clear();
        _body.ColumnDefinitions.Clear();
        _body.Children.Add(new Rectangle { Stroke = UI.Faint, StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 4, 3 }, RadiusX = 12, RadiusY = 12 });

        var files = new StackPanel { Margin = new Thickness(10), VerticalAlignment = VerticalAlignment.Top };   // one file per full-width row: name stays readable, scrolls when many
        if (items.Count == 0 && !_phone)
        {
            var hint = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            hint.Children.Add(UI.Icon("", 20, UI.Dim));
            var t = UI.T("Seret file ke sini untuk disimpan sementara", 12.5, UI.Dim);
            t.Margin = new Thickness(0, 6, 0, 0);
            hint.Children.Add(t);
            _body.Children.Add(hint);
            return;
        }
        foreach (var p in items) files.Children.Add(Chip(p));

        if (!_phone)
        {
            _body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = files });
            return;
        }
        // phone mode: files on the left, QR on the right
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = files };
        _body.Children.Add(sv);
        // web page QR removed: phone connects via the app (download + pairing), so status and guide are enough here
        var qr = new StackPanel { Margin = new Thickness(10), VerticalAlignment = VerticalAlignment.Center, Width = 150 };
        var (ok, state) = PhoneGuide.State();
        qr.Children.Add(GuideWindow.Status(ok, state));
        var guide = UI.Btn(UI.T("Panduan sambung HP", 11.5, UI.Fg, true), () => PhoneGuide.Show(true), UI.AccentBg, 10, new Thickness(10, 5, 10, 5));
        guide.Margin = new Thickness(0, 8, 0, 0); guide.HorizontalAlignment = HorizontalAlignment.Left;
        qr.Children.Add(guide);
        Grid.SetColumn(qr, 1);
        _body.Children.Add(qr);
    }

    UIElement Chip(string path)
    {
        bool isSel = _selected.Contains(path);
        var chk = UI.Btn(UI.Icon(isSel ? "\uE73E" : "\uE739", 13, isSel ? UI.Accent : UI.Dim), () =>
        {
            if (!_selected.Add(path)) _selected.Remove(path);
            Render();
        }, isSel ? UI.AccentBg : UI.Card, 8, new Thickness(6, 5, 6, 5));
        chk.Margin = new Thickness(0, 0, 5, 0);
        chk.VerticalAlignment = VerticalAlignment.Stretch;
        chk.ToolTip = L.T("Pilih untuk diseret bersama");

        var sp = UI.Cols(0, -1);   // icon + name filling remaining slot width (so name wraps instead of growing unbounded)
        sp.Children.Add(new Image { Source = IconOf(path), Width = 20, Height = 20, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Top });
        var name = UI.T(Path.GetFileName(path), 12);
        name.TextWrapping = TextWrapping.Wrap;   // long names wrap to the next line instead of truncating
        name.TextTrimming = TextTrimming.None;
        sp.Children.Add(name.At(0, 1));
        var b = UI.Btn(sp, () => Open(path), isSel ? UI.CardOn : UI.Card, 10, new Thickness(8, 5, 8, 5));
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.ToolTip = path + L.T("\nKlik: buka · seret: keluarkan · klik kanan: hapus");
        b.MouseRightButtonUp += (_, e) => { e.Handled = true; _selected.Remove(path); Shelf.Remove(path); };
        Point? down = null;
        b.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(b);
        b.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || down == null) return;
            var d = e.GetPosition(b) - down.Value;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            down = null;
            var (valid, missing) = ShelfDrag.BuildDropList(_selected, path, p => File.Exists(p) || Directory.Exists(p));
            if (missing.Count > 0)
            {
                foreach (var m in missing) _selected.Remove(m);
                IslandWindow.Instance?.Alert(L.F("{0} file tidak ditemukan di disk dan dilewati", missing.Count), 5, null, false);
                if (valid.Count == 0) { Render(); return; }
            }
            IslandWindow.Instance?.KeepOpen(true);
            try { DragDrop.DoDragDrop(b, new DataObject(DataFormats.FileDrop, valid.ToArray()), DragDropEffects.Copy); }
            finally { IslandWindow.Instance?.KeepOpen(false); }
            if (missing.Count > 0) Render();
        };

        UIElement action = null;
        if (Directory.Exists(path))
        {
            var dupBtn = UI.Btn(UI.T("Cari duplikat", 11, UI.Dim), () => DupWindow.Show(path), UI.CardOn, 8, new Thickness(8, 5, 8, 5));
            dupBtn.Margin = new Thickness(5, 0, 0, 0);
            dupBtn.VerticalAlignment = VerticalAlignment.Stretch;
            dupBtn.ToolTip = L.T("Cari file duplikat di folder ini");
            action = dupBtn;
        }
        else if (FileCompress.IsSupported(path))
        {
            var cmp = UI.Btn(UI.T("Kompres...", 11, UI.Dim), () => CompressPopup.Show(path), UI.CardOn, 8, new Thickness(8, 5, 8, 5));
            cmp.Margin = new Thickness(5, 0, 0, 0);
            cmp.VerticalAlignment = VerticalAlignment.Stretch;
            cmp.ToolTip = L.T("Kompres gambar atau PDF ke ukuran target");
            action = cmp;
        }

        var row = action != null ? UI.Cols(0, -1, 0) : UI.Cols(0, -1);
        row.Margin = new Thickness(0, 0, 0, 5);
        row.Children.Add(chk.At(0, 0));
        row.Children.Add(b.At(0, 1));
        if (action != null) row.Children.Add(action.At(0, 2));
        return row;
    }

    static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log(ex); }
    }

    static ImageSource IconOf(string path)
    {
        try
        {
            using var ic = SD.Icon.ExtractAssociatedIcon(path);
            if (ic == null) return null;
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
    }

    public static ImageSource Qr(string text)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = new QRCoder.BitmapByteQRCode(data).GetGraphic(6); // BMP: exact colors (PNG renders gray in WPF)
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.StreamSource = new MemoryStream(png);
        bi.EndInit();
        bi.Freeze();
        return bi;
    }
}
