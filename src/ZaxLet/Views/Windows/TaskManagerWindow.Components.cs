using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ZaxLet;

public sealed partial class TaskManagerWindow
{
    StackPanel _compList;
    TextBlock _compLoadingTxt;

    Grid BuildKomponenPane()
    {
        var g = new Grid();
        var cardGrid = new Grid();
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var hdr = new DockPanel { Margin = new Thickness(8, 2, 8, 10) };
        var copyBtn = UI.Btn(UI.T("Salin semua", 11.5, UI.Fg, true), CopyMachineSpecs, UI.WinBg, 6, new Thickness(12, 5, 12, 5));
        copyBtn.BorderBrush = UI.WinSep;
        copyBtn.BorderThickness = new Thickness(1);
        DockPanel.SetDock(copyBtn, Dock.Right);
        hdr.Children.Add(copyBtn);
        hdr.Children.Add(UI.T("Komponen perangkat keras", 14, UI.Fg, true));
        Grid.SetRow(hdr, 0);
        cardGrid.Children.Add(hdr);

        _compList = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        _compLoadingTxt = UI.T("Memuat info sistem…", 12, UI.Dim);
        _compLoadingTxt.Margin = new Thickness(4);
        _compList.Children.Add(_compLoadingTxt);

        var sv = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _compList,
        };
        Grid.SetRow(sv, 1);
        cardGrid.Children.Add(sv);

        g.Children.Add(new Border
        {
            Background = UI.WinCard,
            CornerRadius = new CornerRadius(10),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            Child = cardGrid,
        });
        return g;
    }

    void RenderKomponen()
    {
        if (_compList == null) return;
        if (_machineSpec == null)
        {
            if (!_machineLoading) _ = LoadMachineSpecAsync();
            return;
        }

        _compList.Children.Clear();
        var m = _machineSpec;

        // Top 2-column summary: Processor + Memory
        var topPair = UI.Cols(-1, 8, -1);
        topPair.Margin = new Thickness(0, 0, 0, 8);
        topPair.Children.Add(MakeComponentCard(
            L.T("Prosesor"),
            string.IsNullOrEmpty(m.Cpu) ? "—" : m.Cpu,
            new[]
            {
                (L.T("Core fisik"), m.Cores > 0 ? m.Cores.ToString() : "—"),
                (L.T("Prosesor logis"), m.Logical.ToString()),
                (L.T("Kecepatan dasar"), m.BaseGHz > 0 ? $"{m.BaseGHz:0.00} GHz" : "—"),
            }).At(0, 0));

        topPair.Children.Add(MakeComponentCard(
            L.T("Memori"),
            m.RamBytes > 0 ? $"{m.RamBytes / 1073741824.0:0.0} GB RAM" : "—",
            new[]
            {
                (L.T("Total fisik"), m.RamBytes > 0 ? FmtBytes(m.RamBytes) : "—"),
            }).At(0, 2));
        _compList.Children.Add(topPair);

        // GPUs
        if (m.Gpus.Count > 0)
        {
            var gpuGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = System.Math.Min(2, m.Gpus.Count), Margin = new Thickness(0, 0, 0, 8) };
            for (int i = 0; i < m.Gpus.Count; i++)
            {
                string title = m.Gpus.Count == 1 ? "GPU" : $"GPU {i + 1}";
                var card = MakeComponentCard(title, m.Gpus[i], null);
                card.Margin = new Thickness(i % 2 == 0 ? 0 : 4, 0, i % 2 == 0 && gpuGrid.Columns > 1 ? 4 : 0, i < m.Gpus.Count - gpuGrid.Columns ? 8 : 0);
                gpuGrid.Children.Add(card);
            }
            _compList.Children.Add(gpuGrid);
        }

        // Disks
        if (m.Disks.Count > 0)
        {
            var secLbl = UI.T("Penyimpanan", 11.5, UI.Dim, true);
            secLbl.Margin = new Thickness(2, 4, 0, 6);
            _compList.Children.Add(secLbl);

            foreach (var d in m.Disks)
            {
                string cap = d.Bytes > 0 ? $"{d.Bytes / 1073741824.0:0} GB" : "—";
                var card = MakeComponentCard(
                    L.T("Disk"),
                    string.IsNullOrEmpty(d.Model) ? (string.IsNullOrEmpty(d.Letters) ? "—" : d.Letters) : d.Model,
                    new[]
                    {
                        (L.T("Ukuran"), cap),
                        (L.T("Tipe"), string.IsNullOrEmpty(d.Kind) ? "—" : d.Kind),
                        (L.T("Huruf drive"), string.IsNullOrEmpty(d.Letters) ? "—" : d.Letters),
                    });
                card.Margin = new Thickness(0, 0, 0, 8);
                _compList.Children.Add(card);
            }
        }

        // Network adapters
        if (m.Nics.Count > 0)
        {
            var secLbl = UI.T("Adaptor jaringan", 11.5, UI.Dim, true);
            secLbl.Margin = new Thickness(2, 4, 0, 6);
            _compList.Children.Add(secLbl);

            foreach (var n in m.Nics)
                AddNicComponentCard(n, "Jaringan");
        }

        // Windows version
        var osCard = MakeComponentCard(L.T("Versi Windows"), string.IsNullOrEmpty(m.Os) ? "—" : m.Os, null);
        _compList.Children.Add(osCard);

        // Virtual devices (only shown when at least one virtual display or network adapter is present)
        int vGpuCount = m.VirtualGpus?.Count ?? 0;
        int vNicCount = m.VirtualNics?.Count ?? 0;
        if (vGpuCount > 0 || vNicCount > 0)
        {
            var secLbl = UI.T("Perangkat virtual", 11.5, UI.Dim, true);
            secLbl.Margin = new Thickness(2, 10, 0, 6);
            _compList.Children.Add(secLbl);

            if (vGpuCount > 0)
            {
                foreach (var g in m.VirtualGpus)
                {
                    var card = MakeComponentCard("Tampilan virtual", g, null);
                    card.Margin = new Thickness(0, 0, 0, 8);
                    _compList.Children.Add(card);
                }
            }

            if (vNicCount > 0)
            {
                foreach (var n in m.VirtualNics)
                    AddNicComponentCard(n, "Jaringan virtual");
            }
        }
    }

    void AddNicComponentCard(NicSpec n, string fallbackCategory)
    {
        string spd = n.BitsPerSec > 0 ? $"{n.BitsPerSec / 1_000_000.0:0} Mbps" : "—";
        string addr = string.IsNullOrEmpty(n.Address) ? "—" : (_privacyMode ? MaskIp(n.Address) : n.Address);
        string kind = n.Wireless ? "Wi-Fi" : "Ethernet";
        var card = MakeComponentCard(
            string.IsNullOrEmpty(n.Name) ? L.T(fallbackCategory) : n.Name,
            string.IsNullOrEmpty(n.Adapter) ? kind : n.Adapter,
            new[]
            {
                (L.T("Tipe"), kind),
                (L.T("Kecepatan tautan"), spd),
                (L.T("Alamat"), addr),
            });
        card.Margin = new Thickness(0, 0, 0, 8);
        _compList.Children.Add(card);
    }

    static Border MakeComponentCard(string category, string title, IEnumerable<(string Key, string Val)> specs)
    {
        var sp = new StackPanel();
        sp.Children.Add(UI.T(category, 10.5, UI.Dim, true));

        var main = UI.T(title, 13, UI.Fg, true);
        main.TextWrapping = TextWrapping.Wrap;
        main.Margin = new Thickness(0, 3, 0, 0);
        sp.Children.Add(main);

        if (specs != null)
        {
            var list = specs.ToList();
            if (list.Count > 0)
            {
                var wrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                foreach (var (k, v) in list)
                {
                    var cell = new StackPanel { Margin = new Thickness(0, 0, 22, 2) };
                    cell.Children.Add(UI.T(k, 10, UI.Dim));
                    var vt = UI.T(v, 11.5, UI.Fg, true);
                    Typography.SetNumeralAlignment(vt, FontNumeralAlignment.Tabular);
                    cell.Children.Add(vt);
                    wrap.Children.Add(cell);
                }
                sp.Children.Add(wrap);
            }
        }

        return new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
            Child = sp,
        };
    }
}
