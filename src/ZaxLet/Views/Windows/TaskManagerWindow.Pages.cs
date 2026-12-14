using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{

    static Brush SoftBg(Color c)
    {
        var b = new SolidColorBrush(Color.FromArgb(34, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    static DockPanel BuildPageHeader(TextBlock leftTitle, FrameworkElement rightControl = null)
    {
        leftTitle.FontSize = 13;
        leftTitle.FontWeight = FontWeights.SemiBold;
        leftTitle.Foreground = UI.Fg;
        leftTitle.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Documents.Typography.SetNumeralAlignment(leftTitle, FontNumeralAlignment.Tabular);

        var row = new DockPanel { Margin = new Thickness(8, 2, 8, 8) };
        if (rightControl != null)
        {
            rightControl.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(rightControl, Dock.Right);
            row.Children.Add(rightControl);
        }
        row.Children.Add(leftTitle);
        return row;
    }

    static Border MakePageActionBtn(string label, Action onClick)
    {
        var btn = UI.Btn(UI.T(label, 11, UI.Fg, true), onClick, UI.WinBg, 6, new Thickness(10, 4, 10, 4));
        btn.BorderBrush = UI.WinSep;
        btn.BorderThickness = new Thickness(1);
        return btn;
    }

    static Border MakeSegmentedFilter<T>(Dictionary<T, Border> map, (T Key, string Label)[] items, T active, Action<T> onSelect)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (key, lbl) in items)
        {
            var k = key;
            var btn = MakeChipBtn(lbl, () => onSelect(k));
            map[k] = btn;
            bar.Children.Add(btn);
        }
        UpdateChipStyles(map, active);
        return new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2),
            Child = bar,
        };
    }

    static Border MakeChipBtn(string label, Action onClick)
    {
        var txt = UI.T(label, 11, UI.Dim, true);
        var btn = UI.Btn(txt, onClick, Brushes.Transparent, 4, new Thickness(10, 3, 10, 3));
        btn.Tag = txt;
        return btn;
    }

    static void UpdateChipStyles<T>(Dictionary<T, Border> chips, T active)
    {
        foreach (var (key, btn) in chips)
        {
            bool on = EqualityComparer<T>.Default.Equals(key, active);
            btn.Background = on ? UI.AccentBg : Brushes.Transparent;
            if (btn.Tag is TextBlock tb) tb.Foreground = on ? UI.Fg : UI.Dim;
        }
    }

    static void AddStaticHdr(Grid g, string text, int col, HorizontalAlignment align)
    {
        var t = UI.T(text, 10.5, UI.Dim, true);
        var wrap = new Border
        {
            Padding = new Thickness(4, 2, 4, 2),
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = t,
        };
        Grid.SetColumn(wrap, col);
        g.Children.Add(wrap);
    }

    static void AddSortHdr<T>(Grid g, Dictionary<T, TextBlock> map, string title, T col, int idx, HorizontalAlignment align, Action onClick)
    {
        var tb = UI.T(title, 10.5, UI.Dim, true);
        tb.Tag = L.T(title);
        var btn = new Button
        {
            Content = tb,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Bottom,
            VerticalContentAlignment = VerticalAlignment.Bottom,
            Cursor = Cursors.Hand,
        };
        btn.Click += (_, _) => onClick();
        map[col] = tb;
        Grid.SetColumn(btn, idx);
        g.Children.Add(btn);
    }

    static void UpdateSortHdrLabels<T>(Dictionary<T, TextBlock> map, T activeCol, bool asc)
    {
        foreach (var (col, tb) in map)
        {
            string baseText = (string)tb.Tag;
            bool isActive = EqualityComparer<T>.Default.Equals(col, activeCol);
            tb.Text = isActive ? baseText + (asc ? " ▲" : " ▼") : baseText;
            tb.Foreground = isActive ? UI.Fg : UI.Dim;
        }
    }

    static Grid MakeHardwareItem(string glyph, Brush iconBrush, Brush iconBg, string label, string name, string detail)
    {
        var row = new Grid { Margin = new Thickness(2, 0, 2, 12) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var iconBox = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(7),
            Background = iconBg,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 10, 0),
            Child = UI.Icon(glyph, 15, iconBrush),
        };
        Grid.SetColumn(iconBox, 0);
        row.Children.Add(iconBox);

        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(UI.T(label, 11, UI.Dim));

        var val = UI.T(string.IsNullOrEmpty(name) ? "—" : name, 12.5, UI.Fg, true);
        val.TextWrapping = TextWrapping.Wrap;
        val.Margin = new Thickness(0, 1, 0, 0);
        sp.Children.Add(val);

        if (!string.IsNullOrEmpty(detail))
        {
            var dt = UI.T(detail, 11, UI.Dim);
            dt.TextWrapping = TextWrapping.Wrap;
            dt.Margin = new Thickness(0, 2, 0, 0);
            System.Windows.Documents.Typography.SetNumeralAlignment(dt, FontNumeralAlignment.Tabular);
            sp.Children.Add(dt);
        }

        Grid.SetColumn(sp, 1);
        row.Children.Add(sp);
        return row;
    }

    static string FmtMem(long bytes) => bytes >= 1L << 30
        ? $"{bytes / 1073741824.0:0.0} GB"
        : $"{bytes / 1048576.0:0.0} MB";

    static string FmtBytes(long bytes) => bytes >= 1L << 30
        ? $"{bytes / 1073741824.0:0.00} GB"
        : bytes >= 1L << 20 ? $"{bytes / 1048576.0:0.0} MB"
        : bytes >= 1024 ? $"{bytes / 1024.0:0} KB"
        : $"{bytes} B";

    static string FmtRate(double bps) => bps >= 1048576
        ? $"{bps / 1048576.0:0.0} MB/s"
        : bps >= 1024 ? $"{bps / 1024.0:0} KB/s" : bps > 0 ? $"{bps:0} B/s" : "0 B/s";

    static string FmtKb(double kb) => kb >= 1024 ? $"{kb / 1024.0:0.0} MB/s" : $"{kb:0} KB/s";
}