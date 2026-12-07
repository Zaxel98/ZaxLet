using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZaxLet;

public sealed class CalendarView : TabView
{
    public override string Key => "calendar";
    public override string Glyph => "";
    public override string Label => "Hari ini";
    public override bool CenterV => false;

    static readonly string[] Days = L.English ? new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" }
        : new[] { "Senin", "Selasa", "Rabu", "Kamis", "Jumat", "Sabtu", "Minggu" };
    static readonly string[] Short = L.English ? new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" }
        : new[] { "Sen", "Sel", "Rab", "Kam", "Jum", "Sab", "Min" };
    static readonly string[] Months = L.English ? new[] { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" }
        : new[] { "Januari", "Februari", "Maret", "April", "Mei", "Juni", "Juli", "Agustus", "September", "Oktober", "November", "Desember" };

    static readonly Brush TaskRed = UI.B("#CCFF6161"), DoneRed = UI.B("#55FF6161");   // incomplete tasks = bright red, all done = dim red
    readonly CalendarService _c = CalendarService.I;
    readonly TextBlock _head = UI.T("", 13, null, true), _city = UI.T("", 11.5, UI.Dim), _month = UI.T("", 13, null, true);
    readonly Grid _grid = new();
    readonly TextBlock _info = new() { Foreground = UI.Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    readonly StackPanel _tasks = new();
    readonly Grid _taskHint = UI.Rows(0);
    readonly TextBox _input = new() { FontSize = 12, Padding = new Thickness(8, 3, 8, 3) };
    readonly Border _taskSeg, _routineSeg;
    readonly TextBlock _taskSegT = UI.T("Tugas", 11, null, true), _routineSegT = UI.T("Rutin", 11, UI.Dim, true);
    readonly StackPanel _routinePanel = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _routineFoot = new() { Visibility = Visibility.Collapsed };
    readonly ScrollViewer _listScroll;

    DateTime _first = new(DateTime.Now.Year, DateTime.Now.Month, 1);
    DateOnly _sel = DateOnly.FromDateTime(DateTime.Now);

    bool _routineMode, _routineForm;
    string _editId, _formTime = "08:00", _formLabel = "", _formErr = "";
    readonly HashSet<int> _formDays = new();

    public CalendarView()
    {
        var body = UI.Cols(250, 1, -1);

        // left: month navigation + date grid (compact: 6 rows x 23 px)
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var nav = UI.Cols(0, -1, 0);
        nav.Children.Add(UI.IconBtn("", () => Move(-1), 11));
        nav.Children.Add(_month.At(0, 1));
        _month.HorizontalAlignment = HorizontalAlignment.Center;
        nav.Children.Add(UI.IconBtn("", () => Move(1), 11).At(0, 2));
        left.Children.Add(nav);
        for (int i = 0; i < 7; i++) _grid.ColumnDefinitions.Add(new ColumnDefinition());
        left.Children.Add(_grid);
        body.Children.Add(left);
        body.Children.Add(new Border { Width = 1, Background = UI.Track, Margin = new Thickness(0, 2, 0, 2) }.At(0, 1));

        // right: selected date + city + Tugas/Rutin toggle, info, list, bottom input/actions
        var right = UI.Rows(0, 0, -1, 0);
        right.Margin = new Thickness(14, 0, 0, 0);
        var topRow = UI.Cols(-1, 0);
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(_head);
        var pin = UI.Icon("", 11, UI.Dim);
        pin.Margin = new Thickness(8, 0, 3, 0);
        top.Children.Add(pin);
        _city.MaxWidth = 90;
        top.Children.Add(_city);
        topRow.Children.Add(top);

        _taskSeg = UI.Btn(_taskSegT, () => { _routineMode = false; _routineForm = false; Render(); }, UI.AccentBg, 7, new Thickness(8, 2, 8, 2));
        _routineSeg = UI.Btn(_routineSegT, () => { _routineMode = true; Render(); }, Brushes.Transparent, 7, new Thickness(8, 2, 8, 2));
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        seg.Children.Add(_taskSeg);
        seg.Children.Add(_routineSeg);
        topRow.Children.Add(new Border { Background = UI.Card, CornerRadius = new CornerRadius(8), Padding = new Thickness(2), Child = seg }.At(0, 1));
        right.Children.Add(topRow);

        _info.Margin = new Thickness(0, 3, 0, 4);
        right.Children.Add(_info.At(1));

        var contentHost = new Grid();
        _listScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _tasks };
        contentHost.Children.Add(_listScroll);
        contentHost.Children.Add(_routinePanel);
        right.Children.Add(contentHost.At(2));

        void Commit() { _c.Add(_sel, _input.Text); _input.Text = ""; }
        _input.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
        _input.LostFocus += (_, _) => Commit();   // typed notes not yet submitted with Enter (island closed, tab switched) are preserved
        var ph = new TextBlock { Text = L.T("Tambah tugas…"), Foreground = UI.Faint, FontSize = 12, IsHitTestVisible = false, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _input.TextChanged += (_, _) => ph.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _taskHint.Children.Add(_input);
        _taskHint.Children.Add(ph);
        right.Children.Add(_taskHint.At(3));
        right.Children.Add(_routineFoot.At(3));
        body.Children.Add(right.At(0, 2));
        Children.Add(body);
    }

    public override void OnShow()
    {
        _c.Changed += OnChanged;
        ReminderService.I.Changed += OnChanged;
        _sel = DateOnly.FromDateTime(DateTime.Now);
        _first = new DateTime(_sel.Year, _sel.Month, 1);
        _ = _c.LoadHolidaysAsync();
        Render();
    }

    public override void OnHide()
    {
        _c.Changed -= OnChanged;
        ReminderService.I.Changed -= OnChanged;
    }

    void OnChanged() => Dispatcher.BeginInvoke(Render);

    void Move(int delta) { _first = _first.AddMonths(delta); Render(); }

    static string LongDate(DateOnly d) => $"{Days[((int)d.DayOfWeek + 6) % 7]}, {d.Day} {Months[d.Month - 1]} {d.Year}";

    static string FormatDays(IReadOnlyList<int> days)
    {
        if (days == null || days.Count == 0 || days.Count >= 7) return L.T("Tiap hari");
        var order = new[] { 1, 2, 3, 4, 5, 6, 0 };
        var names = new List<string>();
        for (int i = 0; i < order.Length; i++)
            if (days.Contains(order[i])) names.Add(Short[i]);
        return string.Join(", ", names);
    }

    void Render()
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var st = Settings.Cur;
        _month.Text = $"{Months[_first.Month - 1]} {_first.Year}";

        _grid.Children.Clear();
        _grid.RowDefinitions.Clear();
        for (int r = 0; r < 7; r++) _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r == 0 ? 18 : 23) });
        for (int i = 0; i < 7; i++)
        {
            var h = UI.T(Short[(i + (st.WeekMonday ? 0 : 6)) % 7], 11, UI.Dim);
            h.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(h, i);
            _grid.Children.Add(h);
        }
        int firstDow = st.WeekMonday ? 1 : 0;   // DayOfWeek of first column
        var start = _first.AddDays(-(((int)_first.DayOfWeek - firstDow + 7) % 7));
        for (int k = 0; k < 42; k++)
        {
            var d = DateOnly.FromDateTime(start.AddDays(k));
            bool inMonth = d.Month == _first.Month;
            bool holiday = st.ShowHolidays && _c.Holidays.ContainsKey(d);
            var label = UI.T(d.Day.ToString(), 12, holiday && inMonth ? UI.Bad : inMonth ? UI.Fg : UI.Faint, inMonth);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var cell = new Border
            {
                Width = 28, Height = 21, CornerRadius = new CornerRadius(7), Cursor = Cursors.Hand,
                Background = _c.HasTasks(d) ? (_c.On(d).All(t => t.Done) ? DoneRed : TaskRed) : d == _sel ? UI.CardOn : d == today ? UI.AccentBg : Brushes.Transparent,   // red = has notes/tasks; today = accent fill + thick ring so it isn't confused with task dates
                BorderBrush = d == today ? UI.Accent : d == _sel ? UI.B("#99FFFFFF") : Brushes.Transparent, BorderThickness = new Thickness(d == today ? 2 : 1.3)
            };
            if (_c.HasTasks(d) && inMonth) label.Foreground = Brushes.White;
            cell.Child = label;
            var dd = d;
            cell.MouseLeftButtonUp += (_, _) => { _sel = dd; if (dd.Month != _first.Month) _first = new DateTime(dd.Year, dd.Month, 1); Render(); };
            Grid.SetRow(cell, 1 + k / 7);
            Grid.SetColumn(cell, k % 7);
            _grid.Children.Add(cell);
        }

        // right panel
        _head.Text = LongDate(_sel);
        _city.Text = st.City;

        _taskSeg.Background = _routineMode ? Brushes.Transparent : UI.AccentBg;
        _taskSegT.Foreground = _routineMode ? UI.Dim : UI.Fg;
        _routineSeg.Background = _routineMode ? UI.AccentBg : Brushes.Transparent;
        _routineSegT.Foreground = _routineMode ? UI.Fg : UI.Dim;

        _info.Visibility = _routineMode ? Visibility.Collapsed : Visibility.Visible;
        _listScroll.Visibility = _routineMode ? Visibility.Collapsed : Visibility.Visible;
        _taskHint.Visibility = _routineMode ? Visibility.Collapsed : Visibility.Visible;
        _routinePanel.Visibility = _routineMode ? Visibility.Visible : Visibility.Collapsed;
        _routineFoot.Visibility = _routineMode ? Visibility.Visible : Visibility.Collapsed;

        if (_routineMode)
        {
            RenderRoutines();
            return;
        }

        bool hol = st.ShowHolidays;
        var info = hol && _c.Holidays.TryGetValue(_sel, out var hn) ? L.F("Libur: {0}", hn) : L.T("Tidak ada acara.");
        if (hol && !_c.Holidays.ContainsKey(_sel) && _c.NextHoliday(_sel) is { } nx)
        {
            int days = nx.Date.DayNumber - today.DayNumber;
            info += L.F(" Libur: {0} · {1}, {2} {3}", nx.Name, Short[((int)nx.Date.DayOfWeek + 6) % 7], nx.Date.Day, Months[nx.Date.Month - 1][..3]) + (days > 0 ? L.F(" ({0} hari lagi)", days) : "");
        }
        _info.Text = info;

        _tasks.Children.Clear();
        var list = _c.On(_sel).OrderBy(t => t.Done).ToList();
        if (list.Count == 0)
        {
            var e = UI.T("Belum ada tugas", 11.5, UI.Dim);
            e.Margin = new Thickness(0, 8, 0, 8);
            e.HorizontalAlignment = HorizontalAlignment.Center;
            _tasks.Children.Add(e);
        }
        foreach (var t in list)
        {
            var row = UI.Cols(0, -1, 0);
            row.Margin = new Thickness(0, 1, 0, 1);
            var tt = t;
            row.Children.Add(UI.Btn(UI.Icon(t.Done ? "" : "", 12, t.Done ? UI.Accent : UI.Dim), () => _c.Toggle(tt), Brushes.Transparent, 6, new Thickness(2)));
            var tx = UI.T(t.Text, 12, t.Done ? UI.Faint : UI.Fg);
            tx.Margin = new Thickness(6, 0, 6, 0);
            if (t.Done) tx.TextDecorations = TextDecorations.Strikethrough;
            row.Children.Add(tx.At(0, 1));
            row.Children.Add(UI.IconBtn("", () => _c.Remove(tt), 10).At(0, 2));
            _tasks.Children.Add(row);
        }
    }

    void OpenRoutineForm(ReminderItem edit = null)
    {
        _routineForm = true;
        _formErr = "";
        _formDays.Clear();
        if (edit != null)
        {
            _editId = edit.Id;
            _formTime = $"{edit.Hour:00}:{edit.Minute:00}";
            _formLabel = edit.Label;
            foreach (var d in edit.Days) _formDays.Add(d);
        }
        else
        {
            _editId = null;
            _formTime = "08:00";
            _formLabel = "";
        }
        Render();
    }

    void RenderRoutines()
    {
        _routinePanel.Children.Clear();
        _routineFoot.Children.Clear();

        if (_routineForm)
        {
            var dayRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            var order = new[] { 1, 2, 3, 4, 5, 6, 0 };
            for (int i = 0; i < order.Length; i++)
            {
                int dow = order[i];
                bool on = _formDays.Contains(dow);
                var db = UI.Btn(UI.T(Short[i], 10.5, on ? UI.Fg : UI.Dim, on), () =>
                {
                    if (!_formDays.Add(dow)) _formDays.Remove(dow);
                    RenderRoutines();
                }, on ? UI.AccentBg : UI.Card, 6, new Thickness(5, 2, 5, 2));
                db.Margin = new Thickness(0, 0, 3, 0);
                dayRow.Children.Add(db);
            }
            bool daily = _formDays.Count == 0 || _formDays.Count >= 7;
            var allBtn = UI.Btn(UI.T("Tiap", 10.5, daily ? UI.Fg : UI.Dim, daily), () => { _formDays.Clear(); RenderRoutines(); }, daily ? UI.AccentBg : UI.Card, 6, new Thickness(6, 2, 6, 2));
            dayRow.Children.Add(allBtn);
            _routinePanel.Children.Add(dayRow);

            var inputs = UI.Cols(68, -1);
            var timeBox = new TextBox
            {
                FontSize = 12, Padding = new Thickness(6, 4, 6, 4), Text = _formTime, TextAlignment = TextAlignment.Center,
                Background = UI.Card, Foreground = UI.Fg, CaretBrush = UI.Fg, BorderThickness = new Thickness(0)
            };
            timeBox.TextChanged += (_, _) => _formTime = timeBox.Text;
            var lblBox = new TextBox
            {
                FontSize = 12, Padding = new Thickness(8, 4, 8, 4), Text = _formLabel, Margin = new Thickness(6, 0, 0, 0),
                Background = UI.Card, Foreground = UI.Fg, CaretBrush = UI.Fg, BorderThickness = new Thickness(0)
            };
            lblBox.TextChanged += (_, _) => _formLabel = lblBox.Text;
            inputs.Children.Add(timeBox);
            inputs.Children.Add(lblBox.At(0, 1));
            _routinePanel.Children.Add(inputs);

            if (!string.IsNullOrEmpty(_formErr))
            {
                var err = UI.T(_formErr, 11, UI.Warn);
                err.Margin = new Thickness(0, 4, 0, 0);
                _routinePanel.Children.Add(err);
            }

            void Save()
            {
                if (!ReminderLogic.TryParseClock(_formTime, out int hh, out int mm))
                {
                    _formErr = L.T("Jam harus HH:mm");
                    RenderRoutines();
                    return;
                }
                if (string.IsNullOrWhiteSpace(_formLabel))
                {
                    _formErr = L.T("Isi nama pengingat");
                    RenderRoutines();
                    return;
                }
                var days = _formDays.ToList();
                if (_editId != null) ReminderService.I.UpdateRecurring(_editId, _formLabel, hh, mm, days);
                else ReminderService.I.AddRecurring(_formLabel, hh, mm, days);
                _routineForm = false;
                Render();
            }

            lblBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Save(); };
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = UI.Btn(UI.T("Batal", 11.5, UI.Dim), () => { _routineForm = false; Render(); }, UI.Card, 8, new Thickness(10, 3, 10, 3));
            cancel.Margin = new Thickness(0, 0, 6, 0);
            var save = UI.Btn(UI.T("Simpan", 11.5, UI.Fg, true), Save, UI.AccentBg, 8, new Thickness(12, 3, 12, 3));
            btns.Children.Add(cancel);
            btns.Children.Add(save);
            _routineFoot.Children.Add(btns);
            return;
        }

        var items = ReminderService.I.RecurringItems;
        var list = new StackPanel();
        if (items.Count == 0)
        {
            var e = UI.T("Belum ada pengingat rutin", 11.5, UI.Dim);
            e.Margin = new Thickness(0, 10, 0, 8);
            e.HorizontalAlignment = HorizontalAlignment.Center;
            list.Children.Add(e);
        }
        foreach (var it in items)
        {
            var item = it;
            var row = UI.Cols(0, -1, 0, 0);
            row.Margin = new Thickness(0, 2, 0, 2);
            var tog = UI.Btn(UI.Icon(item.Enabled ? "" : "", 12, item.Enabled ? UI.Accent : UI.Faint), () => ReminderService.I.ToggleEnabled(item.Id), Brushes.Transparent, 6, new Thickness(2));
            var info = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
            info.Children.Add(UI.T($"{item.Hour:00}.{item.Minute:00}  {item.Label}", 12, item.Enabled ? UI.Fg : UI.Faint));
            info.Children.Add(UI.T(FormatDays(item.Days), 10.5, UI.Dim));
            var editBtn = UI.IconBtn("", () => OpenRoutineForm(item), 11);
            var delBtn = UI.IconBtn("", () => ReminderService.I.Remove(item.Id), 10);
            row.Children.Add(tog.At(0, 0));
            row.Children.Add(info.At(0, 1));
            row.Children.Add(editBtn.At(0, 2));
            row.Children.Add(delBtn.At(0, 3));
            list.Children.Add(row);
        }
        _routinePanel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = 112, Content = list });

        var add = UI.Btn(UI.T("+ Pengingat rutin", 11.5, UI.Fg, true), () => OpenRoutineForm(), UI.Card, 8, new Thickness(10, 4, 10, 4));
        add.HorizontalAlignment = HorizontalAlignment.Left;
        _routineFoot.Children.Add(add);
    }
}
