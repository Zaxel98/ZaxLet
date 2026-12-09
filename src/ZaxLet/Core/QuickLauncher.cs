using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ZaxLet;

/// <summary>Searches Start Menu apps, ZaxLet Toolbox tools, and built-in web apps for QuickWindow.</summary>
public static class QuickLauncher
{
    public sealed record LaunchItem(string Kind, string Name, string Sub, Action Run);

    static List<(string Name, string Path)> _apps;
    static readonly object _lk = new();

    static List<(string Name, string Path)> Apps()
    {
        lock (_lk)
        {
            if (_apps != null) return _apps;
            var list = new List<(string Name, string Path)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            })
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                    {
                        var n = Path.GetFileNameWithoutExtension(f);
                        if (string.IsNullOrWhiteSpace(n) || n.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)
                            || n.Contains("Help", StringComparison.OrdinalIgnoreCase) || !seen.Add(n)) continue;
                        list.Add((n, f));
                    }
                }
                catch { }
            }
            return _apps = list;
        }
    }

    public static List<LaunchItem> Search(string query, int max = 6)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0) return new();

        var scored = new List<(int Score, LaunchItem Item)>();
        void TryAdd(string kind, string name, string sub, Action run)
        {
            int idx = name.IndexOf(q, StringComparison.OrdinalIgnoreCase);
            int subIdx = idx < 0 && sub != null ? sub.IndexOf(q, StringComparison.OrdinalIgnoreCase) : -1;
            if (idx < 0 && subIdx < 0) return;
            int score = idx == 0 ? 0 : idx > 0 ? 1 : 2;
            scored.Add((score, new LaunchItem(kind, name, sub, run)));
        }

        TryAdd("Web", "WhatsApp Web", "Komunikasi WebView2", () => WebPlayer.Open("whatsapp"));
        TryAdd("Web", "YouTube", "Media WebView2", () => WebPlayer.Open("youtube"));
        TryAdd("Web", "Spotify", "Media WebView2", () => WebPlayer.Open("spotify"));

        foreach (var t in ToolCatalog.All)
        {
            var tool = t;
            TryAdd("Alat", tool.Name, tool.Cat + " · " + tool.Hint, () =>
            {
                if (tool.Launch != null) tool.Launch();
                else ToolboxWindow.ShowIt(tool.Id);
            });
        }

        foreach (var (name, path) in Apps())
        {
            var p = path;
            TryAdd("App", name, "Aplikasi", () => { try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); } catch { } });
        }

        return scored.OrderBy(x => x.Score).ThenBy(x => x.Item.Name.Length).Take(max).Select(x => x.Item).ToList();
    }
}
