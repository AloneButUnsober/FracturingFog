// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/InspectorView.cs
//
// #2060 / #2061 — the shared inspector shell: a section rail (grouped, with
// an on/off switch and a "modified" dot per section), a settings search, a
// Basic / Advanced toggle, and PropertyRow rows (label · slider · typeable
// number · ↺ reset) built from FracturingFog.Inspector schema tables. Rows
// bind by property name to the DataContext (FractalParamsViewModel), so the
// existing view-model setters (clamping, ParamChanged, re-render) are unchanged.
// Modified values (≠ the default view model's) show in yellow with a reset
// button — the user is red/green colour-blind, so never red / green.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Inspector;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Schema-driven settings inspector (#2060 / #2061).</summary>
public sealed class InspectorView : UserControl
{
    private const double LabelWidth = 168;
    private const double RowWidth = 430;

    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#D0D0D0"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8A8A8A"));
    private static readonly IBrush RailSelected = new SolidColorBrush(Color.Parse("#4A4410"));
    private static readonly IBrush Transparent = Brushes.Transparent;

    private readonly IReadOnlyList<InspectorSection> _sections;
    private readonly Func<object?> _defaults;
    private readonly IReadOnlyDictionary<string, Action> _actions;
    private readonly string _settingsKey;

    private readonly StackPanel _rail = new() { Spacing = 1 };
    private readonly ScrollViewer _contentScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBox _search = new() { PlaceholderText = "Find a setting…", MinWidth = 220 };
    private readonly ToggleSwitch _advanced = new() { OnContent = "Advanced", OffContent = "Basic", Margin = new Thickness(10, 0, 0, 0) };

    private InspectorSection? _current;
    private object? _defaultVm;
    private INotifyPropertyChanged? _hooked;

    // Live markers: property → rows showing it; section → its rail dot.
    private readonly Dictionary<string, List<RowUi>> _rowsByProp = new(StringComparer.Ordinal);
    private readonly Dictionary<InspectorSection, Border> _dots = new();
    private readonly Dictionary<InspectorSection, Border> _railItems = new();
    private readonly List<Action> _liveUpdaters = new();

    private sealed class RowUi
    {
        public required InspectorRow Row { get; init; }
        public required TextBlock Label { get; init; }
        public required Button Reset { get; init; }
    }

    /// <param name="sections">Schema.</param>
    /// <param name="defaults">Factory for a view model holding default values (reset / modified).</param>
    /// <param name="actions">Action rows by key.</param>
    /// <param name="header">Extra content above the rail and rows (preset bar, banners).</param>
    /// <param name="settingsKey">Remembers the last section / Advanced state per inspector.</param>
    public InspectorView(IReadOnlyList<InspectorSection> sections, Func<object?> defaults,
        IReadOnlyDictionary<string, Action> actions, Control? header, string settingsKey)
    {
        _sections = sections;
        _defaults = defaults;
        _actions = actions;
        _settingsKey = settingsKey;

        _advanced.IsChecked = s_advanced.TryGetValue(settingsKey, out var adv) && adv;
        _advanced.IsCheckedChanged += (_, _) => { s_advanced[_settingsKey] = _advanced.IsChecked == true; Rebuild(); };
        _search.TextChanged += (_, _) => Rebuild();

        var top = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(_advanced, Dock.Right);
        top.Children.Add(_advanced);
        top.Children.Add(_search);

        var railScroll = new ScrollViewer
        {
            Content = _rail,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Width = 200,
            Background = new SolidColorBrush(Color.Parse("#161616")),
        };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        body.Children.Add(railScroll);
        Grid.SetColumn(_contentScroll, 1);
        body.Children.Add(_contentScroll);

        var root = new DockPanel { LastChildFill = true };
        if (header != null)
        {
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
        }
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(body);
        Content = root;

        DataContextChanged += (_, _) => OnDataContextChanged();
        AttachedToVisualTree += (_, _) => { if (!ReferenceEquals(_bound, DataContext)) OnDataContextChanged(); };
    }

    private object? _bound;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty && !ReferenceEquals(_bound, DataContext)) OnDataContextChanged();
    }

    private static readonly Dictionary<string, bool> s_advanced = new();
    private static readonly Dictionary<string, string> s_lastSection = new();

    private void OnDataContextChanged()
    {
        if (ReferenceEquals(_bound, DataContext) && _rail.Children.Count > 0) return;
        _bound = DataContext;
        if (DataContext == null) return;
        if (_hooked != null) _hooked.PropertyChanged -= OnVmPropertyChanged;
        _hooked = DataContext as INotifyPropertyChanged;
        if (_hooked != null) _hooked.PropertyChanged += OnVmPropertyChanged;
        try { _defaultVm = _defaults(); } catch { _defaultVm = null; }
        BuildRail();
        var last = s_lastSection.TryGetValue(_settingsKey, out var k) ? _sections.FirstOrDefault(s => s.Key == k) : null;
        Select(last ?? _sections.FirstOrDefault());
    }

    // ── Property access ─────────────────────────────────────────────────────

    private static PropertyInfo? Prop(object? o, string? name)
        => o == null || name == null ? null : o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);

    private static object? Read(object? o, string? name)
    {
        try { return Prop(o, name)?.GetValue(o); } catch { return null; }
    }

    private void Write(string name, object? value)
    {
        var p = Prop(DataContext, name);
        if (p == null || !p.CanWrite) return;
        try
        {
            object? v = value;
            if (v != null && p.PropertyType != v.GetType())
            {
                var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
                v = t.IsEnum ? Enum.ToObject(t, v) : Convert.ChangeType(v, t, System.Globalization.CultureInfo.InvariantCulture);
            }
            p.SetValue(DataContext, v);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Inspector] Could not set {name}: {ex.Message}");
        }
    }

    private bool IsModified(InspectorRow row)
        => row.HasValue && _defaultVm != null && !ReliefQualityLadder.SameValue(Read(DataContext, row.Prop), Read(_defaultVm, row.Prop));

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != null && _rowsByProp.TryGetValue(e.PropertyName, out var rows))
            foreach (var r in rows) UpdateMarker(r);
        foreach (var u in _liveUpdaters) u();
        UpdateDots();
    }

    private void UpdateMarker(RowUi r)
    {
        bool mod = IsModified(r.Row);
        r.Label.Foreground = mod ? Yellow : LabelBrush;
        r.Reset.IsVisible = mod;
    }

    private void UpdateDots()
    {
        foreach (var (section, dot) in _dots)
            dot.Background = section.Rows.Any(IsModified) ? Yellow : Transparent;
    }

    // ── Rail ────────────────────────────────────────────────────────────────

    private void BuildRail()
    {
        _rail.Children.Clear();
        _dots.Clear();
        _railItems.Clear();
        string? group = null;
        foreach (var s in _sections)
        {
            if (s.Group != group)
            {
                group = s.Group;
                _rail.Children.Add(new TextBlock
                {
                    Text = group.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeight.Bold,
                    Foreground = new SolidColorBrush(Color.Parse("#C8C864")), Margin = new Thickness(8, 8, 0, 2),
                });
            }
            var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Transparent, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(dot, "Changed from the default");
            var title = new TextBlock { Text = s.Title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            line.Children.Add(dot);
            Grid.SetColumn(title, 1);
            line.Children.Add(title);
            if (s.SwitchProp != null)
            {
                var sw = new ToggleSwitch { OnContent = null, OffContent = null, MinWidth = 0, Margin = new Thickness(0, -4, -6, -4), VerticalAlignment = VerticalAlignment.Center };
                sw.Bind(ToggleButton.IsCheckedProperty, new Binding(s.SwitchProp) { Mode = BindingMode.TwoWay });
                if (s.SwitchEnabledWhen != null) BindCondition(sw, IsEnabledProperty, s.SwitchEnabledWhen);
                ToolTip.SetTip(sw, $"{s.Title} on / off");
                Grid.SetColumn(sw, 2);
                line.Children.Add(sw);
            }
            var item = new Border { Child = line, Padding = new Thickness(8, 5), Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand), Background = Transparent };
            var sec = s;
            item.PointerPressed += (_, e) =>
            {
                if (e.Source is Visual v && v.FindAncestorOfType<ToggleSwitch>(includeSelf: true) != null) return;
                _search.Text = "";
                Select(sec);
            };
            if (s.VisibleWhen != null) BindCondition(item, IsVisibleProperty, s.VisibleWhen);
            _dots[s] = dot;
            _railItems[s] = item;
            _rail.Children.Add(item);
        }
        UpdateDots();
    }

    private void Select(InspectorSection? s)
    {
        _current = s;
        if (s != null) s_lastSection[_settingsKey] = s.Key;
        foreach (var (sec, item) in _railItems) item.Background = ReferenceEquals(sec, s) ? RailSelected : Transparent;
        Rebuild();
    }

    // ── Content ─────────────────────────────────────────────────────────────

    private bool ShowAdvanced => _advanced.IsChecked == true;

    private void Rebuild()
    {
        _rowsByProp.Clear();
        _liveUpdaters.Clear();
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(4, 4, 12, 12) };
        string q = _search.Text ?? "";
        if (!string.IsNullOrWhiteSpace(q))
        {
            int hits = 0;
            foreach (var s in _sections)
            {
                var rows = s.Rows.Where(r => r.Matches(q, s)).ToList();
                if (rows.Count == 0) continue;
                hits += rows.Count;
                panel.Children.Add(SectionHeader(s, clickable: true));
                panel.Children.Add(RowsPanel(s, rows, flat: true));
            }
            if (hits == 0) panel.Children.Add(new TextBlock { Text = "No setting matches.", Foreground = Dim, Margin = new Thickness(4) });
        }
        else if (_current != null)
        {
            var s = _current;
            panel.Children.Add(SectionHeader(s, clickable: false));
            if (s.Note != null) panel.Children.Add(NoteText(s.Note));
            var rows = s.Rows.Where(r => ShowAdvanced || !r.Advanced).ToList();
            var cards = s.Cards;
            if (cards.Count > 0)
            {
                var tabs = new TabControl { Margin = new Thickness(0, 0, 0, 6) };
                foreach (var card in cards)
                    tabs.Items.Add(new TabItem { Header = card, Content = RowsPanel(s, rows.Where(r => r.Card == card).ToList(), flat: false) });
                panel.Children.Add(tabs);
            }
            panel.Children.Add(RowsPanel(s, rows.Where(r => r.Card == null).ToList(), flat: false));
            int hidden = s.Rows.Count(r => r.Advanced) - rows.Count(r => r.Advanced);
            if (hidden > 0)
                panel.Children.Add(new TextBlock { Text = $"{hidden} more setting(s) under Advanced.", Foreground = Dim, FontSize = 11, Margin = new Thickness(4, 6, 0, 0) });
        }
        _contentScroll.Content = panel;
        foreach (var list in _rowsByProp.Values) foreach (var r in list) UpdateMarker(r);
        foreach (var u in _liveUpdaters) u();
        UpdateDots();
    }

    private Control SectionHeader(InspectorSection s, bool clickable)
    {
        var t = new TextBlock { Text = s.Title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Yellow, Margin = new Thickness(0, 6, 0, 4) };
        if (clickable)
        {
            t.Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand);
            ToolTip.SetTip(t, "Open this section");
            t.PointerPressed += (_, _) => { _search.Text = ""; Select(s); };
        }
        return t;
    }

    private static TextBlock NoteText(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontSize = 12, Margin = new Thickness(2, 0, 0, 6),
    };

    private Control RowsPanel(InspectorSection s, IReadOnlyList<InspectorRow> rows, bool flat)
    {
        // Rows wrap into two columns when the window is wide.
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var r in rows)
        {
            var c = BuildRow(s, r);
            if (c != null) wrap.Children.Add(c);
        }
        return wrap;
    }

    private void BindCondition(Control c, AvaloniaProperty target, string condition)
    {
        var (prop, negate) = InspectorCondition.Parse(condition);
        c.Bind(target, new Binding(prop) { Converter = negate ? BoolConverters.Not : null, FallbackValue = true });
    }

    private Control? BuildRow(InspectorSection s, InspectorRow r)
    {
        Control editor;
        bool wide = false;
        switch (r.Kind)
        {
            case RowKind.Note:
            {
                var note = NoteText(r.Label);
                if (r.Highlight) note.Foreground = Yellow;
                var nb = new Border { Width = RowWidth * 2, Child = note };
                if (r.VisibleWhen != null) BindCondition(nb, IsVisibleProperty, r.VisibleWhen);
                return nb;
            }
            case RowKind.Status:
            {
                var st = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = r.Highlight ? Yellow : Dim,
                    VerticalAlignment = VerticalAlignment.Center, FontFamily = r.Prop == "ReliefMeshPrintStatus" ? new FontFamily("Consolas, monospace") : FontFamily.Default,
                };
                st.Bind(TextBlock.TextProperty, new Binding(r.Prop!));
                editor = st;
                wide = true;
                break;
            }
            case RowKind.Slider:
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,92") };
                var sl = new Slider { Minimum = r.Min ?? 0, Maximum = r.Max ?? 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                sl.Bind(RangeBase.ValueProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay });
                var nud = Number(r, r.Min, r.Max);
                Grid.SetColumn(nud, 1);
                g.Children.Add(sl);
                g.Children.Add(nud);
                editor = g;
                break;
            }
            case RowKind.Number:
                editor = Number(r, r.Min, r.Max);
                break;
            case RowKind.Toggle:
            {
                var ts = new ToggleSwitch { OnContent = null, OffContent = null, MinWidth = 0 };
                ts.Bind(ToggleButton.IsCheckedProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay });
                editor = ts;
                break;
            }
            case RowKind.Choice:
            {
                var cb = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
                if (r.Items != null) cb.Bind(ItemsControl.ItemsSourceProperty, new Binding(r.Items));
                cb.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay });
                editor = cb;
                break;
            }
            case RowKind.Text:
            {
                var tb = new TextBox();
                tb.Bind(TextBox.TextProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
                editor = tb;
                break;
            }
            case RowKind.Color:
                editor = ColorEditor(r);
                break;
            case RowKind.Command:
            {
                var b = new Button { Content = r.Label, HorizontalAlignment = HorizontalAlignment.Left };
                b.Bind(Button.CommandProperty, new Binding(r.Prop!));
                editor = b;
                break;
            }
            case RowKind.Action:
            {
                var b = new Button { Content = r.Label, HorizontalAlignment = HorizontalAlignment.Left };
                b.Click += (_, _) => { if (r.Prop != null && _actions.TryGetValue(r.Prop, out var a)) a(); };
                editor = b;
                break;
            }
            case RowKind.Dial:
            {
                var d = new DirectionDial
                {
                    Degrees = r.DialDegrees,
                    AzimuthMin = r.Min ?? -Math.PI, AzimuthMax = r.Max ?? Math.PI,
                    ElevationMin = r.Min2 ?? 0, ElevationMax = r.Max2 ?? Math.PI / 2,
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                d.Bind(DirectionDial.AzimuthProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay });
                d.Bind(DirectionDial.ElevationProperty, new Binding(r.Prop2!) { Mode = BindingMode.TwoWay });
                editor = d;
                break;
            }
            case RowKind.Ladder:
                editor = Ladder();
                wide = true;
                break;
            default:
                return null;
        }

        bool labelled = r.Kind is not (RowKind.Command or RowKind.Action);
        var label = new TextBlock
        {
            Text = labelled ? r.Label : "", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Foreground = LabelBrush, Margin = new Thickness(0, 0, 8, 0),
        };
        var reset = new Button
        {
            Content = "↺", Padding = new Thickness(5, 0), FontSize = 13, IsVisible = false, Background = Transparent,
            Foreground = Yellow, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0),
        };
        ToolTip.SetTip(reset, "Reset to default");
        reset.Click += (_, _) =>
        {
            if (r.Prop != null && _defaultVm != null) Write(r.Prop, Read(_defaultVm, r.Prop));
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*,26"),
            Width = wide ? RowWidth * 2 : RowWidth, Margin = new Thickness(0, 2, 10, 2), MinHeight = 28,
        };
        grid.Children.Add(label);
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        Grid.SetColumn(reset, 2);
        grid.Children.Add(reset);
        if (r.Tip != null) { ToolTip.SetTip(label, r.Tip); ToolTip.SetTip(editor, r.Tip); }
        if (r.VisibleWhen != null) BindCondition(grid, IsVisibleProperty, r.VisibleWhen);
        if (r.EnabledWhen != null) BindCondition(editor, IsEnabledProperty, r.EnabledWhen);
        if (s.SwitchProp != null && r.Prop != s.SwitchProp) BindCondition(grid, IsEnabledProperty, s.SwitchProp);

        if (r.HasValue && r.Prop != null)
        {
            var ui = new RowUi { Row = r, Label = label, Reset = reset };
            if (!_rowsByProp.TryGetValue(r.Prop, out var list)) _rowsByProp[r.Prop] = list = new List<RowUi>();
            list.Add(ui);
        }
        return grid;
    }

    private NumericUpDown Number(InspectorRow r, double? min, double? max)
    {
        double lo = min ?? double.MinValue, hi = max ?? double.MaxValue;
        double step = r.Step ?? (min.HasValue && max.HasValue ? NiceStep((hi - lo) / 100) : 0.1);
        var nud = new NumericUpDown
        {
            Minimum = (decimal)Math.Max(lo, (double)decimal.MinValue / 2),
            Maximum = (decimal)Math.Min(hi, (double)decimal.MaxValue / 2),
            Increment = (decimal)step,
            FormatString = r.Format ?? FormatFor(step),
            ShowButtonSpinner = r.Kind == RowKind.Number,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinWidth = 80,
        };
        nud.Bind(NumericUpDown.ValueProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay });
        return nud;
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0) return 0.01;
        double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double m = raw / p;
        return (m < 2 ? 1 : m < 5 ? 2 : 5) * p;
    }

    private static string FormatFor(double step)
    {
        if (step >= 1) return "F0";
        int d = Math.Clamp((int)Math.Ceiling(-Math.Log10(step)), 1, 4);
        return "F" + d;
    }

    private Control ColorEditor(InspectorRow r)
    {
        var swatch = new Button { Width = 30, Height = 22, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0) };
        ToolTip.SetTip(swatch, "Pick a colour");
        // Colour properties are AARRGGBB hex strings, or packed uint (per-light colours).
        bool isUint = Prop(DataContext, r.Prop)?.PropertyType == typeof(uint);
        var text = new TextBox { FontFamily = new FontFamily("Consolas, monospace") };
        text.Bind(TextBox.TextProperty, new Binding(r.Prop!)
        {
            Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            Converter = isUint ? UIntHexConverter.Instance : null,
        });
        var picker = new ColorView { IsAlphaEnabled = true, Width = 300 };
        var flyout = new Flyout { Content = picker };
        swatch.Flyout = flyout;
        bool syncing = false;
        void Sync()
        {
            var c = ReadColor(r.Prop);
            swatch.Background = new SolidColorBrush(c);
            syncing = true;
            picker.Color = c;
            syncing = false;
        }
        flyout.Opening += (_, _) => Sync();
        picker.ColorChanged += (_, e) =>
        {
            if (syncing) return;
            var c = e.NewColor;
            if (isUint) Write(r.Prop!, c.ToUInt32());
            else Write(r.Prop!, $"{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}");
            swatch.Background = new SolidColorBrush(c);
        };
        _liveUpdaters.Add(() => swatch.Background = new SolidColorBrush(ReadColor(r.Prop)));
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        g.Children.Add(swatch);
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        return g;
    }

    private Color ReadColor(string? prop)
        => Read(DataContext, prop) switch
        {
            uint u => Color.FromUInt32(u),
            string h => ParseHex(h),
            _ => Colors.Gray,
        };

    private sealed class UIntHexConverter : IValueConverter
    {
        public static readonly UIntHexConverter Instance = new();
        public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => value is uint u ? u.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) : value?.ToString();
        public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        {
            string h = (value as string ?? "").Trim().TrimStart('#');
            if (h.Length == 6) h = "FF" + h;
            return uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : BindingOperations.DoNothing;
        }
    }

    /// <summary>"AARRGGBB" (or "#…", or "RRGGBB") → colour; grey when unparsable.</summary>
    internal static Color ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return Colors.Gray;
        hex = hex.Trim().TrimStart('#');
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
        if (hex.Length == 6) hex = "FF" + hex;
        return uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var v) ? Color.FromUInt32(v) : Colors.Gray;
    }

    private Control Ladder()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var state = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Dim, Margin = new Thickness(6, 0, 0, 0) };
        var buttons = new List<(ToggleButton B, ReliefQualityLadder.Rung R)>();
        foreach (var rung in ReliefQualityLadder.Rungs)
        {
            var b = new ToggleButton { Content = rung.Name, Padding = new Thickness(12, 3) };
            ToolTip.SetTip(b, rung.Tip);
            var rr = rung;
            b.Click += (_, _) =>
            {
                foreach (var kv in rr.Values) Write(kv.Key, kv.Value);
                Refresh();
            };
            buttons.Add((b, rung));
            row.Children.Add(b);
        }
        row.Children.Add(state);
        void Refresh()
        {
            string cls = ReliefQualityLadder.Classify(p => Read(DataContext, p));
            foreach (var (b, rung) in buttons) b.IsChecked = rung.Name == cls;
            state.Text = cls == "Custom" ? "Custom" : "";
        }
        _liveUpdaters.Add(Refresh);
        return row;
    }
}
