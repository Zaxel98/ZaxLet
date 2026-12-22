using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ZaxLet;

/// <summary>Three-second full-screen HUD when the CPU or GPU reaches 90 °C. Clicks and keys pass through it.</summary>
sealed class OverheatWindow : Window
{
    const double Seconds = 3, Alpha = 0.7;   // 70%: the screen underneath still shows through
    static OverheatWindow _open;

    readonly OverheatHud _hud;
    readonly Stopwatch _clock = new();
    IntPtr _h;
    bool _done;

    public static void Flash()
    {
        _open?.Close();
        // ZaxLet draws on the CPU (App.OnStartup, to save memory); a whole screen at 30 pictures a second needs the GPU, for these seconds only
        RenderOptions.ProcessRenderMode = RenderMode.Default;
        _open = new OverheatWindow();
        _open.Show();
    }

    OverheatWindow()
    {
        Title = "ZaxLet overheat";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        // NOT AllowsTransparency: per-pixel transparency makes WPF draw the whole screen on the CPU every frame (it stuttered).
        // The window is opaque and drawn by the GPU; SetLayeredWindowAttributes fades it as a whole.
        Background = Brushes.Black;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        Content = _hud = new OverheatHud { Seed = Environment.TickCount & 0x3FF };

        bool move = SystemParameters.ClientAreaAnimation;
        if (move) _hud.Time = 0;
        EventHandler frame = (_, _) =>
        {
            if (!_clock.IsRunning) return;
            double s = _clock.Elapsed.TotalSeconds;
            if (s >= Seconds) { Close(); return; }
            if (!move) return;   // Windows animations off: no motion, only the readings change
            Fade(Math.Min(1, Math.Min(s / 0.15, (Seconds - s) / 0.35)));
            if (s - _hud.Time < 0.03) return;   // about 30 pictures a second is enough
            _hud.Time = s;
            _hud.InvalidateVisual();
        };
        CompositionTarget.Rendering += frame;
        ContentRendered += (_, _) => _clock.Start();   // the first picture is the slow one: do not spend the three seconds on it
        Closed += (_, _) => { _done = true; CompositionTarget.Rendering -= frame; if (_open == this) { _open = null; RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; } };
        _ = Feed(move);
    }

    /// <summary>Real readings while the screen is up: load, RAM and network often, temperatures and processes less so.</summary>
    async Task Feed(bool move)
    {
        try
        {
            using var mon = new SysMon();
            await Task.Run(mon.Sample);   // CPU and network are differences, so the first call only sets the baseline
            Task slow = Task.Run(mon.SampleSlowAsync);
            try
            {
                for (int i = 1; !_done; i++)
                {
                    await Task.Delay(120);
                    await Task.Run(mon.Sample);
                    if (i % 7 == 0 && slow.IsCompleted) slow = Task.Run(mon.SampleTempsAsync);
                    if (_done) break;
                    _hud.Push(HudData.From(mon));
                    if (!move) _hud.InvalidateVisual();
                }
            }
            finally
            {
                try { await slow; } catch { }
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // WPF strips the layered style from a window it draws itself (seen: no fade, clicks not passing). A subclass runs around
    // WPF's own handler, so it has the last word on the style while it is being changed.
    delegate IntPtr SubclassProc(IntPtr h, uint msg, IntPtr w, IntPtr l, UIntPtr id, UIntPtr data);
    static readonly SubclassProc KeepLayered = (h, msg, w, l, _, _) =>
    {
        var result = DefSubclassProc(h, msg, w, l);
        if (msg == 0x7C && unchecked((int)w.ToInt64()) == Native.GWL_EXSTYLE) Marshal.WriteInt32(l, 4, Marshal.ReadInt32(l, 4) | 0x80000);   // WM_STYLECHANGING: styleNew
        return result;
    };
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(IntPtr h, SubclassProc proc, UIntPtr id, UIntPtr data);
    [DllImport("comctl32.dll")] static extern IntPtr DefSubclassProc(IntPtr h, uint msg, IntPtr w, IntPtr l);

    void Fade(double part) => Native.SetLayeredWindowAttributes(_h, 0, (byte)(255 * Alpha * Math.Clamp(part, 0, 1)), 2);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _h = new WindowInteropHelper(this).Handle;
        SetWindowSubclass(_h, KeepLayered, 1, 0);
        // 0x80000 layered, 0x20 click-through, 0x08000000 never takes focus: a game underneath keeps its input
        Native.SetWindowLong(_h, Native.GWL_EXSTYLE, Native.GetWindowLong(_h, Native.GWL_EXSTYLE) | 0x80000 | 0x20 | 0x08000000 | Native.WS_EX_TOOLWINDOW);
        Fade(SystemParameters.ClientAreaAnimation ? 0 : 1);
    }
}

/// <summary>One reading of the machine. Null = this PC has no such sensor.</summary>
sealed record HudData(double Cpu, double? CpuTemp, double? Gpu, double? GpuTemp, double? GpuWatt, double Ram, double DownKb, double UpKb,
    double? Battery, double[] Cores, (string Name, long Bytes)[] Top)
{
    public static HudData From(SysMon m) => new(m.Cpu, m.CpuTemp, m.GpuUtil, m.GpuTemp, m.GpuPower, m.MemPct, m.NetDownKb, m.NetUpKb,
        m.BatPct < 0 ? null : m.BatPct, m.Cores, m.Top.Take(12).Select(t => (t.Name, t.Bytes)).ToArray());
}

/// <summary>
/// The cockpit screen, drawn on a 1000 × 636 grid and stretched over whatever size it gets.
/// Each part pops in at its own moment, drawn again for every run from <see cref="Seed"/>, so no two alarms look alike.
/// </summary>
sealed class OverheatHud : FrameworkElement
{
    public double Time = 10;   // seconds since shown; the default has everything in place
    public int Seed = 1;
    readonly List<HudData> _log = new();
    public void Push(HudData d) => _log.Add(d);

    static readonly Brush Back = Fill(0xFF110403), Panel = Fill(0x55280906), Bezel = Fill(0xF02A0705), BezelLit = Fill(0xFF5A0F0A);
    static readonly Brush Red = Fill(0xFFFF2B1F), Glow = Fill(0x40FF2B1F), Dim = Fill(0x66FF2B1F), Text = Fill(0xFFE8C9B4), Faint = Fill(0x99B8AB8C);
    static readonly Pen Line = Stroke(0x88A89C74, 1.6), Thin = Stroke(0x44A89C74, 1), RedLine = Stroke(0xCCFF2B1F, 2), Grid = Stroke(0x14FF6A4A, 1);
    static readonly Pen Ring = Frozen(new Pen(Dim, 14)), RingLit = Frozen(new Pen(Red, 14)), Fan = Frozen(new Pen(Dim, 13)), FanLit = Frozen(new Pen(Red, 13));
    static readonly Typeface Face = new(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Condensed);
    // the fading warning box in eight frozen steps: an opacity layer per box was the costly way
    static readonly (Brush Fill, Pen Edge)[] Warn = Enumerable.Range(1, 8).Select(i => ((Brush)Fill((uint)(0x40 * i / 8) << 24 | 0xFF2B1F), Stroke((uint)(0xCC * i / 8) << 24 | 0xFF2B1F, 2))).ToArray();
    static readonly Brush Vignette = Frozen(new RadialGradientBrush(Color.FromArgb(70, 255, 40, 20), Color.FromArgb(0, 255, 40, 20)) { RadiusX = 0.6, RadiusY = 0.6 });
    static Drawing _still;   // bezel and grid never change: recorded once
    static readonly Drawing Scan = Scanlines();

    readonly Dictionary<(string, double, Brush), FormattedText> _words = new();
    double _dpi = 1;

    HudData Now => _log.Count > 0 ? _log[^1] : null;

    protected override void OnRender(DrawingContext dc)
    {
        _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.PushTransform(new ScaleTransform(ActualWidth / 1000, ActualHeight / 636));
        int frame = (int)(Time * 12);
        double pulse = 0.5 + 0.5 * Math.Sin(Time * Math.PI * 2);   // one beat a second: well under the three-flashes limit

        dc.DrawDrawing(_still ??= Still());
        Waveform(dc, frame);
        if (Time >= 0.1)
        {
            Say(dc, "THERMAL CONTROL // UNIT 01", 62, 76, 14, Faint);
            Say(dc, "CORE MONITOR", 812, 76, 14, Faint);
        }
        Groups(dc);
        Brackets(dc);
        Hexes(dc, pulse);
        CentreText(dc);
        Buttons(dc, pulse);
        Gauge(dc);
        Keys(dc);
        Histograms(dc);
        dc.DrawDrawing(Scan);
        dc.Pop();
    }

    static Drawing Still()
    {
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawRectangle(Back, null, new Rect(0, 0, 1000, 636));
            dc.DrawRectangle(Vignette, null, new Rect(0, 0, 1000, 636));
            foreach (var half in new[] { 1.0, -1.0 })   // the right side mirrors the left one
            {
                if (half < 0) dc.PushTransform(new ScaleTransform(-1, 1, 500, 0));
                Path(dc, "M0,0 L178,0 140,30 70,46 34,90 26,210 0,238 Z", Bezel, RedLine);
                Path(dc, "M14,12 L120,12 96,26 46,40 22,76 14,70 Z", BezelLit, null);
                Path(dc, "M0,330 L24,350 24,500 62,570 62,612 0,636 Z", Bezel, RedLine);
                dc.DrawEllipse(BezelLit, RedLine, new Point(38, 548), 22, 22);
                dc.DrawEllipse(Bezel, Line, new Point(38, 548), 10, 10);
                if (half < 0) dc.Pop();
            }
            Path(dc, "M178,0 L822,0 800,28 640,28 624,42 376,42 360,28 200,28 Z", Bezel, RedLine);
            Path(dc, "M62,612 L300,612 330,622 670,622 700,612 938,612 938,636 62,636 Z", Bezel, RedLine);
            Path(dc, "M62,64 L300,64 322,50 678,50 700,64 938,64 964,92 964,576 940,604 60,604 36,576 36,92 Z", Panel, Line);
            Path(dc, "M70,72 L304,72 326,58 674,58 696,72 930,72 954,98 954,570 934,596 66,596 46,570 46,98 Z", null, Thin);
            for (int x = 80; x < 960; x += 40) dc.DrawLine(Grid, new Point(x, 68), new Point(x, 596));
            for (int y = 100; y < 596; y += 40) dc.DrawLine(Grid, new Point(38, y), new Point(962, y));
        }
        g.Freeze();
        return g;
    }

    /// <summary>The moment part <paramref name="part"/> arrives, somewhere between the two.</summary>
    double At(int part, double from, double to) => from + (to - from) * Noise(part, Seed);

    /// <summary>0 at that moment, 1 <paramref name="span"/> seconds later.</summary>
    double Grow(double at, double span) => Math.Clamp((Time - at) / span, 0, 1);

    /// <summary>
    /// False until the part's moment. Then it drops in from a little too large, with a red box that fades like one alert
    /// among many. Draw the part, then dc.Pop().
    /// </summary>
    bool Pop(DrawingContext dc, double at, Rect box, bool alert = false, bool tag = false)
    {
        double age = Time - at;
        if (age < 0) return false;
        if (alert && age < 0.45)
        {
            var (fill, edge) = Warn[Math.Min(7, (int)(8 * (1 - age / 0.45)))];
            double grow = 4 + 10 * (1 - Grow(at, 0.16));
            var frame = Rect.Inflate(box, grow, grow);
            dc.DrawRectangle(fill, edge, frame);
            if (tag && age < 0.3)
            {
                dc.DrawRectangle(Red, null, new Rect(frame.X, frame.Y - 15, 66, 15));
                Say(dc, "! WARNING", frame.X + 33, frame.Y - 15, 11, Brushes.White, centre: true);
            }
        }
        double scale = 1 + 0.25 * (1 - Grow(at, 0.16));
        dc.PushTransform(new ScaleTransform(scale, scale, box.X + box.Width / 2, box.Y + box.Height / 2));
        return true;
    }

    void Waveform(DrawingContext dc, int frame)
    {
        // its height follows the CPU load
        double height = 24 + 60 * (Now?.Cpu ?? 0.3);
        var last = new Point(384, 112);
        for (int i = 1; i <= 80 * Grow(0.1, 0.6); i++)
        {
            double swell = Math.Sin(i / 80.0 * Math.PI);
            var next = new Point(384 + i * 2.9, 112 + (Noise(i + Seed, frame) - 0.5) * height * swell);
            dc.DrawLine(RedLine, last, next);
            last = next;
        }
        dc.DrawLine(Thin, new Point(330, 112), new Point(670, 112));
    }

    /// <summary>Eight measurements, four on each side. A group's bars are its last four readings, newest on top.</summary>
    void Groups(DrawingContext dc)
    {
        double down = Math.Max(100, _log.Select(d => d.DownKb).DefaultIfEmpty().Max()), up = Math.Max(100, _log.Select(d => d.UpKb).DefaultIfEmpty().Max());
        (string Name, Func<HudData, double?> Value, double Full, Func<double, string> Show)[] groups =
        {
            ("CPU LOAD", d => d.Cpu, 1, Percent), ("CPU TEMP", d => d.CpuTemp, 100, Degrees),
            ("RAM", d => d.Ram, 1, Percent), ("NET DOWN", d => d.DownKb, down, Speed),
            ("GPU LOAD", d => d.Gpu, 1, Percent), ("GPU TEMP", d => d.GpuTemp, 100, Degrees),
            ("GPU POWER", d => d.GpuWatt, 100, v => Math.Round(v) + " W"), ("NET UP", d => d.UpKb, up, Speed),
        };
        int[] y = { 138, 226, 310, 388, 134, 250, 322, 390 };
        for (int n = 0; n < groups.Length; n++)
        {
            var g = groups[n];
            double x = n < 4 ? 62 : 822, top = y[n], at = At(10 + n, 0.2, 1.6);
            if (!Pop(dc, at, new Rect(x - 6, top - 18, 120, 70), alert: true, tag: true)) continue;
            Say(dc, g.Name, x, top - 17, 11, Faint);
            var now = Now == null ? null : g.Value(Now);
            Say(dc, now is { } v ? g.Show(v) : "--", x + 108, top - 18, 12, Text, right: true);
            dc.DrawLine(Thin, new Point(x - 6, top - 3), new Point(x + 112, top - 3));
            for (int i = 0; i < 4; i++)
            {
                int k = _log.Count - 1 - i * 3;
                double share = k >= 0 && g.Value(_log[k]) is { } r ? Math.Clamp(r / g.Full, 0, 1) : 0;
                var bar = new Rect(x, top + i * 13, Math.Max(3, 108 * share * Grow(at + i * 0.07, 0.25)), 8);
                dc.DrawRectangle(Glow, null, Rect.Inflate(bar, 4, 4));
                dc.DrawRectangle(i == 3 ? Dim : Red, null, bar);
            }
            dc.Pop();
        }
    }

    static string Percent(double v) => Math.Round(v * 100) + "%";
    static string Degrees(double v) => Math.Round(v) + "°C";
    static string Speed(double kb) => kb >= 1024 ? (kb / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " MB/s" : Math.Round(kb) + " KB/s";

    void Brackets(DrawingContext dc)
    {
        if (!Pop(dc, At(20, 0.2, 0.9), new Rect(158, 132, 70, 338))) return;
        Path(dc, "M226,132 C160,190 158,420 230,470", null, Line);
        Path(dc, "M214,148 C166,210 166,390 216,452", null, Thin);
        Path(dc, "M560,150 C600,210 604,350 566,420", null, Thin);
        foreach (var y in new[] { 190, 300, 408 })
        {
            dc.DrawEllipse(null, Line, new Point(186, y), 9, 9);
            dc.DrawEllipse(Dim, null, new Point(186, y), 3.5, 3.5);
        }
        dc.Pop();
    }

    void Hexes(DrawingContext dc, double pulse)
    {
        var d = Now;
        (double X, double Y, string Label, string Value, bool Hot)[] cells =
        {
            (264, 228, "CPU", d == null ? "--" : Percent(d.Cpu), d?.CpuTemp >= 90),
            (333, 228, "GPU", d?.Gpu is { } g ? Percent(g) : "--", d?.GpuTemp >= 90),
            (402, 228, "RAM", d == null ? "--" : Percent(d.Ram), false),
            (298.5, 288, "BAT", d?.Battery is { } b ? Percent(b) : "--", false),
            (367.5, 288, "NET", d == null ? "--" : Speed(d.DownKb + d.UpKb), false),
        };
        for (int n = 0; n < cells.Length; n++)
        {
            var c = cells[n];
            if (!Pop(dc, At(30 + n, 0.25, 1.3), new Rect(c.X - 34, c.Y - 39, 68, 78), alert: true, tag: c.Hot)) continue;
            var hex = new StreamGeometry();
            using (var ctx = hex.Open())
                for (int i = 0; i < 6; i++)
                {
                    double a = Math.PI / 3 * i - Math.PI / 2;
                    var p = new Point(c.X + 39 * Math.Cos(a), c.Y + 39 * Math.Sin(a));
                    if (i == 0) ctx.BeginFigure(p, true, true); else ctx.LineTo(p, true, false);
                }
            dc.DrawGeometry(Panel, Line, hex);
            if (c.Hot)
            {
                dc.PushOpacity(0.45 + 0.55 * pulse);
                dc.DrawGeometry(Red, null, hex);
                dc.Pop();
            }
            Say(dc, c.Label, c.X, c.Y - 19, 19, c.Hot ? Brushes.White : Text, centre: true);
            Say(dc, c.Value, c.X, c.Y + 3, 13, c.Hot ? Brushes.White : Faint, centre: true);
            dc.Pop();
        }
    }

    void CentreText(DrawingContext dc)
    {
        string[] lines =
        {
            "core temperature has reached", "the limit of this unit.", "output may be reduced to", "protect the hardware.", "",
            "check that the vents are clear,", "lift the rear of the laptop,", "or close the heaviest task.",
        };
        for (int i = 0; i < lines.Length; i++)   // typed out line after line
            Say(dc, lines[i][..(int)(lines[i].Length * Grow(0.45 + i * 0.16, 0.2))], 500, 152 + i * 17, 13, Text, centre: true);
    }

    void Buttons(DrawingContext dc, double pulse)
    {
        string T(double? v) => v is { } c ? Degrees(c) : "--";
        (string Label, double Y, double At)[] buttons =
        {
            ("OVERHEAT", 312, 0.12), ("CPU  " + T(Now?.CpuTemp), 356, At(41, 0.45, 0.9)), ("GPU  " + T(Now?.GpuTemp), 390, At(42, 0.85, 1.4)),
        };
        for (int i = 0; i < buttons.Length; i++)
        {
            var r = i == 0 ? new Rect(428, buttons[i].Y, 144, 32) : new Rect(440, buttons[i].Y, 120, 25);
            if (!Pop(dc, buttons[i].At, r, alert: true)) continue;
            dc.DrawRoundedRectangle(Glow, null, Rect.Inflate(r, 5, 5), 16, 16);
            dc.DrawRoundedRectangle(i == 0 ? BezelLit : Panel, RedLine, r, 12, 12);
            if (i == 0)
            {
                dc.PushOpacity(pulse * 0.7);
                dc.DrawRoundedRectangle(Red, null, r, 12, 12);
                dc.Pop();
            }
            Say(dc, buttons[i].Label, 500, r.Y + (i == 0 ? 5 : 4), i == 0 ? 19 : 15, Brushes.White, centre: true);
            dc.Pop();
        }
    }

    void Gauge(DrawingContext dc)
    {
        var c = new Point(694, 210);
        double at = At(50, 0.2, 0.7);
        if (Pop(dc, at, new Rect(c.X - 112, c.Y - 112, 224, 224), alert: true, tag: true))
        {
            dc.DrawEllipse(null, Line, c, 100, 100);
            dc.DrawEllipse(null, Thin, c, 112, 112);
            dc.DrawEllipse(null, Ring, c, 78, 78);
            for (int i = 0; i < 3; i++) Arc(dc, c, 78, i * 120 + Time * 60, 1 + 61 * Grow(at, 0.7), RingLit);
            dc.DrawEllipse(null, Line, c, 56, 56);
            dc.DrawEllipse(Glow, null, c, 50, 50);
            dc.DrawEllipse(BezelLit, RedLine, c, 36, 36);
            double hot = Math.Max(Now?.CpuTemp ?? 0, Now?.GpuTemp ?? 0) * (0.55 + 0.45 * Grow(at, 0.9));   // the reading climbs to what was measured
            Say(dc, hot > 0 ? Math.Round(hot) + "°" : "--", c.X, c.Y - 18, 30, Brushes.White, centre: true);
            dc.DrawLine(Line, new Point(c.X - 140, c.Y), new Point(c.X - 112, c.Y));
            dc.DrawLine(Line, new Point(c.X + 100, c.Y), new Point(c.X + 132, c.Y));
            dc.Pop();
        }
        for (int i = 0; i < 3; i++)   // the fan of segments under the gauge
            for (int k = 0; k < 4; k++)
            {
                if (Time < At(60 + i * 4 + k, 0.5, 1.8)) continue;
                Arc(dc, c, 132 + i * 24, 55 + k * 17, 13, i == 1 && k < 3 ? FanLit : Fan);
            }
    }

    /// <summary>Two key banks, one key per logical processor (repeating): a key lights while its core is more than half busy.</summary>
    void Keys(DrawingContext dc)
    {
        (double X, double Y, int Count)[] rows = { (384, 436, 3), (348, 468, 4), (312, 500, 5), (512, 436, 3), (512, 468, 4), (512, 500, 5) };
        var cores = Now?.Cores ?? Array.Empty<double>();
        int key = 0;
        for (int n = 0; n < rows.Length; n++)
            for (int i = 0; i < rows[n].Count; i++, key++)
            {
                var r = new Rect(rows[n].X + i * 36, rows[n].Y, 33, 25);
                if (!Pop(dc, At(100 + key, 0.4, 1.9), r, alert: true)) continue;
                int core = cores.Length > 0 ? key % cores.Length : key;
                bool lit = cores.Length > 0 && cores[core] > 0.5;
                dc.DrawRectangle(lit ? Red : Panel, Line, r);
                Say(dc, "C" + (core + 1), r.X + 16.5, r.Y + 4, 13, lit ? Brushes.White : Text, centre: true);
                dc.Pop();
            }
    }

    /// <summary>Bottom row: every core's load now, CPU and GPU load over the seconds on screen, and the biggest RAM users.</summary>
    void Histograms(DrawingContext dc)
    {
        var top = Now?.Top ?? Array.Empty<(string Name, long Bytes)>();
        double most = top.Select(t => (double)t.Bytes).DefaultIfEmpty(1).Max();
        var cores = Now?.Cores ?? Array.Empty<double>();
        (double From, double To, double Height, string Name, double[] Values, int Slots)[] groups =
        {
            (70, 300, 88, "CPU CORES", cores, cores.Length),
            (312, 480, 34, "CPU HISTORY", _log.Select(d => d.Cpu).ToArray(), 24),
            (520, 690, 34, "GPU HISTORY", _log.Select(d => d.Gpu ?? 0).ToArray(), 24),
            (702, 930, 88, top.Length > 0 ? "RAM  " + top[0].Name.ToUpperInvariant() : "TOP PROCESSES", top.Select(t => t.Bytes / most).ToArray(), 12),
        };
        for (int n = 0; n < groups.Length; n++)
        {
            var g = groups[n];
            double at = At(80 + n, 0.25, 1.4);
            if (!Pop(dc, at, new Rect(g.From, 576 - g.Height - 4, g.To - g.From, g.Height + 8), alert: true, tag: true)) continue;
            double step = (g.To - g.From) / Math.Max(1, g.Slots);
            var shown = g.Values.Skip(Math.Max(0, g.Values.Length - g.Slots)).ToArray();
            for (int i = 0; i < shown.Length; i++)   // bars rise one after the other, left to right
            {
                double h = Math.Max(2, g.Height * Math.Clamp(shown[i], 0, 1) * Grow(at + i * 0.015, 0.2));
                dc.DrawRectangle(Glow, null, new Rect(g.From + i * step - 1.5, 576 - h - 2, step - 0.5, h + 4));
                dc.DrawRectangle(Red, null, new Rect(g.From + i * step, 576 - h, Math.Max(2, step - 3), h));
            }
            dc.DrawLine(Line, new Point(g.From, 579), new Point(g.To - 2, 579));
            Say(dc, g.Name, g.From + 2, 581, 11, Faint);
            dc.Pop();
        }
    }

    static void Arc(DrawingContext dc, Point c, double r, double from, double sweep, Pen pen)
    {
        Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(from), false, false);
            ctx.ArcTo(At(from + sweep), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, pen, g);
    }

    static readonly Dictionary<string, Geometry> Shapes = new();

    static void Path(DrawingContext dc, string data, Brush fill, Pen pen)
    {
        if (!Shapes.TryGetValue(data, out var g)) Shapes[data] = g = Geometry.Parse(data);
        dc.DrawGeometry(fill, pen, g);
    }

    void Say(DrawingContext dc, string s, double x, double y, double size, Brush ink, bool centre = false, bool right = false)
    {
        if (!_words.TryGetValue((s, size, ink), out var t))   // laying text out is the slow part, and most words repeat
            _words[(s, size, ink)] = t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, ink, _dpi);
        dc.DrawText(t, new Point(centre ? x - t.Width / 2 : right ? x - t.Width : x, y));
    }

    /// <summary>0..1, the same for the same pair, so a still frame and the UI test always look alike.</summary>
    static double Noise(int i, int frame)
    {
        double v = Math.Sin(i * 12.9898 + frame * 78.233) * 43758.5453;
        return v - Math.Floor(v);
    }

    static Drawing Scanlines()
    {
        var g = new GeometryGroup();
        for (double y = 0; y < 636; y += 4) g.Children.Add(new RectangleGeometry(new Rect(0, y, 1000, 1.4)));
        return Frozen(new GeometryDrawing(Fill(0x3A000000), null, g));
    }

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    static SolidColorBrush Fill(uint argb) =>
        Frozen(new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)));

    static Pen Stroke(uint argb, double thickness) => Frozen(new Pen(Fill(argb), thickness));
}
