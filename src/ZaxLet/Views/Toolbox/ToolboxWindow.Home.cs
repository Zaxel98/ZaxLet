using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Art = ZaxLet.ToolboxArt;

namespace ZaxLet;

/// <summary>
/// The home page: a drop zone that takes anything and offers the tools that accept it, recently chosen files,
/// recently used tools and favorites. All of it is kept in settings.json on this PC.
/// </summary>
public sealed partial class ToolboxWindow
{
    bool _dropPage;   // showing "what to do with these files": Esc goes home, not closes

    void Home(Panel panel)
    {
        panel.Children.Add(DropZone());

        var files = Settings.Cur.RecentFiles.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (files.Count > 0)
        {
            panel.Children.Add(HistoryHeading("File terakhir", Settings.Cur.RecentFiles));
            var row = new WrapPanel();
            foreach (var path in files)
                row.Children.Add(Chip(UI.Icon("\uE8A5", 15, UI.Dim), Path.GetFileName(path.TrimEnd('\\')), path, () => ShowDrop(new[] { path })));
            panel.Children.Add(row);
        }

        var recent = Known(Settings.Cur.ToolRecent);
        if (recent.Count > 0)
        {
            panel.Children.Add(HistoryHeading("Terakhir dipakai", Settings.Cur.ToolRecent));
            var row = new WrapPanel();
            foreach (var tool in recent)
                row.Children.Add(Chip(Art.Badge(tool.Cat, Art.Glyph(tool), 24), L.T(tool.Name), L.T(tool.Hint), () => Pick(tool)));
            panel.Children.Add(row);
        }

        panel.Children.Add(Heading("Favorit"));
        var favs = Known(Settings.Cur.ToolFavs);
        if (favs.Count > 0) panel.Children.Add(Grid3(favs));
        else panel.Children.Add(UI.T("Klik bintang di kartu atau halaman tool untuk menyimpannya di sini.", 12.5, UI.Dim));

        panel.Children.Add(Heading("Kategori"));
        var cats = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 0) };
        foreach (var (name, glyph) in ToolCatalog.Categories)
        {
            var g = UI.Cols(0, -1, 0);
            g.Children.Add(Art.Badge(name, glyph, 44));
            var text = new StackPanel { Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(UI.T(name, 15, null, true));
            var about = UI.T(Art.Look[name].About, 11.5, UI.Dim);
            about.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(about);
            g.Children.Add(text.At(0, 1));
            var n = UI.T("", 13, UI.Dim, true);
            n.Text = ToolCatalog.All.Count(t => t.Cat == name).ToString();
            n.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(n.At(0, 2));
            cats.Children.Add(Card(g, () => Go(name), name, new Thickness(14, 12, 16, 12), 76));
        }
        panel.Children.Add(cats);
    }

    UIElement DropZone()
    {
        var box = new StackPanel { Margin = new Thickness(0, 14, 0, 12) };
        void Center(FrameworkElement e, double top)
        {
            e.HorizontalAlignment = HorizontalAlignment.Center;
            e.Margin = new Thickness(0, top, 0, 0);
            box.Children.Add(e);
        }
        Center(UI.T("Seret apa saja ke sini", 24, Art.Paper, true), 0);
        Center(UI.T("ZaxLet menampilkan tool yang cocok. Semua jalan di PC ini.", 12.5, UI.Fg), 4);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var file = UI.Btn(UI.T("Pilih file…", 13, Art.Ink, true), () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
            if (dlg.ShowDialog(IsVisible ? this : null) == true) ShowDrop(dlg.FileNames);
        }, Art.Paper, 8, new Thickness(22, 8, 22, 8));
        buttons.Children.Add(file);
        var folder = UI.Btn(UI.T("Pilih folder…", 12.5), () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog();
            if (dlg.ShowDialog() == true) ShowDrop(new[] { dlg.FolderName });
        });
        folder.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(folder);
        Center(buttons, 14);
        Center(UI.T("atau salin file lalu tekan Ctrl+V", 11.5, UI.Faint), 8);

        return new Border
        {
            Background = UI.B("#332DD4BF"), BorderBrush = UI.B("#662DD4BF"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(14), Child = box
        };
    }

    /// <summary>The files were given before a tool was chosen: list the tools that accept all of them.</summary>
    void ShowDrop(string[] paths)
    {
        if (paths.Length == 0 || !LeaveStudio()) return;
        _tool = null;
        _changed = null;
        _preview++;
        _lastCat = null;
        _dropPage = true;
        BuildSide(null, false);
        Remember(paths);

        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 8) };
        var head = UI.Cols(0, -1);
        var back = UI.IconBtn("\uE72B", () => ShowPage(null), 14);
        back.ToolTip = L.T("Kembali");
        head.Children.Add(back);
        var title = UI.T("Mau diapakan?", 20, null, true);
        title.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(title.At(0, 1));
        panel.Children.Add(head);

        var names = UI.T("", 12.5, UI.Dim);
        names.Text = string.Join(", ", paths.Take(6).Select(p => Path.GetFileName(p.TrimEnd('\\'))))
            + (paths.Length > 6 ? "  " + L.F("dan {0} file lagi", paths.Length - 6) : "");
        names.TextWrapping = TextWrapping.Wrap;
        names.Margin = new Thickness(0, 6, 0, 14);
        panel.Children.Add(names);

        var tools = ToolCatalog.For(paths);
        if (tools.Count == 0) panel.Children.Add(UI.T("Belum ada tool untuk pilihan ini.", 12.5, UI.Dim));
        else panel.Children.Add(Grid3(tools, tool => Use(tool, paths)));
        _main.Content = UI.Fade(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
    }

    void Use(ToolDef tool, string[] paths)
    {
        if (tool.Studio) { OpenTool(tool); _ = _studio.AddFiles(paths); return; }
        if (tool.Launch == null) { OpenTool(tool); AddFiles(paths); return; }
        // the two launchers that take a path normally ask for it; here it is already known
        Used(tool);
        try
        {
            if (tool.Id == "compress") CompressPopup.Show(paths[0]);
            else DupWindow.Show(paths[0]);
        }
        catch (Exception ex) { App.Log(ex); IslandWindow.Instance?.Alert(ex.Message, 6, null, false); }
    }

    // ---------- history and favorites ----------

    static List<ToolDef> Known(List<string> ids) =>
        ids.Select(id => ToolCatalog.Resolve(id).Tool).Where(t => t != null).DistinctBy(t => t.Id).ToList();

    static void ToFront(List<string> list, string item, int max)
    {
        list.RemoveAll(x => x.Equals(item, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, item);
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
    }

    static void Used(ToolDef tool)
    {
        UsageHook.Hit("tool:" + tool.Id);
        if (Settings.Cur.ToolRecent.FirstOrDefault() == tool.Id) return;
        ToFront(Settings.Cur.ToolRecent, tool.Id, 8);
        Settings.Save();
    }

    static void Remember(IReadOnlyList<string> paths)
    {
        for (int i = Math.Min(paths.Count, 8) - 1; i >= 0; i--) ToFront(Settings.Cur.RecentFiles, paths[i], 8);
        Settings.Save();
    }

    Border Star(ToolDef tool, double size)
    {
        bool On() => Settings.Cur.ToolFavs.Contains(tool.Id);
        var icon = UI.Icon("", size);
        Border star = null;
        void Paint()
        {
            icon.Text = On() ? "\uE735" : "\uE734";
            icon.Foreground = On() ? Art.Tint("Teks") : UI.Dim;
            var label = L.T(On() ? "Hapus dari favorit" : "Tambah ke favorit");
            star.ToolTip = label;
            System.Windows.Automation.AutomationProperties.SetName(star, label + ": " + L.T(tool.Name));
        }
        star = UI.Btn(icon, () =>
        {
            if (!Settings.Cur.ToolFavs.Remove(tool.Id)) Settings.Cur.ToolFavs.Add(tool.Id);
            Settings.Save();
            Paint();
            if (_tool == null && !_dropPage && _lastCat == null && _search.Text.Length == 0) ShowPage(null);
        }, Brushes.Transparent, 999, new Thickness(6));
        Paint();
        return star;
    }

    UIElement HistoryHeading(string title, List<string> list)
    {
        var row = UI.Cols(-1, 0);
        row.Children.Add(Heading(title));
        var clear = Small("Hapus riwayat", () => { list.Clear(); Settings.Save(); ShowPage(null); });
        clear.VerticalAlignment = VerticalAlignment.Bottom;
        clear.Margin = new Thickness(0, 0, 0, 8);
        row.Children.Add(clear.At(0, 1));
        return row;
    }

    static Border Chip(UIElement icon, string label, string tip, Action click)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        var text = UI.T("", 12.5);
        text.Text = label;   // file names must not go through translation
        text.MaxWidth = 220;
        text.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(text);
        var chip = UI.Btn(row, click, UI.WinCard, 9, new Thickness(10, 6, 12, 6));
        chip.BorderBrush = UI.Hairline;
        chip.Margin = new Thickness(0, 0, 8, 8);
        chip.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(chip, label);
        return chip;
    }
}
