using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Art = ZaxLet.ToolboxArt;

namespace ZaxLet;

/// <summary>
/// The page of one tool. Text tools: input box and result box side by side, answering while you type.
/// File tools: one large drop zone, options, then a button named after the tool.
/// </summary>
public sealed partial class ToolboxWindow
{
    static readonly string[] LiveImage = { "img-crop", "img-rotate", "img-watermark", "img-combine" };
    static readonly string[] Random = { "uuid", "password", "lorem" };
    const int LiveLimit = 200_000;   // longer text only runs on the button

    void OpenTool(ToolDef tool, string mode = null)
    {
        _tool = tool;
        _lastCat = tool.Cat;
        _preview++;
        BuildSide(tool.Cat, false);
        _files.Clear();
        _refreshFiles = null;
        _changed = null;
        if (tool.Studio) StudioPage(tool, mode);
        else if (tool.Filter != null) FilePage(tool);
        else TextPage(tool);
    }

    /// <summary>Studio page inside the Tools window, under the same header and back button as every tool.</summary>
    void StudioPage(ToolDef tool, string mode = null)
    {
        Used(tool);
        if (tool.Id == "pdf-studio")
            _studio = _studioFiles != null ? PdfStudioView.Preview(_studioFiles, true) : new PdfStudioView();
        else
            _studio = new ToolStudioView(tool, ToolCatalog.StudioModes[tool.Id], mode);
        if (mode != null) _studio.SelectMode(mode);
        var head = Header(tool);
        DockPanel.SetDock(head, Dock.Top);
        var dock = new DockPanel { LastChildFill = true };
        dock.Children.Add(head);
        dock.Children.Add(_studio.Element);
        _main.Content = dock;
    }

    // ---------- shared pieces ----------

    Border Header(ToolDef tool)
    {
        var head = UI.Cols(0, 0, -1, 0);
        var back = UI.IconBtn("\uE72B", () => ShowPage(_lastCat), 14);
        back.ToolTip = L.T("Kembali");
        back.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(back);
        var badge = Art.Badge(tool.Cat, Art.Glyph(tool), 42);
        badge.Margin = new Thickness(6, 0, 12, 0);
        head.Children.Add(badge.At(0, 1));
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(UI.T(tool.Name, 20, null, true));
        var hint = UI.T(tool.Hint, 12.5, UI.Fg);
        hint.TextWrapping = TextWrapping.Wrap;
        titles.Children.Add(hint);
        head.Children.Add(titles.At(0, 2));
        var star = Star(tool, 18);
        star.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(star.At(0, 3));
        return new Border { Background = Art.Tint(tool.Cat, 0x33), CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 10, 14, 10), Child = head, Margin = new Thickness(0, 0, 0, 12) };
    }

    static TextBox Box(bool multiline = false) => new()
    {
        Background = UI.WinCard,
        FontSize = 13,
        AcceptsReturn = multiline, AcceptsTab = false,
        TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
        // The app style pads twice, so a single line needs no vertical padding or it gets clipped.
        Padding = new Thickness(8, multiline ? 5 : 0, 8, multiline ? 5 : 0),
        VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
        VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center
    };

    static TextBox TextArea(string name, double height)
    {
        var box = Box(true);
        box.Height = height;
        box.Margin = new Thickness(0, 4, 0, 10);
        System.Windows.Automation.AutomationProperties.SetName(box, L.T(name));
        return box;
    }

    /// <summary>A titled card: header with small actions, body below.</summary>
    static (Border Card, Grid Body, StackPanel Actions) Pane(string title)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var head = UI.Cols(-1, 0);
        var name = UI.T(title, 12.5, UI.Fg, true);
        name.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(name);
        head.Children.Add(actions.At(0, 1));
        var top = new Border { Child = head, MinHeight = 38, Padding = new Thickness(14, 4, 6, 4), BorderBrush = UI.WinSep, BorderThickness = new Thickness(0, 0, 0, 1) };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        var body = new Grid();
        dock.Children.Add(body);
        return (new Border { Background = UI.WinCard, BorderBrush = UI.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = dock }, body, actions);
    }

    static TextBox PaneBox(string name)
    {
        var box = Box(true);
        box.Background = Brushes.Transparent;
        box.Padding = new Thickness(0);
        box.Margin = new Thickness(12, 10, 4, 8);
        System.Windows.Automation.AutomationProperties.SetName(box, L.T(name));
        return box;
    }

    static TextBlock Ghost(string text) => new()
    {
        Text = text, FontSize = 13, Foreground = UI.Faint, TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(14, 10, 14, 8), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top
    };

    static Border Small(string text, Action click)
    {
        var b = UI.Btn(UI.T(text, 12), click, Brushes.Transparent, 7, new Thickness(9, 3, 9, 3));
        System.Windows.Automation.AutomationProperties.SetName(b, L.T(text));
        return b;
    }

    static Border Primary(ToolDef tool, TextBlock label, Action click)
    {
        var b = UI.Btn(label, click, Art.Tint(tool.Cat), 8, new Thickness(22, 8, 22, 8));
        b.HorizontalAlignment = HorizontalAlignment.Left;
        return b;
    }

    // ---------- text tools and generators ----------

    void TextPage(ToolDef tool)
    {
        var sample = ToolExamples.All.GetValueOrDefault(tool.Id);
        bool live = tool.Id != "qr";                          // QR writes a file: only on its button
        bool runsEmpty = !tool.Text || tool.Id == "timestamp"; // generators, and "now" for an empty timestamp
        var values = new string[tool.Opts.Length];
        var set = new Action<string>[tool.Opts.Length];

        var output = PaneBox("Hasil");
        output.IsReadOnly = true;
        output.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        var note = Ghost("");
        var extra = new StackPanel { Margin = new Thickness(14, 10, 14, 8) };   // saved file (QR)
        var outPane = Pane("Hasil");
        outPane.Body.Children.Add(output);
        outPane.Body.Children.Add(note);
        outPane.Body.Children.Add(new ScrollViewer { Content = extra, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var extraHost = (ScrollViewer)outPane.Body.Children[2];
        var copyText = UI.T("Salin", 12);
        var copy = UI.Btn(copyText, () =>
        {
            try { Clipboard.SetText(output.Text); copyText.Text = L.T("Disalin ✓"); }
            catch (Exception ex) { App.Log(ex); copyText.Text = L.T("Gagal menyalin, coba lagi"); }
        }, Brushes.Transparent, 7, new Thickness(9, 3, 9, 3));
        outPane.Actions.Children.Add(copy);

        void Display(string text, string message, Brush color)
        {
            output.Text = text;
            note.Text = message ?? "";
            note.Foreground = color ?? UI.Faint;
            extra.Children.Clear();
            extraHost.Visibility = Visibility.Collapsed;
            copy.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            copyText.Text = L.T("Salin");
        }
        void Idle() => Display("", L.T(!live ? "Hasil muncul di sini." : "Hasil muncul di sini saat kamu mengetik."), null);

        TextBox input = null, second = null;
        (Border Card, Grid Body, StackPanel Actions) InputPane(string title, string example, out TextBox box)
        {
            var pane = Pane(title);
            var b = PaneBox(title);
            var ghost = Ghost(L.T("Tempel atau ketik di sini.") + (example == null ? "" : "\n\n" + L.T("Contoh:") + "\n" + L.T(example)));
            b.TextChanged += (_, _) => { ghost.Visibility = b.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _changed?.Invoke(); };
            pane.Body.Children.Add(b);
            pane.Body.Children.Add(ghost);
            pane.Actions.Children.Add(Small("Tempel", () =>
            {
                try { if (Clipboard.ContainsText()) b.Text = Clipboard.GetText(); }
                catch (Exception ex) { App.Log(ex); }   // clipboard held by another app: nothing to paste yet
            }));
            pane.Actions.Children.Add(Small("Hapus", () => { b.Clear(); b.Focus(); }));
            box = b;
            return pane;
        }

        ToolInput Args() => new(input?.Text ?? "", second?.Text ?? "", Array.Empty<string>(), (string[])values.Clone());
        bool counted = false;
        var runText = UI.T(live ? "Jalankan" : tool.Name, 13, Art.Ink, true);
        Border run = null;

        async Task Run(bool pressed)
        {
            var args = Args();
            int mine = ++_preview;
            if (pressed)
            {
                if (_running) { Display("", L.T("Masih memproses tool lain, tunggu sebentar"), UI.Warn); return; }
                _running = true;
                run.Opacity = .5;
            }
            try
            {
                var r = await Task.Run(() => tool.Run(args));
                if (mine != _preview) return;
                if (r.Path != null)
                {
                    Display("", null, null);
                    extraHost.Visibility = Visibility.Visible;
                    ShowResult(extra, r);
                }
                else Display(r.Text ?? "", null, null);
                if (pressed || !counted) Used(tool);
                counted = true;
            }
            catch (FormatException ex) { if (mine == _preview) Display("", L.T(ex.Message), UI.Warn); }
            catch (Exception ex) { App.Log(ex); if (mine == _preview) Display("", L.T("Gagal: ") + ex.Message, UI.Bad); }
            finally
            {
                if (pressed) { _running = false; run.Opacity = 1; }
            }
        }

        run = Primary(tool, runText, () => _ = Run(true));
        run.Margin = new Thickness(0, 0, 0, 12);
        run.Visibility = live ? Visibility.Collapsed : Visibility.Visible;

        var top = new StackPanel();
        top.Children.Add(Header(tool));
        if (tool.Opts.Length > 0) top.Children.Add(Options(tool, values, () => _changed?.Invoke(), set));
        top.Children.Add(run);

        var panes = new Grid();
        if (!tool.Text) panes.Children.Add(outPane.Card);
        else
        {
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var first = InputPane("Teks", sample?.Input, out input);
            panes.Children.Add(first.Card);
            if (sample?.Input != null)
                first.Actions.Children.Insert(0, Small("Contoh", () =>
                {
                    input.Text = L.T(sample.Input);
                    if (second != null && sample.Second != null) second.Text = L.T(sample.Second);
                    for (int i = 0; i < set.Length; i++)
                        if (sample.Opts != null && i < sample.Opts.Length && sample.Opts[i] != null)
                            set[i](tool.Opts[i].Value.Contains('|') ? sample.Opts[i] : L.T(sample.Opts[i]));
                }));
            if (tool.Second == null) panes.Children.Add(outPane.Card.At(0, 2));
            else
            {
                // two inputs side by side, the result across the bottom
                panes.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                panes.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
                panes.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                panes.Children.Add(InputPane(tool.Second, sample?.Second, out second).Card.At(0, 2));
                outPane.Card.At(2, 0);
                Grid.SetColumnSpan(outPane.Card, 3);
                panes.Children.Add(outPane.Card);
            }
        }
        if (Random.Contains(tool.Id)) outPane.Actions.Children.Insert(0, Small("Buat baru", () => _ = Run(false)));

        var page = new DockPanel { Margin = new Thickness(0, 0, 8, 8) };
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);
        page.Children.Add(panes);
        _main.Content = page;
        Idle();

        if (live)
        {
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            wait.Tick += (_, _) =>
            {
                wait.Stop();
                if (_tool != tool) return;
                var args = Args();
                bool tooLong = args.Text.Length + args.Second.Length > LiveLimit;
                run.Visibility = tooLong ? Visibility.Visible : Visibility.Collapsed;
                if (tooLong) { _preview++; Display("", L.T("Teks sangat panjang: klik Jalankan."), null); }
                else if (!runsEmpty && args.Text.Length == 0) { _preview++; Idle(); }
                else _ = Run(false);
            };
            _changed = () => { wait.Stop(); wait.Start(); };
        }
        if (tool.Id == "date") set[0](DateTime.Today.Year + "-01-01");   // a calculator that already shows an answer explains itself
        if (live && runsEmpty) _changed();
        input?.Focus();
    }

    // ---------- file tools ----------

    void FilePage(ToolDef tool)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 8) };
        panel.Children.Add(Header(tool));
        if (tool.Cat == "Media" && CaptureService.FindFfmpeg() == null)
        {
            // say it before the user picks a file, not after pressing the button
            var need = UI.T("Butuh ffmpeg: pasang di Pengaturan, bagian Add-on", 12.5, UI.Warn);
            need.TextWrapping = TextWrapping.Wrap;
            need.Margin = new Thickness(0, 0, 0, 10);
            panel.Children.Add(need);
        }

        var values = new string[tool.Opts.Length];
        var result = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var preview = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        ToolInput Args() => new("", "", _files.ToArray(), (string[])values.Clone());
        bool counted = false;

        var runText = UI.T(tool.Name, 13, Art.Ink, true);
        Border run = null;
        run = Primary(tool, runText, async () =>
        {
            if (_running) { Message(result, L.T("Masih memproses tool lain, tunggu sebentar"), UI.Warn); return; }
            var args = Args();
            if (args.Files.Length == 0) { Message(result, L.T("Pilih file dulu"), UI.Warn); return; }
            _running = true;
            run.Opacity = .5;
            runText.Text = L.T("Memproses…");
            Used(tool);
            counted = true;
            try { ShowResult(result, await Task.Run(() => tool.Run(args))); }
            catch (FormatException ex) { Message(result, L.T(ex.Message), UI.Warn); }
            catch (Exception ex) { App.Log(ex); Message(result, L.T("Gagal: ") + ex.Message, UI.Bad); }
            finally
            {
                _running = false;
                run.Opacity = 1;
                runText.Text = L.T(tool.Name);
            }
        });
        run.Margin = new Thickness(0, 4, 0, 0);

        panel.Children.Add(FileArea(tool, any => run.Opacity = any ? 1 : .5));
        if (tool.Opts.Length > 0) panel.Children.Add(Options(tool, values, () => _changed?.Invoke(), new Action<string>[tool.Opts.Length]));
        panel.Children.Add(preview);
        panel.Children.Add(run);
        panel.Children.Add(result);
        _main.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        if (!LiveImage.Contains(tool.Id)) return;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        wait.Tick += async (_, _) =>
        {
            wait.Stop();
            if (_tool != tool) return;
            int mine = ++_preview;
            var args = Args();
            if (args.Files.Length == 0) { preview.Children.Clear(); return; }
            try
            {
                var picture = await Task.Run(() => RenderPreview(tool, args));
                if (mine != _preview) return;
                preview.Children.Clear();
                preview.Children.Add(UI.T("Pratinjau hasil", 12, UI.Dim));
                preview.Children.Add(picture == null ? UI.T("Terlalu besar untuk pratinjau", 12, UI.Dim) : Picture(picture, 260));
                if (!counted) Used(tool);
                counted = true;
            }
            catch (FormatException ex) { if (mine == _preview) Message(preview, L.T(ex.Message), UI.Warn); }
            catch (Exception ex) { App.Log(ex); if (mine == _preview) Message(preview, L.T("Gagal: ") + ex.Message, UI.Bad); }
        };
        _changed = () => { wait.Stop(); wait.Start(); };
    }

    static string DropTitle(ToolDef tool) => tool.Folders ? "Seret file atau folder ke sini" : tool.Filter.Split('|')[0] switch
    {
        "Gambar" => "Seret gambar ke sini",
        "PDF" => "Seret PDF ke sini",
        "Video" => "Seret video ke sini",
        "Audio" => "Seret audio ke sini",
        "ZIP" => "Seret file ZIP ke sini",
        _ => "Seret file ke sini"
    };

    static string Accepts(ToolDef tool)
    {
        var patterns = tool.Filter.Split('|')[1];
        var kinds = patterns == "*.*" ? L.T("Semua jenis file") : string.Join(", ", patterns.Split(';').Select(p => Path.GetExtension(p).TrimStart('.').ToUpperInvariant()));
        return kinds + " · " + L.T(tool.Many ? "bisa beberapa sekaligus" : "satu file");
    }

    UIElement FileArea(ToolDef tool, Action<bool> filled)
    {
        void Pick()
        {
            var parts = tool.Filter.Split('|');
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T(parts[0]) + "|" + parts[1], Multiselect = tool.Many };
            if (dlg.ShowDialog(IsVisible ? this : null) == true) AddFiles(dlg.FileNames);
        }
        void PickFolder()
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog();
            if (dlg.ShowDialog() == true) AddFiles(new[] { dlg.FolderName });
        }
        StackPanel Buttons(string main, bool primary)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(primary ? Primary(tool, UI.T(main, 13, Art.Ink, true), Pick) : UI.Btn(UI.T(main, 12.5), Pick));
            if (tool.Folders)
            {
                var folder = UI.Btn(UI.T("Pilih folder…", 12.5), PickFolder);
                folder.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(folder);
            }
            return row;
        }

        var area = new ContentControl { Focusable = false };
        _refreshFiles = () =>
        {
            filled(_files.Count > 0);
            if (_files.Count == 0)
            {
                // nothing chosen yet: say what to drop, which formats, and where to click
                var empty = new StackPanel { Margin = new Thickness(0, 18, 0, 18) };
                var badge = Art.Badge(tool.Cat, Art.Glyph(tool), 52);
                badge.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(badge);
                var title = UI.T(DropTitle(tool), 19, null, true);
                title.HorizontalAlignment = HorizontalAlignment.Center;
                title.Margin = new Thickness(0, 12, 0, 4);
                empty.Children.Add(title);
                var kinds = UI.T("", 12, UI.Dim);
                kinds.Text = Accepts(tool);
                kinds.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(kinds);
                var buttons = Buttons(tool.Many ? "Pilih file…" : "Pilih satu file…", true);
                buttons.HorizontalAlignment = HorizontalAlignment.Center;
                buttons.Margin = new Thickness(0, 14, 0, 10);
                empty.Children.Add(buttons);
                var paste = UI.T("atau salin file lalu tekan Ctrl+V", 11.5, UI.Faint);
                paste.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(paste);
                area.Content = empty;
                return;
            }
            var chosen = new StackPanel();
            var bar = Buttons(tool.Many ? "Tambah file…" : "Ganti file…", false);
            var clear = UI.Btn(UI.T("Kosongkan", 12.5, UI.Dim), () => { _files.Clear(); _refreshFiles(); _changed?.Invoke(); }, Brushes.Transparent);
            clear.Margin = new Thickness(6, 0, 0, 0);
            bar.Children.Add(clear);
            chosen.Children.Add(bar);
            var list = new WrapPanel();
            foreach (var f in _files.Take(12)) list.Children.Add(Thumb(tool, f));
            if (_files.Count > 12)
            {
                var more = UI.T("", 12, UI.Dim);
                more.Text = L.F("dan {0} file lagi", _files.Count - 12);
                more.Margin = new Thickness(0, 10, 0, 0);
                list.Children.Add(more);
            }
            chosen.Children.Add(list);
            area.Content = chosen;
        };
        _refreshFiles();
        return new Border
        {
            Background = Art.Tint(tool.Cat, 0x14), BorderBrush = Art.Tint(tool.Cat, 0x66), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 12), Child = area
        };
    }
}
