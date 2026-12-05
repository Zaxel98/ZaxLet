using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZaxLet;

/// <summary>Clipboard history: click a row to copy it again, pin icon to pin, cross to delete.</summary>
public sealed class ClipboardView : TabView
{
    public override string Key => "clip";
    public override string Glyph => "";
    public override string Label => "Clipboard";
    public override bool CenterV => false;

    readonly StackPanel _list = new();
    readonly TextBlock _hint = UI.T("", 11, UI.Faint);
    readonly TextBox _find;
    bool _dirty;

    public ClipboardView()
    {
        var root = UI.Rows(0, 0, -1);
        var head = UI.Cols(-1, 0);
        head.Children.Add(UI.T("Riwayat clipboard", 15, null, true));
        head.Children.Add(UI.Btn(UI.T("Hapus semua", 11.5, UI.Dim), ClipboardHistory.Clear, UI.Card, 9, new Thickness(9, 3, 9, 3)).At(0, 1));
        root.Children.Add(head);
        _find = new TextBox { FontSize = 12.5, Padding = new Thickness(8, 3, 8, 3) };
        var ph = new TextBlock { Text = L.T("Cari di riwayat…"), FontSize = 12.5, Foreground = UI.Faint, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
        _find.TextChanged += (_, _) => { ph.Visibility = _find.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Render(); };
        var findBox = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        findBox.Children.Add(_find); findBox.Children.Add(ph);
        root.Children.Add(findBox.At(1));
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _list, Margin = new Thickness(0, 8, 0, 0) };
        root.Children.Add(UI.Fade(scroll).At(2));
        Children.Add(root);
    }

    public override void OnShow() { ClipboardHistory.Changed += OnChanged; Render(); }
    public override void OnHide() => ClipboardHistory.Changed -= OnChanged;

    void OnChanged() { if (_dirty) return; _dirty = true; Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _dirty = false; Render(); }); }

    void Render()
    {
        _list.Children.Clear();
        if (!Settings.Cur.ClipboardOn || ClipboardHistory.Items.Count == 0)
        {
            var e = UI.T(Settings.Cur.ClipboardOn ? "Belum ada yang disalin. Teks yang kamu salin muncul di sini (hanya di memori)." : "Riwayat clipboard dimatikan di Pengaturan > Alat.", 12, UI.Dim);
            e.TextWrapping = TextWrapping.Wrap; e.Margin = new Thickness(0, 14, 0, 0);
            _list.Children.Add(e);
            return;
        }
        string q = _find.Text.Trim();
        foreach (var it in ClipboardHistory.Items.ToArray())
        {
            if (q.Length > 0)
            {
                string hay = it.IsImage ? L.F("Gambar {0}x{1}", it.Width, it.Height) : it.Text;
                if (hay.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
            }
            var item = it;
            var row = UI.Cols(-1, 0, 0);
            row.Margin = new Thickness(0, 0, 0, 4);
            Border cell;
            if (item.IsImage)
            {
                var img = new Image { Source = item.Thumb, MaxWidth = ClipboardHistory.ThumbWidth, MaxHeight = 72, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
                var info = UI.T($"{item.Width}×{item.Height}", 11.5, UI.Dim);
                info.Margin = new Thickness(10, 0, 0, 0);
                var body = UI.Cols(0, -1);
                body.Children.Add(img);
                body.Children.Add(info.At(0, 1));
                cell = new Border { Background = UI.Card, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 6, 10, 6), Cursor = System.Windows.Input.Cursors.Hand, Child = body };
                cell.ToolTip = L.F("Gambar {0}×{1}\nKlik: salin", item.Width, item.Height);
                cell.MouseLeftButtonUp += (_, _) => { UsageHook.Hit("clipboard:copy"); ClipboardHistory.CopyBack(item); info.Text = L.T("Disalin ✓"); };
            }
            else
            {
                var text = UI.T(ClipboardHistory.OneLine(item.Text), 12.5, UI.Fg);
                cell = new Border { Background = UI.Card, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6, 10, 6), Cursor = System.Windows.Input.Cursors.Hand, Child = text };
                if (!item.IsSecret) cell.ContextMenu = BuildTextMenu(item);
                cell.ToolTip = (item.Text.Length > 400 ? item.Text[..400] + "…" : item.Text) + L.T("\nKlik: salin · seret: ke aplikasi lain");
                cell.MouseLeftButtonUp += (_, _) => { UsageHook.Hit("clipboard:copy"); ClipboardHistory.CopyBack(item); text.Text = L.T("Disalin ✓"); };
                Point? down = null;   // drag to another app: same pattern as ShelfView
                cell.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(cell);
                cell.MouseMove += (_, e) =>
                {
                    if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || down == null) return;
                    var d = e.GetPosition(cell) - down.Value;
                    if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
                    down = null;
                    IslandWindow.Instance?.KeepOpen(true);
                    try { DragDrop.DoDragDrop(cell, new DataObject(DataFormats.UnicodeText, item.Text), DragDropEffects.Copy); }
                    finally { IslandWindow.Instance?.KeepOpen(false); }
                };
            }
            ToolTipService.SetPlacement(cell, PlacementMode.Bottom);   // tooltip below row: default (bottom-right of cursor) covers the pin and delete buttons
            row.Children.Add(cell);
            var pin = UI.IconBtn("", () => ClipboardHistory.TogglePin(item), 11, null);
            ((TextBlock)pin.Child).Foreground = item.Pinned ? UI.Accent : UI.Faint;
            row.Children.Add(pin.At(0, 1));
            row.Children.Add(UI.IconBtn("", () => ClipboardHistory.Remove(item), 11).At(0, 2));
            _list.Children.Add(row);
        }
    }

    static ContextMenu BuildTextMenu(ClipboardHistory.Item item)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => IslandWindow.Instance?.KeepOpen(true);
        menu.Closed += (_, _) => IslandWindow.Instance?.KeepOpen(false);

        void AddAction(string header, Func<string> transform)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) =>
            {
                var result = transform();
                UsageHook.Hit("clipboard:transform");
                if (ClipboardHistory.CopyTransformed(item, result))
                    IslandWindow.Instance?.Alert(L.T("Disalin ✓"), 2);
                else
                    IslandWindow.Instance?.Alert(L.T("Gagal menyalin, coba lagi"), 3);
            };
            menu.Items.Add(mi);
        }

        AddAction("HURUF BESAR", () => TextTransforms.ToUpper(item.Text));
        AddAction("huruf kecil", () => TextTransforms.ToLower(item.Text));
        AddAction("Judul Kata", () => TextTransforms.ToTitleCase(item.Text));
        menu.Items.Add(new Separator());
        AddAction("Rapikan spasi", () => TextTransforms.CleanSpaces(item.Text));
        AddAction("Satu baris", () => TextTransforms.SingleLine(item.Text));
        menu.Items.Add(new Separator());
        AddAction("Decode URL", () => TextTransforms.DecodeUrl(item.Text));
        if (TextTransforms.TryDecodeBase64(item.Text, out var b64))
            AddAction("Decode Base64", () => b64);
        menu.Items.Add(new Separator());
        AddAction("Salin sebagai teks polos", () => item.Text);
        return menu;
    }
}
