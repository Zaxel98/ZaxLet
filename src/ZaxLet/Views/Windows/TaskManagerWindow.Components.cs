using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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

        var copyBtn = MakePageActionBtn("Salin semua", CopyMachineSpecs);
        var hdr = BuildPageHeader(UI.T("Komponen perangkat keras", 13, UI.Fg, true), copyBtn);
        Grid.SetRow(hdr, 0);
        cardGrid.Children.Add(hdr);

        _compList = new StackPanel { Margin = new Thickness(8, 2, 8, 4) };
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
            CornerRadius = new CornerRadius(8),
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 6, 6, 4),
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

        string cpuSub = string.Join(" · ", new[]
        {
            m.Cores > 0 ? $"{m.Cores} core" : "",
            $"{m.Logical} thread",
            m.BaseGHz > 0 ? $"{m.BaseGHz:0.00} GHz" : "",
        }.Where(s => !string.IsNullOrEmpty(s)));
        _compList.Children.Add(MakeHardwareItem("\uE950", UI.Info, SoftCpuBg, L.T("Prosesor"), m.Cpu, cpuSub));

        string ramVal = m.RamBytes > 0 ? $"{m.RamBytes / 1073741824.0:0.0} GB RAM" : "—";
        string ramSub = m.RamBytes > 0 ? $"{L.T("Total fisik")} {FmtBytes(m.RamBytes)}" : null;
        _compList.Children.Add(MakeHardwareItem("\uE964", UI.TabIcon("usage"), SoftMemBg, L.T("Memori"), ramVal, ramSub));

        for (int i = 0; i < m.Gpus.Count; i++)
        {
            string title = m.Gpus.Count == 1 ? "GPU" : $"GPU {i + 1}";
            _compList.Children.Add(MakeHardwareItem("\uE7F4", UI.TabIcon("music"), SoftGpuBg, title, m.Gpus[i], null));
        }

        foreach (var d in m.Disks)
        {
            string cap = d.Bytes > 0 ? $"{d.Bytes / 1073741824.0:0} GB" : "";
            string sub = string.Join(" · ", new[] { d.Kind, cap, d.Letters }.Where(s => !string.IsNullOrEmpty(s)));
            _compList.Children.Add(MakeHardwareItem("\uEDA2", UI.Warn, SoftDiskBg, L.T("Disk"), string.IsNullOrEmpty(d.Model) ? d.Letters : d.Model, sub));
        }

        foreach (var n in m.Nics)
            AddNicComponentItem(n, "Jaringan");

        _compList.Children.Add(MakeHardwareItem("\uE770", UI.Info, SoftOsBg, L.T("Versi Windows"), m.Os, null));

        int vGpuCount = m.VirtualGpus?.Count ?? 0;
        int vNicCount = m.VirtualNics?.Count ?? 0;
        if (vGpuCount > 0 || vNicCount > 0)
        {
            var secLbl = UI.T("Perangkat virtual", 11, UI.Dim, true);
            secLbl.Margin = new Thickness(2, 6, 0, 8);
            _compList.Children.Add(secLbl);

            if (vGpuCount > 0)
            {
                foreach (var g in m.VirtualGpus)
                    _compList.Children.Add(MakeHardwareItem("\uE7F4", UI.TabIcon("music"), SoftGpuBg, "Tampilan virtual", g, null));
            }

            if (vNicCount > 0)
            {
                foreach (var n in m.VirtualNics)
                    AddNicComponentItem(n, "Jaringan virtual");
            }
        }
    }

    void AddNicComponentItem(NicSpec n, string fallbackCategory)
    {
        string spd = n.BitsPerSec > 0 ? $"{n.BitsPerSec / 1_000_000.0:0} Mbps" : "";
        string addr = string.IsNullOrEmpty(n.Address) ? "" : (_privacyMode ? MaskIp(n.Address) : n.Address);
        string kind = n.Wireless ? "Wi-Fi" : "Ethernet";
        string name = string.IsNullOrEmpty(n.Name) ? L.T(fallbackCategory) : n.Name;
        string sub = string.Join(" · ", new[] { string.IsNullOrEmpty(n.Adapter) ? kind : n.Adapter, spd, addr }.Where(s => !string.IsNullOrEmpty(s)));
        _compList.Children.Add(MakeHardwareItem("\uE968", UI.Good, SoftNetBg, L.T(fallbackCategory), name, sub));
    }
}