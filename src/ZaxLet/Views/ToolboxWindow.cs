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

namespace ZaxLet;

/// <summary>All tools in one window: categories on the left, tool cards on the right, one generic page per tool (see <see cref="ToolCatalog"/>).</summary>
public sealed class ToolboxWindow : Window
{
    static ToolboxWindow _cur;
    static string _lastCat = ToolCatalog.Categories[0].Name;

    readonly StackPanel _side = new();
    readonly ContentControl _main = new() { Focusable = false };
    readonly TextBox _search = Box();
    readonly List<string> _files = new();
    ToolDef _tool;                 // null = card grid
    Action _refreshFiles;
    bool _running;

    public static void ShowIt()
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
    }

    /// <summary>For <c>--ui-test</c>: build without showing, open a category or a tool, and hand off the content for PNG rendering.</summary>
    internal static FrameworkElement Preview(string category, string toolId = null)
    {
        var w = new ToolboxWindow();
        if (toolId != null) w.OpenTool(ToolCatalog.All.First(t => t.Id == toolId));
        else w.ShowCategory(category);
        var c = (FrameworkElement)w.Content;
        w.Content = null;
        return c;
    }

    ToolboxWindow()
    {
        Title = L.T("ZaxLet · Tools");
        Width = 920; Height = 640; MinWidth = 720; MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UI.WinBg;
        Foreground = UI.Fg;
        Icon = IslandWindow.Instance?.Icon;
        AllowDrop = true;

        var root = UI.Cols(190, 1, -1);
        root.Background = UI.WinBg;   // Preview renders the content without the window
        var left = new DockPanel { Margin = new Thickness(12, 14, 10, 12) };
        _search.Margin = new Thickness(0, 0, 0, 10);
        _search.ToolTip = L.T("Cari tool");
        System.Windows.Automation.AutomationProperties.SetName(_search, L.T("Cari tool"));
        _search.TextChanged += (_, _) => ShowCategory(_lastCat);
        var searchRow = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        searchRow.Children.Add(_search);
        var hint = UI.T("Cari tool", 12, UI.Faint);
        hint.Margin = new Thickness(11, -10, 0, 0);
        hint.IsHitTestVisible = false;
        _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        searchRow.Children.Add(hint);
        DockPanel.SetDock(searchRow, Dock.Top);
        left.Children.Add(searchRow);
        left.Children.Add(_side);
        root.Children.Add(left);
        root.Children.Add(new Border { Background = UI.WinSep }.At(0, 1));
        _main.Margin = new Thickness(18, 14, 14, 12);
        root.Children.Add(_main.At(0, 2));
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_tool != null) ShowCategory(_lastCat);
            else Close();
        };
        DragOver += (_, e) => { e.Effects = _tool?.Filter != null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (_tool?.Filter != null && e.Data.GetData(DataFormats.FileDrop) is string[] dropped) AddFiles(dropped); e.Handled = true; };

        ShowCategory(_lastCat);
    }

    // ---------- card grid ----------

    void BuildSide(string selected)
    {
        _side.Children.Clear();
        foreach (var (name, glyph) in ToolCatalog.Categories)
        {
            bool on = name == selected;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(UI.Icon(glyph, 15, on ? UI.Accent : UI.Dim));
            var label = UI.T(name, 13, on ? UI.Fg : UI.Dim, on);
            label.Margin = new Thickness(10, 0, 0, 0);
            row.Children.Add(label);
            var b = UI.Btn(row, () => { _search.Text = ""; ShowCategory(name); }, on ? UI.CardOn : Brushes.Transparent, 8, new Thickness(10, 7, 10, 7));
            b.Margin = new Thickness(0, 0, 0, 2);
            System.Windows.Automation.AutomationProperties.SetName(b, L.T(name));
            _side.Children.Add(b);
        }
    }

    void ShowCategory(string category)
    {
        _lastCat = category;
        _tool = null;
        var query = _search.Text.Trim();
        BuildSide(query.Length == 0 ? category : null);
        var tools = query.Length == 0
            ? ToolCatalog.All.Where(t => t.Cat == category).ToList()
            : ToolCatalog.All.Where(t => new[] { t.Name, L.T(t.Name), t.Hint, L.T(t.Hint), t.Id }.Any(s => s.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

        var panel = new StackPanel();
        var title = UI.T(query.Length == 0 ? category : "Hasil pencarian", 18, null, true);
        title.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(title);
        if (tools.Count == 0) panel.Children.Add(UI.T("Tidak ada tool yang cocok. Coba kata lain.", 12.5, UI.Dim));
        var cards = new WrapPanel();
        foreach (var tool in tools)
        {
            var sp = new StackPanel();
            sp.Children.Add(UI.T(tool.Name, 13, null, true));
            var h = UI.T(tool.Hint, 11.5, UI.Dim);
            h.TextWrapping = TextWrapping.Wrap;
            h.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(h);
            var card = UI.Btn(sp, () => Pick(tool), UI.Card, 10, new Thickness(12, 10, 12, 10));
            card.Width = 206; card.Height = 84;
            card.Margin = new Thickness(0, 0, 8, 8);
            System.Windows.Automation.AutomationProperties.SetName(card, L.T(tool.Name));
            cards.Children.Add(card);
        }
        panel.Children.Add(cards);
        _main.Content = UI.Fade(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
    }

    void Pick(ToolDef tool)
    {
        if (tool.Launch == null) { OpenTool(tool); return; }
        UsageHook.Hit("tool:" + tool.Id);
        if (tool.CloseFirst) Close();
        try { tool.Launch(); }
        catch (Exception ex) { App.Log(ex); IslandWindow.Instance?.Alert(ex.Message, 6, null, false); }
    }

    // ---------- tool page ----------

    static TextBox Box(bool multiline = false) => new()
    {
        Background = UI.WinCard,
        FontSize = 13,
        AcceptsReturn = multiline, AcceptsTab = false,
        TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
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

    void OpenTool(ToolDef tool)
    {
        _tool = tool;
        _lastCat = tool.Cat;
        BuildSide(tool.Cat);
        _files.Clear();
        _refreshFiles = null;

        var panel = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var back = UI.IconBtn("\uE72B", () => ShowCategory(_lastCat), 14);
        back.ToolTip = L.T("Kembali");
        head.Children.Add(back);
        var name = UI.T(tool.Name, 18, null, true);
        name.Margin = new Thickness(6, 0, 0, 0);
        head.Children.Add(name);
        panel.Children.Add(head);
        var hint = UI.T(tool.Hint, 12.5, UI.Dim);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 2, 0, 14);
        panel.Children.Add(hint);

        TextBox input = null, second = null;
        if (tool.Text)
        {
            panel.Children.Add(UI.T("Teks", 12, UI.Dim));
            input = TextArea("Teks", tool.Second == null ? 150 : 100);
            panel.Children.Add(input);
        }
        if (tool.Second != null)
        {
            panel.Children.Add(UI.T(tool.Second, 12, UI.Dim));
            second = TextArea(tool.Second, 100);
            panel.Children.Add(second);
        }
        if (tool.Filter != null) panel.Children.Add(FileArea(tool));

        var values = new string[tool.Opts.Length];
        if (tool.Opts.Length > 0) panel.Children.Add(Options(tool, values));

        var result = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var runText = UI.T("Jalankan", 13, Brushes.Black, true);
        Border run = null;
        run = UI.Btn(runText, async () =>
        {
            if (_running) return;
            var args = new ToolInput(input?.Text ?? "", second?.Text ?? "", _files.ToArray(), (string[])values.Clone());
            if (tool.Filter != null && args.Files.Length == 0) { Message(result, L.T("Pilih file dulu"), UI.Warn); return; }
            _running = true;
            run.Opacity = .5;
            runText.Text = L.T("Memproses…");
            UsageHook.Hit("tool:" + tool.Id);
            try
            {
                var r = await Task.Run(() => tool.Run(args));
                ShowResult(result, r);
            }
            catch (FormatException ex) { Message(result, L.T(ex.Message), UI.Warn); }
            catch (Exception ex) { App.Log(ex); Message(result, L.T("Gagal: ") + ex.Message, UI.Bad); }
            finally
            {
                _running = false;
                run.Opacity = 1;
                runText.Text = L.T("Jalankan");
            }
        }, UI.Accent, 8, new Thickness(18, 7, 18, 7));
        run.HorizontalAlignment = HorizontalAlignment.Left;
        run.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(run);
        panel.Children.Add(result);

        _main.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        input?.Focus();
    }

    UIElement FileArea(ToolDef tool)
    {
        var list = new StackPanel();
        var area = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var pick = UI.Btn(UI.T(tool.Many ? "Pilih file…" : "Pilih satu file…", 12.5), () =>
        {
            var parts = tool.Filter.Split('|');
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T(parts[0]) + "|" + parts[1], Multiselect = tool.Many };
            if (dlg.ShowDialog(IsVisible ? this : null) == true) AddFiles(dlg.FileNames);
        });
        buttons.Children.Add(pick);
        if (tool.Folders)
        {
            var folder = UI.Btn(UI.T("Pilih folder…", 12.5), () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog();
                if (dlg.ShowDialog() == true) AddFiles(new[] { dlg.FolderName });
            });
            folder.Margin = new Thickness(6, 0, 0, 0);
            buttons.Children.Add(folder);
        }
        var clear = UI.Btn(UI.T("Kosongkan", 12.5, UI.Dim), () => { _files.Clear(); _refreshFiles(); }, Brushes.Transparent);
        clear.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(clear);
        area.Children.Add(buttons);
        area.Children.Add(list);
        _refreshFiles = () =>
        {
            list.Children.Clear();
            clear.Visibility = _files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_files.Count == 0)
            {
                var empty = UI.T("Seret file ke jendela ini, atau pilih lewat tombol di atas.", 12, UI.Faint);
                empty.Margin = new Thickness(0, 8, 0, 0);
                list.Children.Add(empty);
                return;
            }
            foreach (var f in _files.Take(12))
            {
                var t = UI.T("", 12.5);
                t.Text = Path.GetFileName(f.TrimEnd('\\'));
                t.ToolTip = f;
                t.Margin = new Thickness(0, 6, 0, 0);
                list.Children.Add(t);
            }
            if (_files.Count > 12)
            {
                var more = UI.T("", 12, UI.Dim);
                more.Text = L.F("dan {0} file lagi", _files.Count - 12);
                list.Children.Add(more);
            }
        };
        _refreshFiles();
        return area;
    }

    void AddFiles(IEnumerable<string> paths)
    {
        var parts = _tool.Filter.Split('|')[1].Split(';');
        bool Fits(string p) => Directory.Exists(p) ? _tool.Folders
            : parts.Any(x => x == "*.*" || p.EndsWith(x.TrimStart('*'), StringComparison.OrdinalIgnoreCase));
        var ok = paths.Where(Fits).ToList();
        if (ok.Count == 0) return;
        if (!_tool.Many) { _files.Clear(); _files.Add(ok[0]); }
        else _files.AddRange(ok.Where(p => !_files.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList());
        _refreshFiles?.Invoke();
    }

    static UIElement Options(ToolDef tool, string[] values)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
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
                box.Width = 190; box.Height = 32;
                box.Margin = new Thickness(0, 4, 0, 0);
                if (label == "Sandi") box.ToolTip = L.T("Sandi terlihat saat diketik");
                System.Windows.Automation.AutomationProperties.SetName(box, L.T(label));
                box.TextChanged += (_, _) => values[k] = box.Text;
                col.Children.Add(box);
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
                        var text = UI.T(choice, 12.5, on ? UI.Fg : UI.Dim, on);
                        var chip = UI.Btn(text, () => { values[k] = choice; Paint(); }, on ? UI.CardOn : Brushes.Transparent, 8, new Thickness(10, 5, 10, 5));
                        chip.Margin = new Thickness(0, 0, 4, 4);
                        if (on) chip.BorderBrush = UI.Accent;
                        System.Windows.Automation.AutomationProperties.SetName(chip, L.T(choice) + (on ? " ✓" : ""));
                        row.Children.Add(chip);
                    }
                }
                Paint();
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
        saved.Margin = new Thickness(0, 0, 0, 8);
        result.Children.Add(saved);
        if (File.Exists(r.Path) && Path.GetExtension(r.Path).ToLowerInvariant() is ".png" or ".jpg" or ".gif" or ".bmp")
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;   // do not keep the file open
                bmp.DecodePixelHeight = 220;
                bmp.UriSource = new Uri(r.Path);
                bmp.EndInit();
                result.Children.Add(new Image { Source = bmp, Height = 220, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 8) });
            }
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
