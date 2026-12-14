using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;

namespace ZaxLet;

/// <summary>Lightweight chart controls and dark WPF styles for TaskManagerWindow.</summary>
static class TaskManagerControls
{
    public static void ApplyDarkStyles(Window win)
    {
        win.Resources[typeof(ScrollBar)] = MakeDarkScrollBarStyle();
        win.Resources[typeof(ContextMenu)] = MakeDarkContextMenuStyle();
        win.Resources[typeof(MenuItem)] = MakeDarkMenuItemStyle();
        win.Resources[typeof(Separator)] = MakeDarkMenuSeparatorStyle();
    }

    public static ListBox MakeVirtListBox(SelectionMode mode)
    {
        var lb = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            SelectionMode = mode,
        };
        VirtualizingPanel.SetIsVirtualizing(lb, true);
        VirtualizingPanel.SetVirtualizationMode(lb, VirtualizationMode.Recycling);
        ScrollViewer.SetHorizontalScrollBarVisibility(lb, ScrollBarVisibility.Disabled);
        lb.ItemContainerStyle = MakeListItemStyle();
        return lb;
    }

    public static Style MakeListItemStyle()
    {
        var st = new Style(typeof(ListBoxItem));
        st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        st.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
        st.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        st.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));

        var tpl = new ControlTemplate(typeof(ListBoxItem));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "ItemBd";
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        bd.AppendChild(cp);
        tpl.VisualTree = bd;

        var selTrig = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selTrig.Setters.Add(new Setter(Border.BackgroundProperty, UI.CardOn, "ItemBd"));
        tpl.Triggers.Add(selTrig);

        var hovTrig = new MultiTrigger();
        hovTrig.Conditions.Add(new Condition(UIElement.IsMouseOverProperty, true));
        hovTrig.Conditions.Add(new Condition(ListBoxItem.IsSelectedProperty, false));
        hovTrig.Setters.Add(new Setter(Border.BackgroundProperty, UI.Card, "ItemBd"));
        tpl.Triggers.Add(hovTrig);

        st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
        return st;
    }

    internal static Style MakeDarkScrollBarStyle()
    {
        const string xaml = """
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
               TargetType="ScrollBar">
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="Width" Value="8"/>
            <Setter Property="MinWidth" Value="8"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="ScrollBar">
                        <Track Name="PART_Track" IsDirectionReversed="True">
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0" Focusable="False"/>
                            </Track.DecreaseRepeatButton>
                            <Track.IncreaseRepeatButton>
                                <RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0" Focusable="False"/>
                            </Track.IncreaseRepeatButton>
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType="Thumb">
                                            <Border x:Name="Bd" Background="#38FFFFFF" CornerRadius="3" Margin="1,0"/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property="IsMouseOver" Value="True">
                                                    <Setter TargetName="Bd" Property="Background" Value="#60FFFFFF"/>
                                                </Trigger>
                                                <Trigger Property="IsDragging" Value="True">
                                                    <Setter TargetName="Bd" Property="Background" Value="#80FFFFFF"/>
                                                </Trigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
            <Style.Triggers>
                <Trigger Property="Orientation" Value="Horizontal">
                    <Setter Property="Height" Value="8"/>
                    <Setter Property="MinHeight" Value="8"/>
                    <Setter Property="Width" Value="Auto"/>
                </Trigger>
            </Style.Triggers>
        </Style>
        """;
        return (Style)XamlReader.Parse(xaml);
    }

    static Style MakeDarkContextMenuStyle()
    {
        var st = new Style(typeof(ContextMenu));
        st.Setters.Add(new Setter(Control.BackgroundProperty, UI.WinCard));
        st.Setters.Add(new Setter(Control.ForegroundProperty, UI.Fg));
        st.Setters.Add(new Setter(Control.BorderBrushProperty, UI.WinSep));
        st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4)));

        var tpl = new ControlTemplate(typeof(ContextMenu));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.BackgroundProperty, UI.WinCard);
        bd.SetValue(Border.BorderBrushProperty, UI.WinSep);
        bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        bd.SetValue(Border.PaddingProperty, new Thickness(4));
        var ip = new FrameworkElementFactory(typeof(ItemsPresenter));
        bd.AppendChild(ip);
        tpl.VisualTree = bd;
        st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
        return st;
    }

    static Style MakeDarkMenuItemStyle()
    {
        var st = new Style(typeof(MenuItem));
        st.Setters.Add(new Setter(Control.ForegroundProperty, UI.Fg));
        st.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
        st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));

        var tpl = new ControlTemplate(typeof(MenuItem));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "MenuBd";
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        bd.SetValue(Border.PaddingProperty, new Thickness(10, 6, 10, 6));

        var g = new FrameworkElementFactory(typeof(Grid));
        var cCheck = new FrameworkElementFactory(typeof(ColumnDefinition));
        cCheck.SetValue(ColumnDefinition.WidthProperty, new GridLength(18));
        var cHeader = new FrameworkElementFactory(typeof(ColumnDefinition));
        cHeader.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        var cGesture = new FrameworkElementFactory(typeof(ColumnDefinition));
        cGesture.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        var cArrow = new FrameworkElementFactory(typeof(ColumnDefinition));
        cArrow.SetValue(ColumnDefinition.WidthProperty, new GridLength(16));
        g.AppendChild(cCheck);
        g.AppendChild(cHeader);
        g.AppendChild(cGesture);
        g.AppendChild(cArrow);

        var chk = new FrameworkElementFactory(typeof(TextBlock));
        chk.Name = "Chk";
        chk.SetValue(TextBlock.TextProperty, "\uE73E");
        chk.SetValue(TextBlock.FontFamilyProperty, UI.IconFont);
        chk.SetValue(TextBlock.FontSizeProperty, 10.0);
        chk.SetValue(TextBlock.ForegroundProperty, UI.Accent);
        chk.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        chk.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        chk.SetValue(Grid.ColumnProperty, 0);
        g.AppendChild(chk);

        var hdr = new FrameworkElementFactory(typeof(ContentPresenter));
        hdr.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        hdr.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        hdr.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        hdr.SetValue(Grid.ColumnProperty, 1);
        g.AppendChild(hdr);

        var gest = new FrameworkElementFactory(typeof(TextBlock));
        gest.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("InputGestureText") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        gest.SetValue(TextBlock.ForegroundProperty, UI.Dim);
        gest.SetValue(TextBlock.FontSizeProperty, 11.0);
        gest.SetValue(FrameworkElement.MarginProperty, new Thickness(16, 0, 0, 0));
        gest.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        gest.SetValue(Grid.ColumnProperty, 2);
        g.AppendChild(gest);

        var arrow = new FrameworkElementFactory(typeof(TextBlock));
        arrow.Name = "SubArrow";
        arrow.SetValue(TextBlock.TextProperty, "\uE76C");
        arrow.SetValue(TextBlock.FontFamilyProperty, UI.IconFont);
        arrow.SetValue(TextBlock.FontSizeProperty, 9.0);
        arrow.SetValue(TextBlock.ForegroundProperty, UI.Dim);
        arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        arrow.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        arrow.SetValue(Grid.ColumnProperty, 3);
        g.AppendChild(arrow);

        var popup = new FrameworkElementFactory(typeof(Popup));
        popup.Name = "PART_Popup";
        popup.SetValue(Popup.PlacementProperty, PlacementMode.Right);
        popup.SetValue(Popup.AllowsTransparencyProperty, true);
        popup.SetBinding(Popup.IsOpenProperty, new System.Windows.Data.Binding("IsSubmenuOpen") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        var subBd = new FrameworkElementFactory(typeof(Border));
        subBd.SetValue(Border.BackgroundProperty, UI.WinCard);
        subBd.SetValue(Border.BorderBrushProperty, UI.WinSep);
        subBd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        subBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        subBd.SetValue(Border.PaddingProperty, new Thickness(4));
        var subIp = new FrameworkElementFactory(typeof(ItemsPresenter));
        subBd.AppendChild(subIp);
        popup.AppendChild(subBd);
        g.AppendChild(popup);

        bd.AppendChild(g);
        tpl.VisualTree = bd;

        var checkedTrig = new Trigger { Property = MenuItem.IsCheckedProperty, Value = true };
        checkedTrig.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "Chk"));
        tpl.Triggers.Add(checkedTrig);

        var hasSubTrig = new Trigger { Property = MenuItem.HasItemsProperty, Value = true };
        hasSubTrig.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SubArrow"));
        tpl.Triggers.Add(hasSubTrig);

        var hiTrig = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        hiTrig.Setters.Add(new Setter(Border.BackgroundProperty, UI.CardOn, "MenuBd"));
        tpl.Triggers.Add(hiTrig);

        var disTrig = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disTrig.Setters.Add(new Setter(Control.ForegroundProperty, UI.Faint));
        disTrig.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55));
        tpl.Triggers.Add(disTrig);

        st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
        return st;
    }

    static Style MakeDarkMenuSeparatorStyle()
    {
        var st = new Style(typeof(Separator));
        var tpl = new ControlTemplate(typeof(Separator));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(FrameworkElement.HeightProperty, 1.0);
        bd.SetValue(Border.BackgroundProperty, UI.WinSep);
        bd.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 4, 6, 4));
        tpl.VisualTree = bd;
        st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
        return st;
    }
}

/// <summary>Cheap 60-point sparkline drawn with a single StreamGeometry and frozen pens/brushes.</summary>
sealed class SparklineControl : FrameworkElement
{
    public const int MaxPoints = 60;
    double[] _s1 = Array.Empty<double>();
    double[] _s2;
    double _max = 100;
    Pen _pen1;
    Brush _fill1;
    Pen _pen2;
    bool _showMidLine;
    readonly bool _showBounds;
    static readonly Pen MidPen = CreateMidPen();
    static readonly Pen BoundPen = CreateBoundPen();

    static Pen CreateMidPen()
    {
        var p = new Pen(UI.WinSep, 1) { DashStyle = new DashStyle(new[] { 3.0, 3.0 }, 0) };
        p.Freeze();
        return p;
    }

    static Pen CreateBoundPen()
    {
        var p = new Pen(UI.WinSep, 1);
        p.Freeze();
        return p;
    }

    public SparklineControl(bool showMidLine = false, bool showBounds = false)
    {
        _showMidLine = showMidLine;
        _showBounds = showBounds;
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    public void SetSeries(Queue<double> s1, double max, Color c1, Queue<double> s2 = null, Color? c2 = null)
    {
        _s1 = s1 != null && s1.Count > 0 ? s1.ToArray() : Array.Empty<double>();
        _s2 = s2 != null && s2.Count > 0 ? s2.ToArray() : null;
        _max = Math.Max(1e-6, max);

        if (_pen1 == null || ((SolidColorBrush)_pen1.Brush).Color != c1)
        {
            var b1 = new SolidColorBrush(c1); b1.Freeze();
            var p1 = new Pen(b1, 1.6) { LineJoin = PenLineJoin.Round }; p1.Freeze();
            var f1 = new SolidColorBrush(Color.FromArgb(34, c1.R, c1.G, c1.B)); f1.Freeze();
            _pen1 = p1;
            _fill1 = f1;
        }

        if (c2 is { } cc2 && _s2 != null)
        {
            if (_pen2 == null || ((SolidColorBrush)_pen2.Brush).Color != cc2)
            {
                var b2 = new SolidColorBrush(cc2); b2.Freeze();
                var p2 = new Pen(b2, 1.4) { LineJoin = PenLineJoin.Round, DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0) };
                p2.Freeze();
                _pen2 = p2;
            }
        }
        else
        {
            _pen2 = null;
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        if (_showBounds)
        {
            dc.DrawLine(BoundPen, new Point(0, 0.5), new Point(w, 0.5));
            dc.DrawLine(BoundPen, new Point(0, h - 0.5), new Point(w, h - 0.5));
        }

        if (_showMidLine)
            dc.DrawLine(MidPen, new Point(0, h * 0.5), new Point(w, h * 0.5));

        if (_s1.Length > 0 && _pen1 != null)
            DrawSeries(dc, _s1, w, h, _pen1, _fill1);

        if (_s2 != null && _s2.Length > 0 && _pen2 != null)
            DrawSeries(dc, _s2, w, h, _pen2, null);
    }

    void DrawSeries(DrawingContext dc, double[] data, double w, double h, Pen pen, Brush fill)
    {
        int n = data.Length;
        if (n == 0) return;
        double step = w / (MaxPoints - 1);
        int offset = MaxPoints - n;

        var lineGeo = new StreamGeometry();
        using (var ctx = lineGeo.Open())
        {
            bool started = false;
            if (_showBounds && offset > 0)
            {
                ctx.BeginFigure(new Point(0, h - 1), false, false);
                double preX = Math.Max(0, offset * step - step);
                if (preX > 0) ctx.LineTo(new Point(preX, h - 1), true, false);
                started = true;
            }
            for (int i = 0; i < n; i++)
            {
                double x = (offset + i) * step;
                double frac = Math.Clamp(data[i] / _max, 0, 1);
                double y = h - 1 - frac * (h - 2);
                var pt = new Point(x, y);
                if (!started) { ctx.BeginFigure(pt, false, false); started = true; }
                else ctx.LineTo(pt, true, true);
            }
        }
        lineGeo.Freeze();

        if (fill != null && n >= 2)
        {
            var fillGeo = new StreamGeometry();
            using (var ctx = fillGeo.Open())
            {
                double firstX = offset * step;
                double lastX = (offset + n - 1) * step;
                ctx.BeginFigure(new Point(firstX, h), true, true);
                for (int i = 0; i < n; i++)
                {
                    double x = (offset + i) * step;
                    double frac = Math.Clamp(data[i] / _max, 0, 1);
                    double y = h - 1 - frac * (h - 2);
                    ctx.LineTo(new Point(x, y), false, false);
                }
                ctx.LineTo(new Point(lastX, h), false, false);
            }
            fillGeo.Freeze();
            dc.DrawGeometry(fill, null, fillGeo);
        }

        dc.DrawGeometry(null, pen, lineGeo);
    }
}

/// <summary>60-point line chart with light solid fill, labelled 0..max scale, and optional second series.</summary>
sealed class PerfChart : Border
{
    readonly SparklineControl _spark = new(showMidLine: true);
    readonly TextBlock _maxLbl = UI.T("100%", 10, UI.Dim);
    readonly TextBlock _zeroLbl = UI.T("0", 10, UI.Dim);
    readonly TextBlock _cornerLbl = UI.T("", 10, UI.Dim);

    public PerfChart()
    {
        Background = UI.WinBg;
        BorderBrush = UI.WinSep;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(8);

        Typography.SetNumeralAlignment(_maxLbl, FontNumeralAlignment.Tabular);
        Typography.SetNumeralAlignment(_zeroLbl, FontNumeralAlignment.Tabular);

        var g = new Grid();
        g.Children.Add(_spark);

        _maxLbl.HorizontalAlignment = HorizontalAlignment.Right;
        _maxLbl.VerticalAlignment = VerticalAlignment.Top;
        _zeroLbl.HorizontalAlignment = HorizontalAlignment.Right;
        _zeroLbl.VerticalAlignment = VerticalAlignment.Bottom;
        _cornerLbl.HorizontalAlignment = HorizontalAlignment.Left;
        _cornerLbl.VerticalAlignment = VerticalAlignment.Top;

        g.Children.Add(_maxLbl);
        g.Children.Add(_zeroLbl);
        g.Children.Add(_cornerLbl);

        Child = g;
    }

    public void SetData(Queue<double> s1, Queue<double> s2, double max, string maxLabel, Color c1, Color? c2, string cornerLabel)
    {
        _maxLbl.Text = maxLabel;
        _cornerLbl.Text = cornerLabel ?? "";
        _spark.SetSeries(s1, max, c1, s2, c2);
    }
}
