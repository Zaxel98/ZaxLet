using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ZaxLet;

/// <summary>Small control builders so tab views can be written in code without per-tab XAML.</summary>
public static partial class UI
{
    public static Brush B(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        b.Freeze();
        return b;
    }

    // Raycast-style dark palette: tiered off-white text, transparent surfaces over black, 1px hairline borders, saturated status colors.
    public static readonly Brush Fg = B("#FFF4F4F6"), Dim = B("#A6FFFFFF"), Faint = B("#8CFFFFFF"),   // 55% white: contrast >= 5:1 on black and >= 5:1 on CardOn
        Card = B("#1FFFFFFF"), CardOn = B("#33FFFFFF"), Hairline = B("#2EFFFFFF"), BadBg = B("#CC9B1C24"),   // Card 12% (chip readable over black), Hairline 18%
        Bad = B("#FFFF6161"), Warn = B("#FFFFC533"), Good = B("#FF59D499"), Info = B("#FF57C1FF"), Track = B("#26FFFFFF");

    // opaque surfaces for regular windows (Settings, Duplicate finder): canvas -> card -> border, Raycast-style neutral tiers
    public static readonly Brush WinBg = B("#FF0D0E10"), WinCard = B("#FF151618"), WinSep = B("#FF242728");

    // Tab palette: one distinct hue per tab key with frozen icon brush and very background tint.
    static readonly System.Collections.Generic.Dictionary<string, (Brush Icon, Brush Tint)> TabPalette = new()
    {
        ["music"] = Hue(0xFB, 0x71, 0x85),
        ["usage"] = Hue(0xA7, 0x8B, 0xFA),
        ["monitor"] = Hue(0x57, 0xC1, 0xFF),
        ["calendar"] = Hue(0xFB, 0xBF, 0x24),
        ["prayer"] = Hue(0x81, 0x8C, 0xF8),
        ["water"] = Hue(0x22, 0xD3, 0xEE),
        ["apps"] = Hue(0x34, 0xD3, 0x99),
        ["ctrl"] = Hue(0x93, 0xC5, 0xFD),
        ["shelf"] = Hue(0xFB, 0x92, 0x3C),
        ["tools"] = Hue(0x2D, 0xD4, 0xBF),
        ["timer"] = Hue(0xF8, 0x71, 0x71),
        ["toolbox"] = Hue(0x60, 0xA5, 0xFA),
        ["settings"] = Hue(0xC4, 0xB5, 0xFD),
    };

    public static (Brush Icon, Brush Tint) Hue(byte r, byte g, byte b) => (Frozen(r, g, b), TintOf(r, g, b));

    // Window background: vertical gradient of the hue, stronger at the top where it shows between the controls.
    public static Brush TintOf(byte r, byte g, byte b)
    {
        static Color At(byte r, byte g, byte b, double f) => Color.FromRgb((byte)(r * f), (byte)(g * f), (byte)(b * f));
        var br = new LinearGradientBrush(At(r, g, b, .26), At(r, g, b, .06), 90);
        br.Freeze();
        return br;
    }

    static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    public static Brush TabIcon(string key) => key != null && TabPalette.TryGetValue(key, out var p) ? p.Icon : Dim;
    public static Brush TabTint(string key) => key != null && TabPalette.TryGetValue(key, out var p) ? p.Tint : Brushes.Black;

    // accent color can be changed from Settings; read when the view is redrawn
    public static Brush Accent { get; private set; } = B("#FF2DD4BF");
    public static Brush AccentBg { get; private set; } = B("#2E2DD4BF");
    public static readonly (string Key, string Label, string Hex)[] Accents =
    {
        ("teal", "Teal", "2DD4BF"), ("blue", "Biru", "60A5FA"), ("purple", "Ungu", "A78BFA"),
        ("pink", "Pink", "F472B6"), ("orange", "Oranye", "FB923C"), ("white", "Putih", "FFFFFF"), ("windows", "Ikut Windows", ""),
    };

    static string WindowsAccent()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int v) return AccentColor.FromAbgr(v);
        }
        catch { }
        return "2DD4BF";   // unreadable: default teal
    }

    public static void SetAccent(string key)
    {
        var hex = key == "windows" ? WindowsAccent() : Array.Find(Accents, a => a.Key == key).Hex ?? "2DD4BF";
        Accent = B("#FF" + hex);
        AccentBg = B("#2E" + hex);
    }

    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static TextBlock T(string s, double size = 13, Brush fg = null, bool bold = false) => new()
    {
        Text = L.T(s), FontSize = size, Foreground = fg ?? Fg,   // all labels go through here: automatic translation if text exists in Strings
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    /// <summary>Text width in DIPs for the UI font (used so idle components have fixed width).</summary>
    public static double TextWidth(string s, double size, FontWeight weight) =>
        new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, 1.0).WidthIncludingTrailingWhitespace;

    public static TextBlock Icon(string glyph, double size = 16, Brush fg = null) => new()
    {
        Text = glyph, FontFamily = glyph.Length > 0 && char.IsSurrogate(glyph[0]) ? new FontFamily("Segoe UI Symbol") : IconFont, FontSize = size, Foreground = fg ?? Fg,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    /// <summary>Button: focusable (Tab), activatable with Enter/Space, and exposed as Button to screen readers (name from AutomationProperties.Name, ToolTip, or its text).</summary>
    sealed class BtnBorder : Border
    {
        public Action Click;
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            public Peer(BtnBorder o) : base(o) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
            protected override string GetClassNameCore() => "Button";
            protected override string GetNameCore()
            {
                var n = base.GetNameCore();
                if (!string.IsNullOrEmpty(n)) return n;
                var o = (BtnBorder)Owner;
                return o.ToolTip as string ?? TextOf(o.Child);
            }
            public override object GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
            public void Invoke() => ((BtnBorder)Owner).Dispatcher.BeginInvoke(((BtnBorder)Owner).Click);

            static string TextOf(DependencyObject d) => d switch
            {
                TextBlock t => t.Text.Length > 0 && t.Text[0] < '' ? t.Text : "",   // icon glyph (Unicode Private Use Area) is not a name
                Panel p => string.Join(" ", p.Children.OfType<DependencyObject>().Select(TextOf).Where(s => s.Length > 0)),
                Decorator x => TextOf(x.Child),
                _ => ""
            };
        }
    }

    static readonly Style FocusRing = MakeFocusRing();
    static Style MakeFocusRing()
    {
        var r = new FrameworkElementFactory(typeof(System.Windows.Shapes.Rectangle));
        r.SetValue(System.Windows.Shapes.Shape.StrokeProperty, Brushes.White);
        r.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.5);
        r.SetValue(System.Windows.Shapes.Rectangle.RadiusXProperty, 8.0);
        r.SetValue(System.Windows.Shapes.Rectangle.RadiusYProperty, 8.0);
        r.SetValue(FrameworkElement.MarginProperty, new Thickness(-2));
        var st = new Style();
        st.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate { VisualTree = r }));
        return st;
    }

    public static Border Btn(UIElement content, Action click, Brush bg = null, double radius = 8, Thickness? pad = null)
    {
        var rest = bg ?? Card;
        var b = new BtnBorder
        {
            Child = content, Background = rest, CornerRadius = new CornerRadius(radius),
            BorderBrush = ReferenceEquals(rest, Card) || ReferenceEquals(rest, CardOn) ? Hairline : Brushes.Transparent, BorderThickness = new Thickness(1),
            Padding = pad ?? new Thickness(10, 6, 10, 6), Cursor = Cursors.Hand,
            Focusable = true, FocusVisualStyle = FocusRing, Click = click
        };
        b.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space) { e.Handled = true; click(); }
        };
        // subtle feedback: dims slightly on hover, shrinks briefly on press
        var sc = new ScaleTransform(1, 1);
        b.RenderTransform = sc;
        b.RenderTransformOrigin = new Point(.5, .5);
        void Scale(double to, int ms)
        {
            var a = new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new System.Windows.Media.Animation.QuadraticEase() };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        // hover: surface steps up one level (text is not dimmed); transparent/colored buttons only dim slightly
        bool canLift = ReferenceEquals(rest, Card) || ReferenceEquals(rest, Brushes.Transparent);
        bool lifted = false;
        b.MouseEnter += (_, _) =>
        {
            if (canLift && ReferenceEquals(b.Background, rest)) { b.Background = CardOn; lifted = true; }
            else b.Opacity = .85;
        };
        b.MouseLeave += (_, _) =>
        {
            if (lifted) { lifted = false; if (ReferenceEquals(b.Background, CardOn)) b.Background = rest; }
            else b.Opacity = 1;
            Scale(1, 140);
        };
        b.PreviewMouseLeftButtonDown += (_, _) => Scale(.93, 70);
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Scale(1, 160); click(); };
        return b;
    }

    public static Border IconBtn(string glyph, Action click, double size = 18, Brush bg = null) =>
        Btn(Icon(glyph, size), click, bg ?? Brushes.Transparent, 999, new Thickness(8));

    public static Grid Cols(params double[] widths)
    {
        var g = new Grid();
        foreach (var w in widths)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(-w, GridUnitType.Star) : w == 0 ? GridLength.Auto : new GridLength(w) });
        return g;
    }

    public static Grid Rows(params double[] heights)
    {
        var g = new Grid();
        foreach (var h in heights)
            g.RowDefinitions.Add(new RowDefinition { Height = h < 0 ? new GridLength(-h, GridUnitType.Star) : h == 0 ? GridLength.Auto : new GridLength(h) });
        return g;
    }

    /// <summary>Wrap ScrollViewer with a bottom-edge fade while more content remains below (scrollbar is hidden, so without this clipped rows look like a layout bug).</summary>
    public static Grid Fade(ScrollViewer sv)
    {
        var stop = new GradientStop(Colors.White, 1);
        var mask = new LinearGradientBrush(new GradientStopCollection
        {
            stop,
            new GradientStop(Colors.Transparent, 1)
        }, 90);
        void Update()
        {
            double h = sv.ActualHeight;
            if (h > 0 && sv.ScrollableHeight - sv.VerticalOffset > 1)
            {
                stop.Offset = Math.Max(0, 1 - 22 / h);
                if (!ReferenceEquals(sv.OpacityMask, mask)) sv.OpacityMask = mask;
            }
            else if (sv.OpacityMask != null)
            {
                sv.OpacityMask = null;
            }
        }
        sv.ScrollChanged += (_, _) => Update();
        sv.SizeChanged += (_, _) => Update();
        var g = new Grid();
        g.Children.Add(sv);
        return g;
    }

    static readonly Style DarkScroll = TaskManagerControls.MakeDarkScrollBarStyle();

    /// <summary>Vertical ScrollViewer with a thin dark scrollbar shown only when content overflows.</summary>
    public static ScrollViewer Scroll(UIElement content, Thickness? margin = null, double maxHeight = double.PositiveInfinity)
    {
        var sv = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content,
            Margin = margin ?? default,
            MaxHeight = maxHeight,
        };
        sv.Resources[typeof(ScrollBar)] = DarkScroll;
        return sv;
    }

    public static T At<T>(this T el, int row = 0, int col = 0, int colSpan = 1) where T : UIElement
    {
        Grid.SetRow(el, row); Grid.SetColumn(el, col); Grid.SetColumnSpan(el, colSpan);
        return el;
    }

    public static string Span(TimeSpan t)
    {
        if (t <= TimeSpan.Zero) return "0m";
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d {t.Hours}h";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes}m";
        return $"{Math.Max(1, (int)t.TotalMinutes)}m";
    }

    public static string Tok(long n) =>
        n >= 1_000_000_000 ? (n / 1e9).ToString("0.##") + "B" :
        n >= 1_000_000 ? (n / 1e6).ToString("0.##") + "M" :
        n >= 1_000 ? (n / 1e3).ToString("0.#") + "K" : n.ToString();

    public static string Clock(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
}

/// <summary>Thin progress bar.</summary>
public sealed class Bar : Grid
{
    readonly Border _fill;
    double _f;

    public Bar(double h = 4)
    {
        Height = h;
        Children.Add(new Border { Background = UI.Track, CornerRadius = new CornerRadius(h / 2) });
        _fill = new Border { Background = UI.Fg, CornerRadius = new CornerRadius(h / 2), HorizontalAlignment = HorizontalAlignment.Left };
        Children.Add(_fill);
        SizeChanged += (_, _) => Apply();
    }

    public void Set(double frac, Brush color = null)
    {
        _f = Math.Clamp(double.IsNaN(frac) ? 0 : frac, 0, 1);
        if (color != null) _fill.Background = color;
        Apply();
    }

    void Apply() => _fill.Width = ActualWidth * _f;
}

/// <summary>Base class for all tabs: desired size + show/hide hooks (polling only when visible).</summary>
public abstract class TabView : Grid
{
    public abstract string Key { get; }
    public abstract string Glyph { get; }
    public abstract string Label { get; }
    public virtual double H => 190;
    public virtual double ExtraH => 0;   // how much taller than the other tabs this view wants the island right now
    public virtual bool CenterV => true;   // tab is forced to match other tabs' height; true = center content, false = stretch content
    public virtual void OnShow() { }
    public virtual void OnHide() { }
    protected TabView() { Margin = new Thickness(18, 12, 18, 4); }
}

/// <summary>Small progress ring (donut) with centered text, like on the BrimDeck bar.</summary>
public sealed class RingBadge : Canvas
{
    readonly System.Windows.Shapes.Path _arc = new() { StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };

    public RingBadge(string letter, double size = 22)
    {
        Width = Height = size;
        var track = new System.Windows.Shapes.Ellipse { Width = size - 2.6, Height = size - 2.6, Stroke = UI.Track, StrokeThickness = 2.6 };
        SetLeft(track, 1.3); SetTop(track, 1.3);
        Children.Add(track);
        Children.Add(_arc);
        var t = new TextBlock { Text = letter, FontSize = 9, FontWeight = FontWeights.Bold, Foreground = UI.Fg, Width = size, TextAlignment = TextAlignment.Center };
        SetTop(t, (size - 12) / 2);
        Children.Add(t);
    }

    public void Set(double frac, Brush color)
    {
        frac = Math.Clamp(double.IsNaN(frac) ? 0 : frac, 0.02, 0.999);
        double c = Width / 2, r = (Width - 2.6) / 2, a = 2 * Math.PI * frac;
        var fig = new PathFigure { StartPoint = new Point(c, c - r) };
        fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, frac > .5, SweepDirection.Clockwise, true));
        var g = new PathGeometry();
        g.Figures.Add(fig);
        _arc.Data = g;
        _arc.Stroke = color;
    }
}

/// <summary>Mini line chart (sparkline) for CPU / network history.</summary>
public sealed class Spark : Canvas
{
    readonly System.Windows.Shapes.Polyline _line = new() { StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round };
    readonly System.Collections.Generic.Queue<double> _v = new();
    readonly int _n;
    readonly double? _fixedMax;

    public Spark(double w, double h, Brush stroke, int n = 40, double? fixedMax = null)
    {
        Width = w; Height = h; _n = n; _fixedMax = fixedMax;
        _line.Stroke = stroke;
        Children.Add(_line);
    }

    public void Push(double v)
    {
        _v.Enqueue(v);
        while (_v.Count > _n) _v.Dequeue();
        double max = _fixedMax ?? Math.Max(1e-6, System.Linq.Enumerable.Max(_v));
        var pts = new PointCollection();
        int i = 0;
        foreach (var x in _v) pts.Add(new Point(i++ * (Width / (_n - 1)), Height - 1 - Math.Min(1, x / max) * (Height - 2)));
        _line.Points = pts;
    }
}

/// <summary>Drawn icons: battery with lightning bolt, AI provider logos.</summary>
public static class Icons
{
    public static readonly Brush BatGood = UI.Good, BatCharge = UI.B("#FF3B82F6");

    public static Canvas Battery(double p, bool charging)
    {
        p = Math.Clamp(p, 0, 1);
        var c = new Canvas { Width = 27, Height = 14 };
        Brush fill = charging ? BatCharge : p <= .2 ? UI.Bad : BatGood;
        var line = UI.B("#D9FFFFFF");
        c.Children.Add(new Border { Width = 24, Height = 14, CornerRadius = new CornerRadius(4), BorderBrush = line, BorderThickness = new Thickness(1.4) });
        var bar = new Border { Width = Math.Max(2.5, 17.5 * p), Height = 8, CornerRadius = new CornerRadius(2), Background = fill };
        Canvas.SetLeft(bar, 3); Canvas.SetTop(bar, 3);
        c.Children.Add(bar);
        var nub = new Border { Width = 2.4, Height = 6, CornerRadius = new CornerRadius(0, 2, 2, 0), Background = line };
        Canvas.SetLeft(nub, 24.6); Canvas.SetTop(nub, 4);
        c.Children.Add(nub);
        if (charging)
        {
            var bolt = UI.Icon("", 9, Brushes.White);
            Canvas.SetLeft(bolt, 8.5); Canvas.SetTop(bolt, 1.8);
            c.Children.Add(bolt);
        }
        return c;
    }

    /// <summary>Signature coral asterisk for Claude.</summary>
    public static UIElement ClaudeLogo(double s)
    {
        var c = new Canvas { Width = s, Height = s };
        var col = UI.B("#FFD97757");
        double r = s * .44, m = s / 2;
        foreach (var deg in new[] { 0, 45, 90, 135 })
        {
            double a = deg * Math.PI / 180;
            c.Children.Add(new System.Windows.Shapes.Line
            {
                X1 = m - r * Math.Cos(a), Y1 = m - r * Math.Sin(a), X2 = m + r * Math.Cos(a), Y2 = m + r * Math.Sin(a),
                Stroke = col, StrokeThickness = s * .17, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            });
        }
        return c;
    }

    /// <summary>Blue box with letter A for Antigravity.</summary>
    public static UIElement AntigravityLogo(double s) => new Border
    {
        Width = s, Height = s, CornerRadius = new CornerRadius(s * .3), Background = UI.B("#FF4285F4"),
        Child = new TextBlock { Text = "A", FontSize = s * .6, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
    };

    /// <summary>Green box with terminal prompt for Codex.</summary>
    public static UIElement CodexLogo(double s) => new Border
    {
        Width = s, Height = s, CornerRadius = new CornerRadius(s * .3), Background = UI.B("#FF10A37F"),
        Child = UI.Icon("", s * .62, Brushes.White)
    };
}
