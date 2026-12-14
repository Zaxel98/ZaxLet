using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{
    static void AddStaticHdr(Grid g, string text, int col, HorizontalAlignment align)
    {
        var t = UI.T(text, 10.5, UI.Dim, true);
        t.HorizontalAlignment = align;
        t.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(t, col);
        g.Children.Add(t);
    }

    static Border MakeChipBtn(string label, Action onClick)
    {
        var txt = UI.T(label, 11, UI.Dim, true);
        var btn = UI.Btn(txt, onClick, Brushes.Transparent, 6, new Thickness(10, 4, 10, 4));
        btn.BorderBrush = UI.WinSep;
        btn.BorderThickness = new Thickness(1);
        btn.Margin = new Thickness(0, 0, 6, 0);
        btn.Tag = txt;
        return btn;
    }

    static void UpdateChipStyles<T>(Dictionary<T, Border> chips, T active)
    {
        foreach (var (key, btn) in chips)
        {
            bool on = EqualityComparer<T>.Default.Equals(key, active);
            btn.Background = on ? UI.AccentBg : Brushes.Transparent;
            btn.BorderBrush = on ? UI.Accent : UI.WinSep;
            if (btn.Tag is TextBlock tb) tb.Foreground = on ? UI.Fg : UI.Dim;
        }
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
