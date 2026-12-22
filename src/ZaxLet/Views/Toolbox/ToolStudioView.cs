using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Art = ZaxLet.ToolboxArt;

namespace ZaxLet;

/// <summary>
/// Unified studio view for Images, Data &amp; Dev, Text, Files, and Media.
/// Presents a grouped, icon-badged operation picker and four labelled slots in reading order:
/// 1. Input, 2. Options, 3. Primary action, 4. Result or preview.
/// </summary>
public sealed class ToolStudioView : Grid, IToolStudio
{
    static readonly Dictionary<string, (string Group, string[] Ids)[]> StudioGroups = new()
    {
        ["img-studio"] = new[]
        {
            ("Ukuran & bentuk", new[] { "compress", "img-convert", "img-crop", "img-rotate", "img-combine", "img-split", "img-frame" }),
            ("Teks & latar", new[] { "img-watermark", "img-redact", "img-whitebg", "img-aibg" }),
            ("Info & utilitas", new[] { "img-clean", "img-ico", "img-info", "img-compare" }),
        },
        ["dev-studio"] = new[]
        {
            ("Format & konversi", new[] { "json", "csv-json", "json-csv", "xml", "yaml-json" }),
            ("Encode & keamanan", new[] { "base64", "url", "hash", "uuid", "jwt" }),
            ("Uji & hitung", new[] { "stats", "timestamp", "regex", "base-number", "px-rem", "color" }),
        },
        ["text-studio"] = new[]
        {
            ("Analisis & banding", new[] { "count", "diff", "extract" }),
            ("Ubah & bersihkan", new[] { "case", "replace", "clean", "sort", "unique", "slug" }),
            ("Generator", new[] { "lorem" }),
        },
        ["file-studio"] = new[]
        {
            ("Arsip & berkas", new[] { "zip", "unzip", "file-hash", "rename", "file-info" }),
            ("Alat sistem", new[] { "duplicates", "disk-analyzer", "port-lock" }),
        },
        ["media-studio"] = new[]
        {
            ("Video", new[] { "video-compress", "video-mp4", "video-trim", "video-gif" }),
            ("Audio", new[] { "audio-extract", "audio-convert" }),
        },
    };

    readonly ToolDef _studio;
    readonly IReadOnlyList<ToolDef> _modes;
    readonly Dictionary<string, (Border Btn, TextBlock Icon, TextBlock Label, Border Line)> _modeBtns = new();
    readonly List<Func<string>> _optValues = new();
    readonly List<Action<string>> _optSetters = new();
    readonly Stack<string> _textUndo = new();
    readonly Stack<string[]> _fileUndo = new();
    readonly List<string> _files = new();
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(250) };

    // Picker summary
    Border _modeBadge;
    TextBlock _modeTitle, _modeHint;

    // Slot 1: Input
    Border _inputCard, _dropZone;
    TextBlock _acceptsTxt, _inputNote;
    StackPanel _inputActions, _textInputsWrap;
    WrapPanel _fileThumbWrap;
    ContentControl _dropContent;
    TextBox _inBox, _secBox;
    TextBlock _inLabel, _secLabel, _inGhost, _secGhost;

    // Slot 2: Options
    Border _optsCard;
    WrapPanel _optsWrap;

    // Slot 3: Primary action
    TextBlock _ffmpegWarn, _runLabel, _runIcon;
    Border _runBtn;

    // Slot 4: Result / Preview
    StackPanel _resultActions;
    TextBlock _status, _previewLabel, _copyLabel;
    Border _previewFrame, _copyBtn, _regenBtn, _openFileBtn, _openDirBtn;
    Image _previewImg;
    TextBox _outBox;

    ToolDef _mode;
    string _lastPath;
    bool _busy;

    public FrameworkElement Element => this;
    public bool CloseTop() => false;
    public bool CanLeave() => true;
    public void Release() => _debounce.Stop();

    bool IsFileStudio => _studio.Filter != null;

    public ToolStudioView(ToolDef studio, IReadOnlyList<ToolDef> modes, string initialMode = null)
    {
        _studio = studio;
        _modes = modes;
        _debounce.Tick += (_, _) => { _debounce.Stop(); RunText(); };

        var stack = new StackPanel { Margin = new Thickness(0, 0, 6, 8) };
        stack.Children.Add(BuildPickerCard());
        stack.Children.Add(BuildInputCard());
        stack.Children.Add(BuildOptionsCard());
        stack.Children.Add(BuildActionRow());
        stack.Children.Add(BuildResultCard());

        Children.Add(new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox)
            {
                e.Handled = true;
                Undo();
            }
        };

        SelectMode(initialMode ?? (_modes.Count > 0 ? _modes[0].Id : null));
    }

    // ---------- card & header helpers ----------

    static Border DarkCard(UIElement child, Thickness? pad = null) => new()
    {
        Background = UI.WinCard,
        BorderBrush = UI.Hairline,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12),
        Padding = pad ?? new Thickness(12, 10, 12, 10),
        Margin = new Thickness(0, 0, 0, 8),
        Child = child,
    };

    static Grid SlotHeader(string title, UIElement right = null)
    {
        var g = UI.Cols(-1, 0);
        g.Margin = new Thickness(0, 0, 0, 6);
        var lbl = UI.T(title, 12.5, UI.Fg, true);
        lbl.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(lbl);
        if (right != null) g.Children.Add(right.At(0, 1));
        return g;
    }

    static Border SmallBtn(string text, Action click, Brush fg = null)
    {
        var b = UI.Btn(UI.T(text, 11.5, fg ?? UI.Fg), click, UI.WinBg, 7, new Thickness(9, 4, 9, 4));
        b.BorderBrush = UI.WinSep;
        b.BorderThickness = new Thickness(1);
        b.Margin = new Thickness(6, 0, 0, 0);
        AutomationProperties.SetName(b, L.T(text));
        return b;
    }

    // ---------- operation picker ----------

    Border BuildPickerCard()
    {
        var body = new StackPanel();
        var groupGrid = UI.Cols(0, -1);
        var byId = _modes.ToDictionary(m => m.Id);
        var placed = new HashSet<string>();

        void AddGroup(string label, IEnumerable<ToolDef> items)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            int row = groupGrid.RowDefinitions.Count;
            groupGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var gl = UI.T(label, 11, UI.Dim, true);
            gl.VerticalAlignment = VerticalAlignment.Top;
            gl.Margin = new Thickness(2, 5, 12, 2);
            groupGrid.Children.Add(gl.At(row, 0));

            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
            foreach (var m in list)
            {
                placed.Add(m.Id);
                wrap.Children.Add(MakeModeTab(m));
            }
            groupGrid.Children.Add(wrap.At(row, 1));
        }

        if (StudioGroups.TryGetValue(_studio.Id, out var groups))
        {
            foreach (var (gLabel, ids) in groups)
                AddGroup(gLabel, ids.Where(byId.ContainsKey).Select(id => byId[id]));
        }
        var rest = _modes.Where(m => !placed.Contains(m.Id)).ToList();
        if (rest.Count > 0) AddGroup(placed.Count == 0 ? "Pilih operasi" : "Lainnya", rest);
        body.Children.Add(groupGrid);

        // Selected operation summary bar
        body.Children.Add(new Border { Height = 1, Background = UI.WinSep, Margin = new Thickness(0, 5, 0, 5) });
        var summary = UI.Cols(0, -1, 0);
        _modeBadge = Art.Badge(_studio.Cat, Art.Glyph(_studio), 24);
        summary.Children.Add(_modeBadge);

        var info = new StackPanel { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _modeTitle = UI.T("", 13, UI.Fg, true);
        _modeHint = UI.T("", 11.5, UI.Dim);
        _modeHint.TextWrapping = TextWrapping.Wrap;
        info.Children.Add(_modeTitle);
        info.Children.Add(_modeHint);
        summary.Children.Add(info.At(0, 1));

        var undoBtn = SmallBtn("Urungkan", Undo, UI.Dim);
        undoBtn.VerticalAlignment = VerticalAlignment.Center;
        summary.Children.Add(undoBtn.At(0, 2));
        body.Children.Add(summary);

        return DarkCard(body, new Thickness(12, 8, 12, 8));
    }

    Border MakeModeTab(ToolDef m)
    {
        var id = m.Id;
        var icon = UI.Icon(Art.Glyph(m), 12.5, UI.Dim);
        icon.Margin = new Thickness(0, 0, 5, 0);
        var label = UI.T(m.Name, 12, UI.Dim, false);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 3, 7, 3) };
        row.Children.Add(icon);
        row.Children.Add(label);

        var line = new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Bottom };
        var inner = new Grid();
        inner.Children.Add(row);
        inner.Children.Add(line);

        var btn = UI.Btn(inner, () => SelectMode(id), Brushes.Transparent, 7, new Thickness(0));
        btn.Margin = new Thickness(0, 0, 4, 3);
        btn.ToolTip = L.T(m.Hint);
        AutomationProperties.SetName(btn, L.T(m.Name));
        _modeBtns[id] = (btn, icon, label, line);
        return btn;
    }

    // ---------- slot 1: input ----------

    Border BuildInputCard()
    {
        var col = new StackPanel();
        _acceptsTxt = UI.T("", 11.5, UI.Dim);
        _acceptsTxt.VerticalAlignment = VerticalAlignment.Center;

        _inputActions = new StackPanel { Orientation = Orientation.Horizontal };
        var rightHost = new StackPanel { Orientation = Orientation.Horizontal };
        rightHost.Children.Add(_acceptsTxt);
        rightHost.Children.Add(_inputActions);
        col.Children.Add(SlotHeader("1. Input", rightHost));

        _inputNote = UI.T("", 12, UI.Dim);
        _inputNote.TextWrapping = TextWrapping.Wrap;
        _inputNote.Visibility = Visibility.Collapsed;
        col.Children.Add(_inputNote);

        if (IsFileStudio)
        {
            _dropContent = new ContentControl { Focusable = false };
            _dropZone = new Border
            {
                Background = Art.Tint(_studio.Cat, 0x14),
                BorderBrush = Art.Tint(_studio.Cat, 0x66),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                MinHeight = 96,
                Child = _dropContent,
            };
            _fileThumbWrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            col.Children.Add(_dropZone);
        }
        else
        {
            _textInputsWrap = new StackPanel();
            _inLabel = UI.T("Teks", 11.5, UI.Dim, true);
            _inLabel.Margin = new Thickness(0, 0, 0, 4);
            (_inBox, _inGhost) = MakeTextArea("Input teks", 100);
            _inBox.TextChanged += (_, _) =>
            {
                _inGhost.Visibility = _inBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                ScheduleText();
            };

            _secLabel = UI.T("", 11.5, UI.Dim, true);
            _secLabel.Margin = new Thickness(0, 10, 0, 4);
            _secLabel.Visibility = Visibility.Collapsed;
            (_secBox, _secGhost) = MakeTextArea("Input pembanding", 84);
            _secBox.TextChanged += (_, _) =>
            {
                _secGhost.Visibility = _secBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                ScheduleText();
            };
            var secSlot = (Grid)_secBox.Parent;
            secSlot.Visibility = Visibility.Collapsed;

            _textInputsWrap.Children.Add(_inLabel);
            _textInputsWrap.Children.Add((Grid)_inBox.Parent);
            _textInputsWrap.Children.Add(_secLabel);
            _textInputsWrap.Children.Add(secSlot);
            col.Children.Add(_textInputsWrap);
        }

        _inputCard = DarkCard(col);
        return _inputCard;
    }

    static (TextBox Box, TextBlock Ghost) MakeTextArea(string name, double height)
    {
        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontSize = 12.5,
            Foreground = UI.Fg,
            CaretBrush = Brushes.White,
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            Height = height,
        };
        AutomationProperties.SetName(box, L.T(name));
        var ghost = new TextBlock
        {
            FontSize = 12.5,
            Foreground = UI.Faint,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 9, 12, 8),
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Top,
        };
        var slot = new Grid();
        slot.Children.Add(box);
        slot.Children.Add(ghost);
        return (box, ghost);
    }

    // ---------- slot 2: options ----------

    Border BuildOptionsCard()
    {
        var col = new StackPanel();
        col.Children.Add(SlotHeader("2. Opsi"));
        _optsWrap = new WrapPanel();
        col.Children.Add(_optsWrap);
        _optsCard = DarkCard(col);
        _optsCard.Visibility = Visibility.Collapsed;
        return _optsCard;
    }

    // ---------- slot 3: primary action ----------

    StackPanel BuildActionRow()
    {
        var wrap = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        _ffmpegWarn = UI.T("Butuh ffmpeg: pasang di Pengaturan, bagian Add-on", 12, UI.Warn);
        _ffmpegWarn.TextWrapping = TextWrapping.Wrap;
        _ffmpegWarn.Margin = new Thickness(0, 0, 0, 8);
        _ffmpegWarn.Visibility = Visibility.Collapsed;
        wrap.Children.Add(_ffmpegWarn);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var step = UI.T("3.", 12.5, UI.Dim, true);
        step.Margin = new Thickness(2, 0, 10, 0);
        step.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(step);

        var btnBody = new StackPanel { Orientation = Orientation.Horizontal };
        _runIcon = UI.Icon(Art.Glyph(_studio), 14, Art.Ink);
        _runIcon.Margin = new Thickness(0, 0, 8, 0);
        _runLabel = UI.T("Jalankan", 13, Art.Ink, true);
        btnBody.Children.Add(_runIcon);
        btnBody.Children.Add(_runLabel);

        _runBtn = UI.Btn(btnBody, OnPrimaryAction, Art.Tint(_studio.Cat), 9, new Thickness(20, 9, 20, 9));
        row.Children.Add(_runBtn);
        wrap.Children.Add(row);
        return wrap;
    }

    // ---------- slot 4: result & preview ----------

    Border BuildResultCard()
    {
        var col = new StackPanel();
        _resultActions = new StackPanel { Orientation = Orientation.Horizontal };
        _regenBtn = SmallBtn("Buat baru", RunText);
        _regenBtn.Visibility = Visibility.Collapsed;
        _copyLabel = UI.T("Salin", 11.5);
        _copyBtn = UI.Btn(_copyLabel, CopyResult, UI.WinBg, 7, new Thickness(9, 4, 9, 4));
        _copyBtn.BorderBrush = UI.WinSep;
        _copyBtn.BorderThickness = new Thickness(1);
        _copyBtn.Margin = new Thickness(6, 0, 0, 0);
        _copyBtn.Visibility = Visibility.Collapsed;

        _openFileBtn = SmallBtn("Buka hasil", () =>
        {
            if (_lastPath != null) try { Process.Start(new ProcessStartInfo(_lastPath) { UseShellExecute = true }); } catch (Exception ex) { App.Log(ex); }
        });
        _openFileBtn.Visibility = Visibility.Collapsed;
        _openDirBtn = SmallBtn("Tampilkan di folder", () =>
        {
            if (_lastPath != null) try { Process.Start("explorer.exe", $"/select,\"{_lastPath}\""); } catch (Exception ex) { App.Log(ex); }
        });
        _openDirBtn.Visibility = Visibility.Collapsed;

        _resultActions.Children.Add(_regenBtn);
        _resultActions.Children.Add(_copyBtn);
        _resultActions.Children.Add(_openFileBtn);
        _resultActions.Children.Add(_openDirBtn);
        col.Children.Add(SlotHeader("4. Hasil", _resultActions));

        _status = UI.T("Hasil muncul di sini.", 12, UI.Dim);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 0, 0, 6);
        col.Children.Add(_status);

        _previewLabel = UI.T("", 11.5, UI.Dim);
        _previewLabel.Margin = new Thickness(0, 2, 0, 4);
        _previewLabel.Visibility = Visibility.Collapsed;
        col.Children.Add(_previewLabel);

        _previewImg = new Image { Stretch = Stretch.Uniform, MaxHeight = 240, MaxWidth = 580 };
        _previewFrame = new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = Visibility.Collapsed,
            Child = _previewImg,
        };
        col.Children.Add(_previewFrame);

        _outBox = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12.5,
            Foreground = UI.Fg,
            CaretBrush = Brushes.White,
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
            MinHeight = 110,
            MaxHeight = 260,
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_outBox, L.T("Hasil"));
        col.Children.Add(_outBox);

        return DarkCard(col);
    }

    // ---------- mode switching ----------

    public void SelectMode(string mode)
    {
        var next = _modes.FirstOrDefault(m => m.Id == mode) ?? _modes.FirstOrDefault();
        if (next == null) return;
        _mode = next;
        _lastPath = null;
        _outBox.Text = "";

        var accent = Art.Tint(_studio.Cat);
        var activeBg = Art.Tint(_studio.Cat, 0x26);
        foreach (var (id, parts) in _modeBtns)
        {
            bool on = id == _mode.Id;
            parts.Btn.Background = on ? activeBg : Brushes.Transparent;
            parts.Icon.Foreground = on ? accent : UI.Dim;
            parts.Label.Foreground = on ? UI.Fg : UI.Dim;
            parts.Label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            parts.Line.Background = on ? accent : Brushes.Transparent;
        }

        _modeBadge.Child = UI.Icon(Art.Glyph(_mode), 14, Art.Ink);
        _modeTitle.Text = L.T(_mode.Name);
        _modeHint.Text = L.T(_mode.Hint);

        _runIcon.Text = Art.Glyph(_mode);
        _runLabel.Text = L.T(_mode.Name);
        AutomationProperties.SetName(_runBtn, L.T(_mode.Name));

        BuildOptions();
        RefreshInputSlot();
        RefreshResultSlot();

        if (!IsFileStudio) RunText();
    }

    void BuildOptions()
    {
        _optsWrap.Children.Clear();
        _optValues.Clear();
        _optSetters.Clear();

        if (_mode.Opts.Length == 0)
        {
            _optsCard.Visibility = Visibility.Collapsed;
            return;
        }

        _optsCard.Visibility = Visibility.Visible;
        var sample = ToolExamples.All.GetValueOrDefault(_mode.Id)?.Opts;

        for (int i = 0; i < _mode.Opts.Length; i++)
        {
            int k = i;
            var (label, val) = _mode.Opts[i];
            var col = new StackPanel { Margin = new Thickness(0, 0, 16, 6) };
            col.Children.Add(UI.T(label, 11.5, UI.Dim, true));

            if (val.Contains('|'))
            {
                var choices = val.Split('|');
                string cur = choices[0];
                var row = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
                void Paint()
                {
                    row.Children.Clear();
                    foreach (var choice in choices)
                    {
                        bool on = cur == choice;
                        var chip = UI.Btn(
                            UI.T(choice, 12, on ? Art.Ink : UI.Fg, on),
                            () => { cur = choice; Paint(); ScheduleText(); },
                            on ? Art.Tint(_studio.Cat) : UI.WinBg,
                            7,
                            new Thickness(10, 4, 10, 4));
                        chip.BorderBrush = on ? Art.Tint(_studio.Cat) : UI.WinSep;
                        chip.BorderThickness = new Thickness(1);
                        chip.Margin = new Thickness(0, 0, 5, 4);
                        AutomationProperties.SetName(chip, L.T(choice) + (on ? " ✓" : ""));
                        row.Children.Add(chip);
                    }
                }
                Paint();
                col.Children.Add(row);
                _optValues.Add(() => cur);
                _optSetters.Add(v => { if (choices.Contains(v)) { cur = v; Paint(); ScheduleText(); } });
            }
            else
            {
                var tb = new TextBox
                {
                    Text = val,
                    MinWidth = 140,
                    Height = 30,
                    FontSize = 12.5,
                    Foreground = UI.Fg,
                    CaretBrush = Brushes.White,
                    Background = UI.WinBg,
                    BorderBrush = UI.WinSep,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 0, 8, 0),
                    VerticalContentAlignment = VerticalAlignment.Center,
                };
                AutomationProperties.SetName(tb, L.T(label));

                var ex = sample != null && k < sample.Length ? sample[k] : null;
                var ghost = new TextBlock
                {
                    Text = ex == null ? "" : L.F("mis. {0}", L.T(ex)),
                    FontSize = 12,
                    Foreground = UI.Faint,
                    Margin = new Thickness(10, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                    Visibility = val.Length == 0 ? Visibility.Visible : Visibility.Collapsed,
                };
                tb.TextChanged += (_, _) =>
                {
                    ghost.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                    ScheduleText();
                };

                var slot = new Grid { Margin = new Thickness(0, 5, 0, 0) };
                slot.Children.Add(tb);
                slot.Children.Add(ghost);
                col.Children.Add(slot);
                _optValues.Add(() => tb.Text);
                _optSetters.Add(v => tb.Text = v);
            }

            _optsWrap.Children.Add(col);
        }
    }

    void RefreshInputSlot()
    {
        _inputActions.Children.Clear();

        if (IsFileStudio)
        {
            bool standalone = _mode.Launch != null && _mode.Id is not ("compress" or "duplicates");
            _acceptsTxt.Text = standalone ? "" : AcceptsText(_mode);
            _inputNote.Visibility = standalone ? Visibility.Visible : Visibility.Collapsed;
            _dropZone.Visibility = standalone ? Visibility.Collapsed : Visibility.Visible;
            if (standalone)
                _inputNote.Text = L.T("Alat ini tidak membutuhkan file — klik tombol di bawah untuk membuka jendelanya.");
            else
                RefreshFiles();
            return;
        }

        var sample = ToolExamples.All.GetValueOrDefault(_mode.Id);
        if (sample?.Input != null)
            _inputActions.Children.Add(SmallBtn("Contoh", () => ApplyExample(sample)));
        if (_mode.Text)
        {
            _inputActions.Children.Add(SmallBtn("Tempel", () =>
            {
                try { if (Clipboard.ContainsText()) _inBox.Text = Clipboard.GetText(); }
                catch (Exception ex) { App.Log(ex); }
            }));
            _inputActions.Children.Add(SmallBtn("Hapus", () => { _inBox.Clear(); _secBox.Clear(); _inBox.Focus(); }));
        }

        _acceptsTxt.Text = "";
        _inputNote.Visibility = _mode.Text ? Visibility.Collapsed : Visibility.Visible;
        _textInputsWrap.Visibility = _mode.Text ? Visibility.Visible : Visibility.Collapsed;
        if (!_mode.Text)
        {
            _inputNote.Text = L.T("Operasi ini membuat teks baru — atur opsi di bawah lalu klik tombol aksi.");
            return;
        }

        _inGhost.Text = L.T("Tempel atau ketik di sini.") + (sample?.Input == null ? "" : "\n\n" + L.T("Contoh:") + "\n" + L.T(sample.Input));
        bool hasSec = !string.IsNullOrEmpty(_mode.Second);
        _secLabel.Text = hasSec ? L.T(_mode.Second) : "";
        _secLabel.Visibility = ((Grid)_secBox.Parent).Visibility = hasSec ? Visibility.Visible : Visibility.Collapsed;
        if (hasSec)
            _secGhost.Text = L.T("Tempel atau ketik di sini.") + (sample?.Second == null ? "" : "\n" + L.T(sample.Second));
    }

    void ApplyExample(ToolExamples.Sample sample)
    {
        if (sample.Input != null) _inBox.Text = L.T(sample.Input);
        if (!string.IsNullOrEmpty(_mode.Second) && sample.Second != null) _secBox.Text = L.T(sample.Second);
        if (sample.Opts != null)
        {
            for (int i = 0; i < _optSetters.Count && i < sample.Opts.Length; i++)
                if (sample.Opts[i] != null) _optSetters[i](sample.Opts[i]);
        }
    }

    void RefreshResultSlot()
    {
        _ffmpegWarn.Visibility = _studio.Cat == "Media" && CaptureService.FindFfmpeg() == null
            ? Visibility.Visible
            : Visibility.Collapsed;

        _regenBtn.Visibility = _mode.Id is "uuid" or "lorem" ? Visibility.Visible : Visibility.Collapsed;
        _openFileBtn.Visibility = _openDirBtn.Visibility = !IsFileStudio || _lastPath == null ? Visibility.Collapsed : Visibility.Visible;

        if (!IsFileStudio)
        {
            _previewFrame.Visibility = Visibility.Collapsed;
            _previewLabel.Visibility = Visibility.Collapsed;
            _outBox.Visibility = Visibility.Visible;
            _copyBtn.Visibility = string.IsNullOrEmpty(_outBox.Text) ? Visibility.Collapsed : Visibility.Visible;
            _copyLabel.Text = L.T("Salin");
        }
        else
        {
            _outBox.Visibility = Visibility.Collapsed;
            _copyBtn.Visibility = Visibility.Collapsed;
            _status.Text = L.T("Hasil muncul di sini setelah dijalankan.");
            _status.Foreground = UI.Faint;
        }
    }

    // ---------- text execution ----------

    void ScheduleText()
    {
        if (IsFileStudio || _mode == null) return;
        _debounce.Stop();
        _debounce.Start();
    }

    void RunText()
    {
        if (_mode == null || _mode.Run == null || IsFileStudio) return;
        if (string.IsNullOrEmpty(_inBox.Text) && _mode.Text && _mode.Id is not ("timestamp" or "qr"))
        {
            _outBox.Text = "";
            _copyBtn.Visibility = Visibility.Collapsed;
            _status.Text = L.T("Hasil muncul di sini saat kamu mengetik.");
            _status.Foreground = UI.Faint;
            return;
        }
        try
        {
            if (_textUndo.Count == 0 || _textUndo.Peek() != _inBox.Text) _textUndo.Push(_inBox.Text);
            var opts = _optValues.Select(f => f()).ToArray();
            var res = _mode.Run(new ToolInput(_inBox.Text, _secBox.Text, Array.Empty<string>(), opts));
            _outBox.Text = res.Text ?? (res.Path ?? "");
            _copyBtn.Visibility = string.IsNullOrEmpty(_outBox.Text) ? Visibility.Collapsed : Visibility.Visible;
            _copyLabel.Text = L.T("Salin");
            _status.Text = res.Path != null ? L.F("Tersimpan: {0}", Path.GetFileName(res.Path)) : L.T("Selesai — salin hasil di bawah.");
            _status.Foreground = UI.Good;
        }
        catch (Exception ex)
        {
            _status.Text = L.T(ex.Message);
            _status.Foreground = UI.Bad;
        }
    }

    void CopyResult()
    {
        if (string.IsNullOrEmpty(_outBox.Text)) return;
        try { Clipboard.SetText(_outBox.Text); _copyLabel.Text = L.T("Disalin ✓"); }
        catch (Exception ex) { App.Log(ex); _copyLabel.Text = L.T("Gagal menyalin, coba lagi"); }
    }

    // ---------- file handling & execution ----------

    public Task AddFiles(string[] paths)
    {
        if (paths == null || paths.Length == 0 || !IsFileStudio || _mode == null) return Task.CompletedTask;
        var ok = paths.Where(p => (File.Exists(p) || Directory.Exists(p)) && ToolCatalog.Fits(_mode, p)).ToList();
        if (ok.Count == 0) return Task.CompletedTask;
        PushFileUndo();
        if (!_mode.Many) { _files.Clear(); _files.Add(ok[0]); }
        else foreach (var p in ok)
            if (!_files.Contains(p, StringComparer.OrdinalIgnoreCase))
                _files.Add(p);
        RefreshFiles();
        return Task.CompletedTask;
    }

    void PickFiles()
    {
        var filter = _mode?.Filter ?? _studio.Filter;
        var parts = filter.Split('|');
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = L.T(parts[0]) + "|" + parts[1],
            Multiselect = _mode?.Many ?? _studio.Many,
        };
        if (dlg.ShowDialog() == true) _ = AddFiles(dlg.FileNames);
    }

    void PickFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog();
        if (dlg.ShowDialog() == true) _ = AddFiles(new[] { dlg.FolderName });
    }

    static string AcceptsText(ToolDef tool)
    {
        if (tool?.Filter == null) return "";
        var patterns = tool.Filter.Split('|')[1];
        var kinds = patterns == "*.*"
            ? L.T("Semua jenis file")
            : string.Join(", ", patterns.Split(';').Select(p => Path.GetExtension(p).TrimStart('.').ToUpperInvariant()));
        string scope = tool.Folders ? "bisa file atau folder" : (tool.Many ? "bisa beberapa sekaligus" : "satu file");
        return kinds + " · " + L.T(scope);
    }

    static string DropTitle(ToolDef tool) => tool.Folders ? "Seret file atau folder ke sini" : tool.Filter?.Split('|')[0] switch
    {
        "Gambar" => "Seret gambar ke sini",
        "Gambar atau PDF" => "Seret gambar atau PDF ke sini",
        "PDF" => "Seret PDF ke sini",
        "Video" => "Seret video ke sini",
        "Audio" => "Seret audio ke sini",
        "ZIP" => "Seret file ZIP ke sini",
        _ => "Seret file ke sini",
    };

    void RefreshFiles()
    {
        if (!IsFileStudio || _mode == null) return;
        bool allowFolders = _mode.Folders || _studio.Folders;

        if (_files.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(0, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
            var badge = Art.Badge(_studio.Cat, Art.Glyph(_mode), 40);
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(badge);

            var title = UI.T(DropTitle(_mode), 15.5, UI.Fg, true);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 8, 0, 2);
            empty.Children.Add(title);

            var kinds = UI.T("", 11.5, UI.Dim);
            kinds.Text = AcceptsText(_mode);
            kinds.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(kinds);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 6) };
            var pick = UI.Btn(UI.T(_mode.Many ? "Pilih file…" : "Pilih satu file…", 12, Art.Ink, true), PickFiles, Art.Tint(_studio.Cat), 8, new Thickness(14, 6, 14, 6));
            btns.Children.Add(pick);
            if (allowFolders)
            {
                var folder = UI.Btn(UI.T("Pilih folder…", 12, UI.Fg), PickFolder, UI.WinBg, 8, new Thickness(12, 6, 12, 6));
                folder.BorderBrush = UI.WinSep;
                folder.BorderThickness = new Thickness(1);
                folder.Margin = new Thickness(8, 0, 0, 0);
                btns.Children.Add(folder);
            }
            empty.Children.Add(btns);

            var paste = UI.T("atau salin file lalu tekan Ctrl+V", 11, UI.Faint);
            paste.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(paste);

            _dropContent.Content = empty;
            ShowPreview(null, null);
            return;
        }

        var chosen = new StackPanel();
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        bar.Children.Add(UI.Btn(UI.T(_mode.Many ? "Tambah file…" : "Ganti file…", 12, UI.Fg, true), PickFiles, UI.WinBg, 7, new Thickness(10, 5, 10, 5)));
        if (allowFolders)
        {
            var folder = SmallBtn("Pilih folder…", PickFolder);
            bar.Children.Add(folder);
        }
        bar.Children.Add(SmallBtn("Bersihkan", () => { PushFileUndo(); _files.Clear(); RefreshFiles(); }, UI.Dim));
        chosen.Children.Add(bar);

        _fileThumbWrap.Children.Clear();
        foreach (var path in _files.Take(12)) _fileThumbWrap.Children.Add(MakeFileTile(path));
        if (_files.Count > 12)
        {
            var more = UI.T("", 11.5, UI.Dim);
            more.Text = L.F("dan {0} file lagi", _files.Count - 12);
            more.VerticalAlignment = VerticalAlignment.Center;
            more.Margin = new Thickness(4, 6, 0, 0);
            _fileThumbWrap.Children.Add(more);
        }
        (_fileThumbWrap.Parent as Panel)?.Children.Remove(_fileThumbWrap);   // still a child of the previous panel
        chosen.Children.Add(_fileThumbWrap);
        _dropContent.Content = chosen;

        var firstImg = _files.FirstOrDefault(p => File.Exists(p) && PdfSource.IsImage(p));
        ShowPreview(firstImg, firstImg != null ? "Pratinjau input" : null);
    }

    Border MakeFileTile(string path)
    {
        var col = new StackPanel { Width = 92 };
        var holder = new ContentControl
        {
            Width = 84,
            Height = 58,
            Focusable = false,
            Content = UI.Icon(Directory.Exists(path) ? "\uE8B7" : Art.Glyph(_mode), 24, Art.Tint(_studio.Cat)),
        };
        if (File.Exists(path) && PdfSource.IsImage(path))
        {
            var bmp = LoadThumb(path, 120);
            if (bmp != null) holder.Content = new Image { Source = bmp, Stretch = Stretch.Uniform };
        }
        col.Children.Add(holder);

        var name = UI.T("", 11, UI.Dim);
        name.Text = Path.GetFileName(path.TrimEnd('\\'));
        name.TextAlignment = TextAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(0, 4, 0, 0);
        col.Children.Add(name);

        return new Border
        {
            Background = UI.WinBg,
            BorderBrush = UI.WinSep,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 8, 8),
            ToolTip = path,
            Child = col,
        };
    }

    static BitmapImage LoadThumb(string path, int width)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = width;
            bi.UriSource = new Uri(Path.GetFullPath(path));
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch (Exception ex) { App.Log(ex); return null; }
    }

    void ShowPreview(string imagePath, string label)
    {
        if (imagePath == null || !File.Exists(imagePath) || !PdfSource.IsImage(imagePath))
        {
            _previewFrame.Visibility = Visibility.Collapsed;
            _previewLabel.Visibility = Visibility.Collapsed;
            _previewImg.Source = null;
            return;
        }
        var bmp = LoadThumb(imagePath, 520);
        if (bmp == null)
        {
            _previewFrame.Visibility = Visibility.Collapsed;
            _previewLabel.Visibility = Visibility.Collapsed;
            return;
        }
        _previewImg.Source = bmp;
        _previewLabel.Text = L.T(label ?? "Pratinjau");
        _previewLabel.Visibility = Visibility.Visible;
        _previewFrame.Visibility = Visibility.Visible;
    }

    void OnPrimaryAction()
    {
        if (IsFileStudio) _ = RunFileAsync();
        else RunText();
    }

    async Task RunFileAsync()
    {
        if (_busy || _mode == null) return;
        if (_mode.Launch != null)
        {
            if (_files.Count > 0 && _mode.Id == "compress") CompressPopup.Show(_files[0]);
            else if (_files.Count > 0 && _mode.Id == "duplicates") DupWindow.Show(_files[0]);
            else _mode.Launch();
            return;
        }
        if (_files.Count == 0)
        {
            _status.Text = L.T("Tambahkan file terlebih dahulu.");
            _status.Foreground = UI.Warn;
            return;
        }

        _busy = true;
        _runBtn.Opacity = .5;
        _runLabel.Text = L.T("Memproses…");
        _status.Text = L.T("Memproses…");
        _status.Foreground = UI.Dim;

        var files = _files.ToArray();
        var opts = _optValues.Select(f => f()).ToArray();
        try
        {
            var res = await Task.Run(() => _mode.Run(new ToolInput("", "", files, opts)));
            _lastPath = res.Path;
            _openFileBtn.Visibility = _openDirBtn.Visibility = _lastPath != null ? Visibility.Visible : Visibility.Collapsed;
            _status.Text = res.Text ?? (_lastPath != null ? L.F("Tersimpan: {0}", Path.GetFileName(_lastPath)) : "OK");
            _status.Foreground = UI.Good;

            if (_lastPath != null && File.Exists(_lastPath))
            {
                Shelf.Add(_lastPath);
                if (PdfSource.IsImage(_lastPath)) ShowPreview(_lastPath, "Pratinjau hasil");
            }
            if (!string.IsNullOrEmpty(res.Text))
            {
                _outBox.Text = res.Text;
                _outBox.Visibility = Visibility.Visible;
                _copyBtn.Visibility = Visibility.Visible;
                _copyLabel.Text = L.T("Salin");
            }
            else
            {
                _outBox.Visibility = Visibility.Collapsed;
                _copyBtn.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            _status.Text = L.T(ex.Message);
            _status.Foreground = UI.Bad;
        }
        finally
        {
            _busy = false;
            _runBtn.Opacity = 1;
            _runLabel.Text = L.T(_mode.Name);
        }
    }

    void PushFileUndo() => _fileUndo.Push(_files.ToArray());

    void Undo()
    {
        if (!IsFileStudio)
        {
            if (_textUndo.Count > 1) { _textUndo.Pop(); _inBox.Text = _textUndo.Peek(); }
        }
        else if (_fileUndo.Count > 0)
        {
            _files.Clear();
            _files.AddRange(_fileUndo.Pop());
            RefreshFiles();
        }
    }
}
