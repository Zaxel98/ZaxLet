using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Art = ZaxLet.ToolboxArt;

namespace ZaxLet;

/// <summary>All tools in one window: colored categories on the left; home, category pages and one generic page per tool (see <see cref="ToolCatalog"/>).</summary>
public sealed partial class ToolboxWindow : Window
{
    static ToolboxWindow _cur;
    static string _lastCat;        // null = home

    readonly StackPanel _side = new();
    readonly ContentControl _main = new() { Focusable = false };
    readonly TextBox _search = Box();
    readonly List<string> _files = new();
    ToolDef _tool;                 // null = home or category page
    Action _refreshFiles, _changed;
    bool _running;
    int _preview;                  // bumps on every change: late previews are dropped
    IToolStudio _studio;           // set while a Studio page is open
    string[] _studioFiles;         // --ui-test: files the studio opens with

    public static void ShowIt() => ShowIt(null);

    public static void ShowIt(string toolId)
    {
        UsageHook.Hit("toolbox");
        if (_cur == null)
        {
            _cur = new ToolboxWindow();
            _cur.Closed += (_, _) => _cur = null;
        }
        _cur.Show();
        if (_cur.WindowState == WindowState.Minimized) _cur.WindowState = WindowState.Normal;
        _cur.Activate();
        if (!string.IsNullOrEmpty(toolId))
        {
            var (t, m) = ToolCatalog.Resolve(toolId);
            if (t != null) _cur.OpenTool(t, m);
        }
    }

    /// <summary>For <c>--ui-test</c>: build without showing, open home, a category or a tool, and hand off the content for PNG rendering.</summary>
    internal static FrameworkElement Preview(string category, string toolId = null, string[] studioFiles = null)
    {
        var w = new ToolboxWindow { _studioFiles = studioFiles };
        if (toolId != null)
        {
            var (t, m) = ToolCatalog.Resolve(toolId);
            if (t != null) w.OpenTool(t, m);
        }
        else w.ShowPage(category);
        var c = (FrameworkElement)w.Content;
        w.Content = null;
        return c;
    }

    ToolboxWindow()
    {
        Title = L.T("ZaxLet · Tools");
        Width = 1120; Height = Math.Min(760, SystemParameters.WorkArea.Height - 20); MinWidth = 900; MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = TabScenes.Get("toolbox");
        Foreground = UI.Fg;
        Icon = IslandWindow.Instance?.Icon;
        AllowDrop = true;

        var darkScroll = TaskManagerControls.MakeDarkScrollBarStyle();
        Resources[typeof(ScrollBar)] = darkScroll;

        var root = UI.Cols(220, 1, -1);
        root.Resources[typeof(ScrollBar)] = darkScroll;
        root.Background = TabScenes.Get("toolbox");   // Preview renders the content without the window
        var left = new DockPanel { Margin = new Thickness(12, 14, 10, 12) };
        _search.Height = 34;
        System.Windows.Automation.AutomationProperties.SetName(_search, L.T("Cari tool"));
        var hint = UI.T("Cari tool", 12, UI.Faint);
        hint.Margin = new Thickness(18, 0, 0, 0);
        hint.IsHitTestVisible = false;
        _search.TextChanged += (_, _) =>
        {
            hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowPage(_lastCat);
        };
        var searchRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        searchRow.Children.Add(_search);
        searchRow.Children.Add(hint);
        DockPanel.SetDock(searchRow, Dock.Top);
        left.Children.Add(searchRow);
        left.Children.Add(_side);
        root.Children.Add(left);
        root.Children.Add(new Border { Background = UI.WinSep }.At(0, 1));
        _main.Margin = new Thickness(22, 16, 14, 12);
        root.Children.Add(_main.At(0, 2));
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && TakesFiles && Keyboard.FocusedElement is not TextBox)
            {
                try
                {
                    if (Clipboard.ContainsFileDropList()) { Take(Clipboard.GetFileDropList().Cast<string>().ToArray()); e.Handled = true; }
                }
                catch (Exception ex) { App.Log(ex); }   // clipboard held by another app
                return;
            }
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_studio?.CloseTop() == true) return;
            if (_tool != null) ShowPage(_lastCat);
            else if (_dropPage || _lastCat != null) ShowPage(null);
            else Close();
        };
        DragOver += (_, e) => { e.Effects = TakesFiles && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (TakesFiles && e.Data.GetData(DataFormats.FileDrop) is string[] dropped) Take(dropped); e.Handled = true; };

        Closing += (_, e) =>
        {
            if (_studio != null && !_studio.CanLeave()) { e.Cancel = true; return; }
            _studio?.Release();
            _studio = null;
        };

        ShowPage(_lastCat);
    }

    /// <summary>File tools take files for themselves; home, category and "what to do" pages take anything.</summary>
    bool TakesFiles => _tool == null || _tool.Filter != null || _tool.Studio;

    void Take(string[] paths)
    {
        if (_tool == null) ShowDrop(paths);
        else if (_studio != null) _ = _studio.AddFiles(paths);
        else AddFiles(paths);
    }

    /// <summary>Leaves the PDF Studio page; false (with a warning in the studio) when there are unsaved changes and this is the first try.</summary>
    bool LeaveStudio()
    {
        if (_studio == null) return true;
        if (!_studio.CanLeave()) return false;
        _studio.Release();
        _studio = null;
        return true;
    }

    // ---------- sidebar and pages ----------

    void BuildSide(string selected, bool home)
    {
        _side.Children.Clear();
        void Row(UIElement icon, string label, string count, bool on, Brush onBg, Action click)
        {
            var g = UI.Cols(0, -1, 0);
            g.Children.Add(icon);
            var t = UI.T(label, 13, on ? Art.Ink : UI.Fg, on);
            t.Margin = new Thickness(10, 0, 0, 0);
            g.Children.Add(t.At(0, 1));
            if (count != null)
            {
                var n = UI.T("", 11.5, on ? Art.Ink : UI.Dim);
                n.Text = count;
                g.Children.Add(n.At(0, 2));
            }
            var b = UI.Btn(g, click, on ? onBg : Brushes.Transparent, 8, new Thickness(8, 6, 10, 6));
            b.Margin = new Thickness(0, 0, 0, 3);
            System.Windows.Automation.AutomationProperties.SetName(b, L.T(label));
            _side.Children.Add(b);
        }
        var house = new Border { Width = 24, Height = 24, Child = UI.Icon("\uE80F", 15, home ? Art.Ink : UI.Dim) };
        Row(house, "Beranda", null, home, Art.Paper, () => Go(null));
        _side.Children.Add(new Border { Height = 1, Background = UI.WinSep, Margin = new Thickness(4, 6, 4, 9) });
        foreach (var (name, glyph) in ToolCatalog.Categories)
        {
            bool on = name == selected;
            var badge = Art.Badge(name, glyph, 24);
            if (on) badge.Background = Brushes.Transparent;
            Row(badge, name, ToolCatalog.All.Count(t => t.Cat == name).ToString(), on, Art.Tint(name), () => Go(name));
        }
    }

    void Go(string category)
    {
        _lastCat = category;
        if (_search.Text.Length > 0) _search.Text = "";   // TextChanged shows the page
        else ShowPage(category);
    }

    void ShowPage(string category)
    {
        if (!LeaveStudio()) return;
        _lastCat = category;
        _tool = null;
        _changed = null;
        _preview++;
        _dropPage = false;
        var query = _search.Text.Trim();
        BuildSide(query.Length == 0 ? category : null, query.Length == 0 && category == null);

        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 8) };
        if (query.Length > 0)
        {
            bool Match(ToolDef t) => new[] { t.Name, L.T(t.Name), t.Hint, L.T(t.Hint), t.Id }.Any(s => s.Contains(query, StringComparison.OrdinalIgnoreCase));
            var found = ToolCatalog.All.Where(Match).ToList();
            var modeHits = ToolCatalog.StudioModes.Values.SelectMany(x => x).Where(Match).ToList();
            panel.Children.Add(Heading("Hasil pencarian"));
            if (found.Count == 0 && modeHits.Count == 0) panel.Children.Add(UI.T("Tidak ada tool yang cocok. Coba kata lain.", 12.5, UI.Dim));
            if (found.Count > 0) panel.Children.Add(Grid3(found));
            if (modeHits.Count > 0)
            {
                panel.Children.Add(Grid3(modeHits, m =>
                {
                    var (studio, mode) = ToolCatalog.Resolve(m.Id);
                    if (studio != null) OpenTool(studio, mode);
                }));
            }
        }
        else if (category == null) Home(panel);
        else Category(panel, category);
        _main.Content = UI.Fade(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
    }

    static TextBlock Heading(string text)
    {
        var t = UI.T(text, 19, null, true);
        t.Margin = new Thickness(0, 20, 0, 10);
        return t;
    }

    static Border Hero(Brush tint, string title, string about, string chip, string glyph)
    {
        var g = new Grid();
        var mark = UI.Icon(glyph, 140, Art.Paper);
        mark.Opacity = .09;
        mark.HorizontalAlignment = HorizontalAlignment.Right;
        mark.Margin = new Thickness(0, 0, 18, 0);
        g.Children.Add(mark);
        var text = new StackPanel { Margin = new Thickness(28, 22, 28, 22), VerticalAlignment = VerticalAlignment.Center };
        var h = UI.T("", 36, Art.Paper, true);
        h.Text = title;
        text.Children.Add(h);
        var a = UI.T(about, 14.5, UI.Fg);
        a.TextWrapping = TextWrapping.Wrap;
        a.Margin = new Thickness(0, 4, 0, 14);
        text.Children.Add(a);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var count = UI.T("", 12.5, Art.Ink, true);
        count.Text = chip;
        row.Children.Add(new Border { Background = Art.Paper, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 10, 4), Child = count });
        var local = UI.T("Semua jalan di PC ini", 12.5, UI.Fg);
        local.Margin = new Thickness(12, 0, 0, 0);
        local.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(local);
        text.Children.Add(row);
        g.Children.Add(text);
        return new Border { Background = tint, CornerRadius = new CornerRadius(14), Child = g, MinHeight = 160, ClipToBounds = true };
    }

    void Category(Panel panel, string category)
    {
        var glyph = ToolCatalog.Categories.First(c => c.Name == category).Glyph;
        var tools = ToolCatalog.All.Where(t => t.Cat == category).ToList();
        panel.Children.Add(Hero(Art.Tint(category, 0x4D), L.T(category), Art.Look[category].About, tools.Count == 1 ? L.T("1 tool") : L.F("{0} tool", tools.Count), glyph));

        panel.Children.Add(Heading("Unggulan"));
        var featured = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0) };
        foreach (var (id, kind) in Art.Featured[category])
        {
            var tool = tools.First(t => t.Id == id);
            var sp = new DockPanel();
            var picture = new Border { Height = 132, CornerRadius = new CornerRadius(11, 11, 0, 0), Background = Art.Tint(category, 0x26), Child = Art.Draw(kind, Art.Tint(category)), Padding = new Thickness(6) };
            DockPanel.SetDock(picture, Dock.Top);
            sp.Children.Add(picture);
            var open = UI.T("Buka →", 12.5, Art.Tint(category), true);
            open.HorizontalAlignment = HorizontalAlignment.Right;
            open.Margin = new Thickness(14, 6, 14, 12);
            DockPanel.SetDock(open, Dock.Bottom);
            sp.Children.Add(open);
            var body = new StackPanel { Margin = new Thickness(14, 12, 14, 0) };
            var head = UI.Cols(0, -1);
            head.Children.Add(Art.Badge(category, Art.Glyph(tool), 28));
            var name = UI.T(tool.Name, 14.5, null, true);
            name.Margin = new Thickness(9, 0, 0, 0);
            name.TextWrapping = TextWrapping.Wrap;
            name.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(name.At(0, 1));
            body.Children.Add(head);
            var h = UI.T(tool.Hint, 12, UI.Dim);
            h.TextWrapping = TextWrapping.Wrap;
            h.Margin = new Thickness(0, 8, 0, 0);
            body.Children.Add(h);
            sp.Children.Add(body);
            featured.Children.Add(Card(sp, () => Pick(tool), tool.Name, new Thickness(0), 236));
        }
        panel.Children.Add(featured);

        var all = Heading("");
        all.Text = L.F("Semua tool {0}", L.T(category));
        panel.Children.Add(all);
        panel.Children.Add(Grid3(tools));
    }

    static Border Card(UIElement content, Action click, string name, Thickness pad, double height)
    {
        var card = UI.Btn(content, click, UI.WinCard, 12, pad);
        card.BorderBrush = UI.Hairline;
        card.MinHeight = height;
        card.Margin = new Thickness(0, 0, 10, 10);
        System.Windows.Automation.AutomationProperties.SetName(card, L.T(name));
        return card;
    }

    UniformGrid Grid3(List<ToolDef> tools, Action<ToolDef> pick = null)
    {
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 0), VerticalAlignment = VerticalAlignment.Top };
        foreach (var tool in tools)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            var top = new Grid();
            top.Children.Add(Art.Badge(tool.Cat, Art.Glyph(tool), 34));
            top.Children.Add(new Border
            {
                Child = UI.T(tool.Cat, 10.5, UI.Dim), BorderBrush = UI.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 30, 0)
            });
            sp.Children.Add(top);
            var name = UI.T(tool.Name, 13.5, null, true);
            name.Margin = new Thickness(0, 12, 0, 0);
            name.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(name);
            var h = UI.T(tool.Hint, 11.5, UI.Dim);
            h.TextWrapping = TextWrapping.Wrap;
            h.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(h);
            var cell = new Grid();
            cell.Children.Add(Card(sp, () => (pick ?? Pick)(tool), tool.Name, new Thickness(14, 12, 14, 12), 126));
            // a sibling on top of the card, not inside it: a click on the star must not open the tool
            var star = Star(tool, 14);
            star.HorizontalAlignment = HorizontalAlignment.Right;
            star.VerticalAlignment = VerticalAlignment.Top;
            star.Margin = new Thickness(0, 7, 18, 0);
            cell.Children.Add(star);
            grid.Children.Add(cell);
        }
        return grid;
    }

    void Pick(ToolDef tool)
    {
        if (tool.Launch == null) { OpenTool(tool); return; }
        Used(tool);
        if (tool.CloseFirst) Close();
        try { tool.Launch(); }
        catch (Exception ex) { App.Log(ex); IslandWindow.Instance?.Alert(ex.Message, 6, null, false); }
    }

    /// <summary>Runs an image tool on copies in a temp folder, so the preview is the real operation and the user's folder stays untouched.</summary>
    static BitmapSource RenderPreview(ToolDef tool, ToolInput args)
    {
        // single-picture tools treat every file alike: one is enough to show
        var files = args.Files.Take(tool.Id == "img-combine" ? 6 : 1).ToArray();
        if (files.Sum(f => new FileInfo(f).Length) > 25_000_000) return null;
        var dir = Path.Combine(Path.GetTempPath(), "zaxlet-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var copies = files.Select((f, i) =>
            {
                var to = Path.Combine(dir, i + Path.GetExtension(f));
                File.Copy(f, to);
                File.SetAttributes(to, FileAttributes.Normal);
                return to;
            }).ToArray();
            return Load(tool.Run(args with { Files = copies }).Path, 520);
        }
        finally
        {
            try { Directory.Delete(dir, true); }
            catch (IOException ex) { App.Log(ex); }
        }
    }

    /// <summary>Decode into memory (the file is not kept open), no taller than <paramref name="height"/>.</summary>
    static BitmapSource Load(string path, int height)
    {
        using var file = File.OpenRead(path);
        int real = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).PixelHeight;
        file.Position = 0;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.DecodePixelHeight = Math.Min(real, height);
        bmp.StreamSource = file;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    static FrameworkElement Picture(BitmapSource source, double height) => new Border
    {
        Background = UI.WinCard, BorderBrush = UI.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(8), Margin = new Thickness(0, 6, 0, 8), HorizontalAlignment = HorizontalAlignment.Left,
        Child = new Image { Source = source, MaxHeight = height, MaxWidth = 620, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }
    };

    /// <summary>One chosen file: a picture for images, the first page for PDFs, an icon otherwise.</summary>
    static FrameworkElement Thumb(ToolDef tool, string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var holder = new ContentControl { Width = 104, Height = 74, Focusable = false, Content = UI.Icon(Art.Glyph(tool), 28, Art.Tint(tool.Cat)) };
        try
        {
            // shortcut: decodes on the UI thread (at most 12 small thumbnails); move to a task if huge photos stutter
            if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".webp")
                holder.Content = new Image { Source = Load(path, 148), Stretch = Stretch.Uniform };
            else if (ext == ".pdf") _ = FirstPage(path, holder);
        }
        catch (Exception ex) { App.Log(ex); }   // unreadable file: keep the icon, the run will explain
        var name = UI.T("", 11, UI.Dim);
        name.Text = Path.GetFileName(path.TrimEnd('\\'));
        name.Width = 104;
        name.TextAlignment = TextAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var sp = new StackPanel { Margin = new Thickness(0, 10, 10, 0), ToolTip = path };
        sp.Children.Add(holder);
        sp.Children.Add(name);
        return sp;
    }

    static async Task FirstPage(string path, ContentControl holder)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
            using var page = doc.GetPage(0);
            using var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(ms, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationHeight = 148 });
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms.AsStreamForRead();
            bmp.EndInit();
            holder.Content = new Image { Source = bmp, Stretch = Stretch.Uniform };
        }
        catch (Exception ex) { App.Log(ex); }   // locked or broken PDF: keep the icon
    }

    void AddFiles(IEnumerable<string> paths)
    {

        var ok = paths.Where(p => ToolCatalog.Fits(_tool, p)).ToList();
        if (ok.Count == 0) return;
        Remember(ok);
        if (!_tool.Many) { _files.Clear(); _files.Add(ok[0]); }
        else _files.AddRange(ok.Where(p => !_files.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList());
        _refreshFiles?.Invoke();
        _changed?.Invoke();
    }

    static UIElement Options(ToolDef tool, string[] values, Action changed, Action<string>[] set)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var sample = ToolExamples.All.GetValueOrDefault(tool.Id)?.Opts;
        for (int i = 0; i < tool.Opts.Length; i++)
        {
            int k = i;
            var (label, value) = tool.Opts[i];
            var col = new StackPanel { Margin = new Thickness(0, 0, 16, 8) };
            col.Children.Add(UI.T(label, 12, UI.Dim));
            if (!value.Contains('|'))
            {
                values[k] = value;
                var box = Box();
                box.Text = value;
                box.Width = 200; box.Height = 32;
                box.Margin = new Thickness(0, 4, 0, 0);
                if (label == "Sandi") box.ToolTip = L.T("Sandi terlihat saat diketik");
                System.Windows.Automation.AutomationProperties.SetName(box, L.T(label));
                var example = sample != null && k < sample.Length ? sample[k] : null;
                var ghost = Ghost(label == "Sandi" ? L.T("ketik sandi di sini") : example == null ? "" : L.F("mis. {0}", L.T(example)));
                ghost.Margin = new Thickness(18, 4, 8, 0);
                ghost.VerticalAlignment = VerticalAlignment.Center;
                ghost.TextWrapping = TextWrapping.NoWrap;
                ghost.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                box.TextChanged += (_, _) => { values[k] = box.Text; ghost.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; changed(); };
                set[k] = v => box.Text = v;
                var slot = new Grid();
                slot.Children.Add(box);
                slot.Children.Add(ghost);
                col.Children.Add(slot);
            }
            else
            {
                var choices = value.Split('|');
                values[k] = choices[0];
                var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), MaxWidth = 640 };
                void Paint()
                {
                    row.Children.Clear();
                    foreach (var choice in choices)
                    {
                        bool on = values[k] == choice;
                        var text = UI.T(choice, 12.5, on ? Art.Ink : UI.Fg, on);
                        var chip = UI.Btn(text, () => { values[k] = choice; Paint(); changed(); }, on ? Art.Paper : UI.Card, 8, new Thickness(11, 5, 11, 5));
                        chip.Margin = new Thickness(0, 0, 5, 5);
                        System.Windows.Automation.AutomationProperties.SetName(chip, L.T(choice) + (on ? " ✓" : ""));
                        row.Children.Add(chip);
                    }
                }
                Paint();
                set[k] = v => { values[k] = v; Paint(); changed(); };
                col.Children.Add(row);
            }
            wrap.Children.Add(col);
        }
        return wrap;
    }

    // ---------- result ----------

    static void Message(Panel result, string text, Brush color)
    {
        result.Children.Clear();
        var t = UI.T("", 12.5, color);
        t.Text = text;
        t.TextWrapping = TextWrapping.Wrap;
        t.Margin = new Thickness(0, 4, 0, 4);
        result.Children.Add(t);
    }

    static void ShowResult(Panel result, ToolResult r)
    {
        result.Children.Clear();
        if (r.Text != null)
        {
            var box = TextArea("Hasil", 170);
            box.IsReadOnly = true;
            box.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            box.Text = r.Text;
            result.Children.Add(box);
            var copied = UI.T("Salin", 12.5);
            var copy = UI.Btn(copied, () =>
            {
                try { Clipboard.SetText(r.Text); copied.Text = L.T("Disalin ✓"); }
                catch (Exception ex) { App.Log(ex); copied.Text = L.T("Gagal menyalin, coba lagi"); }
            });
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            result.Children.Add(copy);
        }
        if (r.Path == null) return;
        var saved = UI.T("", 12.5, UI.Good);
        saved.Text = L.F("Tersimpan: {0}", Path.GetFileName(r.Path));
        saved.ToolTip = r.Path;
        saved.Margin = new Thickness(0, 0, 0, 4);
        result.Children.Add(saved);
        if (File.Exists(r.Path) && Path.GetExtension(r.Path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp")
        {
            try { result.Children.Add(Picture(Load(r.Path, 440), 220)); }
            catch (Exception ex) { App.Log(ex); }
        }
        var show = UI.Btn(UI.T("Tampilkan di folder", 12.5), () =>
        {
            try { Process.Start("explorer.exe", $"/select,\"{r.Path}\""); }
            catch (Exception ex) { App.Log(ex); }
        });
        show.HorizontalAlignment = HorizontalAlignment.Left;
        result.Children.Add(show);
    }
}
