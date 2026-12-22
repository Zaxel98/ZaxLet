using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZaxLet;

/// <summary>
/// UI test tool (<c>ZaxLet.exe --ui-test</c>): renders every Settings page and every guide step to PNG without showing any window,
/// and logs any exceptions thrown while building pages. Output goes to %ZAXLET_UI_OUT% (or the data\ui folder).
/// </summary>
public static partial class UiTest
{
    static partial void ExtraShots(Action<FrameworkElement, string, double, double> shot, System.Text.StringBuilder log, System.Collections.Generic.List<WorkerRow> workers);

    public static void Run()
    {
        var dir = Environment.GetEnvironmentVariable("ZAXLET_UI_OUT") is { Length: > 0 } d ? d : Path.Combine(Settings.Dir, "ui");
        Directory.CreateDirectory(dir);
        if (Settings.Cur.Lang == "en")   // English shots use English number and time formats
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = new("en-US");
        var log = new StringBuilder();
        SettingsView._hpGuideShown = true;   // do not open the guide window during tests

        void Shot(FrameworkElement content, string name, double w, double h)
        {
            var host = new Border { Background = Brushes.Black, Width = w, Height = h, Padding = new Thickness(14), Child = content };
            host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(Path.Combine(dir, name + ".png")); enc.Save(fs);
        }

        foreach (var at in new[] { 0.5, 1.1, 10 })   // 0.5 and 1.1: parts still popping in
        {
            var hud = new OverheatHud { Time = at };
            for (int i = 0; i < 24; i++)   // made-up readings, only for this picture
                hud.Push(new HudData(0.3 + 0.02 * i, 92, 0.6 - 0.02 * i, 74, 41, 0.63, 900 + 40 * i, 120, 0.8,
                    Enumerable.Range(0, 16).Select(c => c % 3 == 0 ? 0.8 : 0.25).ToArray(), new[] { ("chrome", 900L), ("code", 600L), ("zaxlet", 200L) }));
            Shot(hud, at == 10 ? "overheat" : $"overheat-{at * 1000:0}ms", 1600, 1000);
        }

        foreach (var adv in new[] { false, true })
        {
            Settings.Cur.Advanced = adv;
            foreach (var (page, _, _) in SettingsView.Pages)
            {
                try
                {
                    SettingsView.StartPage = page;
                    var v = new SettingsView();
                    v.OnShow();
                    Shot(v, $"settings-{page}{(adv ? "-lanjutan" : "")}", 560, adv ? 1500 : 1100);
                    v.OnHide();
                    log.AppendLine($"ok settings {page} adv={adv}");
                }
                catch (Exception ex) { log.AppendLine($"GAGAL settings {page} adv={adv}: {ex}"); }
            }
        }

        // frequently changing tabs: rendered as-is
        if (Environment.GetEnvironmentVariable("ZAXLET_UI_KEEP") != "1")   // ZAXLET_UI_KEEP=1: use data folder contents (copy), not samples
        {
            ClipboardHistory.Items.Clear();
            ClipboardHistory.Items.Add(new ClipboardHistory.Item { Text = "git status && dotnet test --no-restore", At = DateTime.Now.AddMinutes(-2), Pinned = true });
            ClipboardHistory.Items.Add(new ClipboardHistory.Item { Text = "A very long sample clipboard entry, used to check that the Clipboard tab trims the line with an ellipsis instead of running into the pin and delete buttons on the right.", At = DateTime.Now.AddMinutes(-5) });
            ClipboardHistory.Items.Add(new ClipboardHistory.Item { Text = "https://example.com/docs/zaxlet/release-notes", At = DateTime.Now.AddMinutes(-12) });
            ClipboardHistory.Items.Add(new ClipboardHistory.Item { Text = "var x = UI.Tok(245_800_000);", At = DateTime.Now.AddMinutes(-25) });
            ClipboardHistory.Items.Add(new ClipboardHistory.Item { Text = "Afternoon meeting notes: check AI quota and the release schedule", At = DateTime.Now.AddMinutes(-40) });
        }
        bool prevClip = Settings.Cur.ClipboardOn;
        Settings.Cur.ClipboardOn = true;
        foreach (var (name, make) in new (string, Func<TabView>)[]
        {
            ("timer", () => new TimerView()), ("shelf", () => { Settings.Cur.ShelfClip = false; return new ShelfView(); }),
            ("water", () => new WaterView()), ("music", () => new MusicView()), ("ctrl", () => new ControlView()),
            ("usage", () => new UsageView()), ("monitor", () => MonitorView.Preview()), ("today", () => new CalendarView()),
            ("prayer", () => new PrayerView()), ("comm", () => new AppsView()), ("clipboard", () => { Settings.Cur.ShelfClip = true; return new ShelfView(); }),
            ("capture", () => new ToolsView()),
        })
        {
            try { var v = make(); v.OnShow(); Shot(v, "tab-" + name, 660, 262); v.OnHide(); log.AppendLine("ok tab " + name); }
            catch (Exception ex) { log.AppendLine($"GAGAL tab {name}: {ex}"); }
        }
        Settings.Cur.ClipboardOn = prevClip;

        try
        {
            var prevSlot1 = Settings.Cur.Slot1; var prevSlot2 = Settings.Cur.Slot2; var prevCost = Settings.Cur.ShowCost;
            Settings.Cur.Slot1 = "claude"; Settings.Cur.Slot2 = "antigravity";
            Settings.Cur.ShowCost = true;
            var now = DateTimeOffset.Now;
            var claude = new ProviderUsage
            {
                Name = "Claude", Plan = "Max", Source = "api",
                TodayTok = 245_800_000, WeekTok = 892_450_000, MonthTok = 3_400_000_000, TodayCost = 1234.56, WeekCost = 4567.89, MonthCost = 12345.67,
                Windows = new()
                {
                    new QuotaWindow { Label = "5-hour", Pct = 82, Reset = now.AddHours(2).AddMinutes(15) },
                    new QuotaWindow { Label = "Weekly", Pct = 64, Reset = now.AddDays(3).AddHours(10) },
                }
            };
            var agy = new ProviderUsage
            {
                Name = "Antigravity", Plan = "Pro",
                TodayTok = 156_400_000, WeekTok = 780_900_000, MonthTok = 2_900_000_000,
                Windows = new()
                {
                    new QuotaWindow { Label = "Gemini Pro · weekly", Pct = 78, Reset = now.AddDays(2).AddHours(5) },
                    new QuotaWindow { Label = "Gemini Pro · 5h", Pct = 91, Reset = now.AddHours(3).AddMinutes(20) },
                    new QuotaWindow { Label = "Claude · weekly", Pct = 32, Reset = now.AddDays(4).AddHours(1) },
                    new QuotaWindow { Label = "Claude · 5h", Pct = 18, Reset = now.AddHours(4).AddMinutes(10) },
                }
            };
            var aiBig = UsageView.Preview(claude, agy, (prov, w) =>
                prov == "Antigravity" && w.Label == "Gemini Pro · 5h"
                    ? new BurnProjection(true, true, TimeSpan.FromMinutes(45), 18.5)
                    : new BurnProjection(true, false, null, 2.0));
            Shot(aiBig, "tab-ai-big", 660, 262);
            Settings.Cur.Slot1 = prevSlot1; Settings.Cur.Slot2 = prevSlot2; Settings.Cur.ShowCost = prevCost;
            Settings.Cur.EnsureSlots();
            log.AppendLine("ok tab ai-big");

            var n = DateTimeOffset.Now;
            WorkerRow W(string name, string repo, string state, string phase, int minAgo, string title)
                => new(new WorkerInfo(name, repo, state, phase, "", 30, n.AddMinutes(-minAgo), n, 0, System.Array.Empty<string>(), title), state);
            var workers = new System.Collections.Generic.List<WorkerRow>
            {
                W("worker-1", "ZaxLet", "BERJALAN", "coding", 12, "Screen recorder"),
                W("worker-2", "ZaxLet", "SELESAI", "review", 31, "Tools audit"),
            };
            PonytailStats P(int sessions, long tok, double cost) => new() { Sessions = sessions, Tokens = tok, Cost = cost };
            var aiWork = UsageView.PreviewSingle(claude, (P(6, 12_400_000, 8.4), P(31, 61_200_000, 41.2), P(118, 240_000_000, 160.9)), workers);
            Shot(aiWork, "tab-ai-workers", 660, 262);
            log.AppendLine("ok tab ai-workers");
            ExtraShots(Shot, log, workers);
        }
        catch (Exception ex) { log.AppendLine("GAGAL tab ai-big: " + ex); }

        // island-idle.png skipped: Pill lives inside IslandWindow (a real window with dynamic animation/sizing)
        log.AppendLine("skip island-idle: tidak dirender tanpa jendela nyata");

        try
        {
            var t0 = new DateTime(2026, 9, 11, 20, 27, 0);
            var root = @"C:\Users\contoh\Documents";
            var groups = new System.Collections.Generic.List<DupGroup>
            {
                new(713000, "a", new[] { new DupFile(root + @"\House Flipper\Profiles.backup\Profile 1\Backup-2026-09-11-20-27-01-an-extremely-long-file-name.json", 713000, t0), new DupFile(root + @"\House Flipper\Profiles.backup\Profile 1\Backup-2026-09-11-20-26-59.json", 713000, t0), new DupFile(root + @"\catatan.md", 713000, t0) }),
                new(824000, "b", new[] { new DupFile(root + @"\skripsi\bab3.docx", 824000, t0), new DupFile(root + @"\skripsi\salinan\bab3 (1).docx", 824000, t0) }),
            };
            var host = DupWindow.Preview(root, groups);
            host.Width = 680; host.Height = 480;
            host.Measure(new Size(680, 480)); host.Arrange(new Rect(0, 0, 680, 480)); host.UpdateLayout();
            var bmp = new RenderTargetBitmap(680, 480, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(Path.Combine(dir, "dialog-dup.png")); enc.Save(fs);
            log.AppendLine("ok dialog dup");

            foreach (var (cat, _) in ToolCatalog.Categories) Shot(ToolboxWindow.Preview(cat), "tools-" + cat, 1104, 1100);
            Shot(ToolboxWindow.Preview(null), "tools-home", 1104, 760);
            foreach (var id in new[] { "img-watermark", "replace", "rename", "color" }) Shot(ToolboxWindow.Preview(null, id), "tool-" + id, 1104, 760);
            log.AppendLine("ok tools window");
        }
        catch (Exception ex) { log.AppendLine("GAGAL dialog dup: " + ex); }

        try
        {
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(ToolFiles).TypeHandle);   // PDFsharp font setup
            var tmp = Path.Combine(Path.GetTempPath(), "zaxlet-studio-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(tmp);
            void Sample(string file, string title, int pages)
            {
                using var d = new PdfSharp.Pdf.PdfDocument();
                for (int i = 1; i <= pages; i++)
                {
                    var pg = d.AddPage(); pg.Size = PdfSharp.PageSize.A4;
                    using var g = PdfSharp.Drawing.XGraphics.FromPdfPage(pg);
                    g.DrawString(title, new PdfSharp.Drawing.XFont("Arial", 22, PdfSharp.Drawing.XFontStyleEx.Bold), PdfSharp.Drawing.XBrushes.Black, new PdfSharp.Drawing.XPoint(50, 80));
                    for (int k = 0; k < 14; k++) g.DrawRectangle(PdfSharp.Drawing.XBrushes.Gainsboro, 50, 120 + k * 28, k % 3 == 2 ? 300 : 480, 10);
                    g.DrawString("Semester " + i, new PdfSharp.Drawing.XFont("Arial", 14), PdfSharp.Drawing.XBrushes.DimGray, new PdfSharp.Drawing.XPoint(50, 540));
                }
                d.Save(Path.Combine(tmp, file));
            }
            Sample("lembar nilai.pdf", "Lembar nilai", 7);
            Sample("nilai ditandatangani.pdf", "Lembar nilai (TTD)", 1);
            Shot(ToolboxWindow.Preview("PDF", "pdf-studio", new[] { Path.Combine(tmp, "lembar nilai.pdf"), Path.Combine(tmp, "nilai ditandatangani.pdf") }), "tool-pdf-studio", 1120, 740);
            log.AppendLine("ok pdf studio");
        }
        catch (Exception ex) { log.AppendLine("GAGAL pdf studio: " + ex); }

        void Guide(string id,System.Collections.Generic.List<GuideStep> steps)
        {
            for (int i = 0; i < steps.Count; i++)
            {
                try
                {
                    var s = steps[i];
                    var sp = new StackPanel { Width = 470 };
                    sp.Children.Add(UI.T($"Langkah {i + 1} dari {steps.Count}", 11, UI.Faint));
                    sp.Children.Add(new TextBlock { Text = L.T(s.Title), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) });
                    sp.Children.Add(new TextBlock { Text = L.T(s.Body), FontSize = 13, Foreground = UI.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
                    if (s.Build != null) sp.Children.Add(s.Build());
                    s.Tick?.Invoke();
                    Shot(sp, $"panduan-{id}-{i + 1}", 520, 520);
                    log.AppendLine($"ok panduan {id} langkah {i + 1}");
                }
                catch (Exception ex) { log.AppendLine($"GAGAL panduan {id} langkah {i + 1}: {ex}"); }
            }
        }
        Guide("hp", PhoneGuide.Steps());
        Guide("discord", DiscordGuide.Steps());

        lock (L.Misses) File.WriteAllLines(Path.Combine(dir, "missing.txt"), L.Misses);
        File.WriteAllText(Path.Combine(dir, "ui-test.txt"), log.ToString());
    }
}
