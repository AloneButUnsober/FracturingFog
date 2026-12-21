// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/InspectorView.cs
//
// #2060 / #2061 — the shared inspector shell, laid out like design boards 6
// and 7 (Docs/Design/UI-Redesign-2026-11/images): a top bar (the form's own
// preset controls, "Find a setting… (Ctrl+F)"), a grouped section rail (on/off
// switch + yellow "changed" dot per section), a section head ("↺ Reset
// section"), rows of
// label · slider · typeable value · ↺ (two columns when wide), per-light cards
// with the direction dial beside their rows, horizontal strips (Animate),
// segmented buttons for short choice lists, and a footer with the number of
// settings changed from default plus the form's own buttons.
//
// Rows are built from FracturingFog.Inspector schema tables and bind by
// property name to the DataContext (FractalParamsViewModel), so the existing
// view-model setters (clamping, ParamChanged, re-render) are unchanged.
// Changed values are yellow — the user is red/green colour-blind.
//
// #2115: there is no Basic / Advanced filter. Every row shows; the boards'
// "+N advanced" disclosure confused users (settings looked missing).

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Inspector;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.Themes;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Schema-driven settings inspector (#2060 / #2061).</summary>
public sealed class InspectorView : UserControl, IWorkspacePanelState
{
    private const double TwoColumnsFrom = 980;

    /// <summary>#2066: below this width (a workspace panel is ~440 px) the inspector
    /// switches to its compact layout by itself.</summary>
    public const double CompactBelow = 560;

    // Full layout: 170 label · slider · 84 value · ↺. Compact: 104 · slider · 60, no ↺.
    private double LabelWidth => _compact ? 104 : 170;
    private double ValueWidth => _compact ? 60 : 84;

    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#DCDCDC"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    private static readonly IBrush Off = new SolidColorBrush(Color.Parse("#777777"));

    private readonly IReadOnlyList<InspectorSection> _sections;
    private readonly Func<object?> _defaults;
    private readonly IReadOnlyDictionary<string, Action> _actions;
    private readonly string _settingsKey;

    private readonly StackPanel _rail = new() { Spacing = 2, Margin = new Thickness(8, 10, 8, 10) };
    private readonly ScrollViewer _contentScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBox _search = new() { PlaceholderText = "Find a setting… (Ctrl+F)", Width = 280, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _footerText = new() { Foreground = Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

    // #2066 compact layout pieces. The form's header, the search box, the banner
    // and the content scroller are single controls moved between the two roots.
    private bool _compact;
    private readonly Control? _header;
    private readonly Control? _banner;
    private readonly DockPanel _fullRoot = new() { LastChildFill = true };
    private readonly DockPanel _compactRoot = new() { LastChildFill = true };
    private readonly ContentControl _headerSlotFull = new();
    private readonly ContentControl _headerSlotCompact = new();
    private readonly ContentControl _searchSlotFull = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _searchSlotCompact = new() { Padding = new Thickness(10, 0, 10, 8), IsVisible = false };
    private readonly ContentControl _bannerSlotFull = new();
    private readonly ContentControl _bannerSlotCompact = new();
    private readonly ContentControl _bodySlotFull = new();
    private readonly ContentControl _bodySlotCompact = new();
    private readonly ComboBox _sectionCombo = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
    private readonly ToggleSwitch _compactSwitch = new() { OnContent = null, OffContent = null, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -6, -8, -6) };
    private readonly List<InspectorSection> _comboSections = new();
    private bool _syncingCombo;
    private string? _pendingSection;
    private double? _pendingScroll;

    private InspectorSection? _current;
    private object? _defaultVm;
    private object? _bound;
    private INotifyPropertyChanged? _hooked;
    private string? _currentCard;

    private readonly Dictionary<string, List<RowUi>> _rowsByProp = new(StringComparer.Ordinal);
    private readonly Dictionary<InspectorSection, Border> _dots = new();
    private readonly Dictionary<InspectorSection, Border> _railItems = new();
    private readonly List<Action> _liveUpdaters = new();
    private readonly List<WrapPanel> _wraps = new();

    private sealed class RowUi
    {
        public required InspectorRow Row { get; init; }
        public required TextBlock Label { get; init; }
        public required Button Reset { get; init; }
        public NumericUpDown? Value { get; init; }
    }

    /// <param name="sections">Schema.</param>
    /// <param name="defaults">Factory for a view model holding default values (reset / changed markers).</param>
    /// <param name="actions">Action rows by key.</param>
    /// <param name="header">The form's own controls at the left of the top bar (presets…).</param>
    /// <param name="settingsKey">Remembers the last section per inspector.</param>
    /// <param name="footerButtons">The form's own buttons at the right of the footer.</param>
    /// <param name="banner">Optional strip above the top bar (context advisories).</param>
    public InspectorView(IReadOnlyList<InspectorSection> sections, Func<object?> defaults,
        IReadOnlyDictionary<string, Action> actions, Control? header, string settingsKey,
        Control? footerButtons = null, Control? banner = null)
    {
        _sections = sections;
        _defaults = defaults;
        _actions = actions;
        _settingsKey = settingsKey;
        _header = header;
        _banner = banner;
        RedesignTheme.Apply(this);

        _search.TextChanged += (_, _) => Rebuild();

        // ── Top bar ──
        var searchBox = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), VerticalAlignment = VerticalAlignment.Center };
        searchBox.Children.Add(new TextBlock { Text = "⌕", Foreground = Dim, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_searchSlotFull, 1);
        searchBox.Children.Add(_searchSlotFull);
        // Header left, search right (board 6/7). When the window
        // is too narrow for both, the right group drops to a second line instead
        // of overlapping the form's own buttons.
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { searchBox } };
        var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 12 };
        if (header != null) topGrid.Children.Add(_headerSlotFull);
        topGrid.Children.Add(right);
        void Flow(double width)
        {
            double need = (header?.DesiredSize.Width ?? 0) + right.DesiredSize.Width + 40;
            bool wrap = header != null && width > 0 && width < need;
            Grid.SetRow(right, wrap ? 1 : 0);
            Grid.SetColumn(right, wrap ? 0 : 1);
            Grid.SetColumnSpan(right, wrap ? 2 : 1);
            right.HorizontalAlignment = wrap ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            right.Margin = new Thickness(0, wrap ? 8 : 0, 0, 0);
        }
        Flow(0);
        topGrid.SizeChanged += (_, e) => Flow(e.NewSize.Width);
        var top = new Border { Classes = { "topbar" }, Child = topGrid };

        // ── Footer ──
        var footGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footGrid.Children.Add(_footerText);
        if (footerButtons != null)
        {
            Grid.SetColumn(footerButtons, 1);
            footGrid.Children.Add(footerButtons);
        }
        var foot = new Border { Classes = { "footer" }, Child = footGrid };

        // ── Body ──
        var railScroll = new ScrollViewer
        {
            Content = _rail,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Width = 232,
            Background = new SolidColorBrush(Color.Parse("#1A1A1A")),
        };
        var railBorder = new Border { Child = railScroll, BorderBrush = new SolidColorBrush(Color.Parse("#3A3A3A")), BorderThickness = new Thickness(0, 0, 1, 0) };
        _contentScroll.Background = new SolidColorBrush(Color.Parse("#141414"));
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        body.Children.Add(railBorder);
        Grid.SetColumn(_bodySlotFull, 1);
        body.Children.Add(_bodySlotFull);
        _contentScroll.SizeChanged += (_, _) => UpdateColumns();

        var root = _fullRoot;
        DockPanel.SetDock(_bannerSlotFull, Dock.Top); root.Children.Add(_bannerSlotFull);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);
        root.Children.Add(body);

        BuildCompactRoot();
        PlaceShared();
        Content = _fullRoot;
        SizeChanged += (_, e) =>
        {
            bool c = e.NewSize.Width > 0 && e.NewSize.Width < CompactBelow;
            if (c != _compact) SetCompact(c);
        };

        DataContextChanged += (_, _) => OnDataContextChanged();
        AttachedToVisualTree += (_, _) => { if (!ReferenceEquals(_bound, DataContext)) OnDataContextChanged(); };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F && (e.KeyModifiers & KeyModifiers.Control) != 0)
            {
                if (_compact) _searchSlotCompact.IsVisible = true;
                _search.Focus();
                _search.SelectAll();
                e.Handled = true;
            }
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    // ── Contextual help (#2093) ─────────────────────────────────────────────

    private string? _helpTopic;
    private IReadOnlyDictionary<string, string>? _sectionHelp;

    /// <summary>
    /// The form's Help.Topic and its section → guide heading map
    /// (<see cref="InspectorSchemas.SectionTopic"/>). Each section and every
    /// row in it then carries "form#heading", so F1, Shift+F1 and right-click
    /// open the guide there with the row's name, range and default.
    /// </summary>
    public void SetHelp(string formTopic, IReadOnlyDictionary<string, string>? sectionHelp)
    {
        _helpTopic = formTopic;
        _sectionHelp = sectionHelp;
        Controls.Help.SetTopic(this, formTopic);
        Rebuild();
    }

    private string? SectionTopic(InspectorSection s)
        => _helpTopic == null ? null : InspectorSchemas.SectionTopic(_helpTopic, _sectionHelp, s.Key);

    // Topic, name and default on a row's parts (the label and the editor
    // carry it too, so their tooltips end with "F1 · More help").
    private void TagRowHelp(InspectorSection s, InspectorRow r, params Control?[] parts)
    {
        if (SectionTopic(s) is not { } topic) return;
        string? dflt = null;
        if (r.HasValue && r.Prop != null && _defaultVm != null)
        {
            try { dflt = DefaultText(Read(_defaultVm, r.Prop), r); } catch { }
        }
        foreach (var c in parts)
        {
            if (c == null) continue;
            Controls.Help.SetTopic(c, topic);
            Controls.Help.SetLabel(c, r.Label);
            if (dflt != null) Controls.Help.SetDefault(c, dflt);
        }
    }

    private static string? DefaultText(object? v, InspectorRow r) => v switch
    {
        null => null,
        bool b => b ? "on" : "off",
        double d => (d * (r.Scale ?? 1)).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + (r.Unit ?? ""),
        float f => ((double)f * (r.Scale ?? 1)).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + (r.Unit ?? ""),
        int i => i.ToString(System.Globalization.CultureInfo.InvariantCulture) + (r.Unit ?? ""),
        decimal m => ((double)m * (r.Scale ?? 1)).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + (r.Unit ?? ""),
        string str => str.Length == 0 ? null : str,
        _ => v.ToString(),
    };

    // ── Compact layout (#2066) ──────────────────────────────────────────────

    /// <summary>True while the narrow (workspace panel) layout is showing.</summary>
    public bool IsCompact => _compact;

    // One header instead of the rail: ‹ [Section · n / N ▾] › · switch · ⌕ · ⋯.
    // The form's own header (presets, Open Lighting & FX…) sits at the bottom;
    // Defaults / Close move into ⋯ and the window's close button.
    private void BuildCompactRoot()
    {
        var prev = new Button { Classes = { "ffbtn" }, Content = "‹", Padding = new Thickness(8, 4) };
        ToolTip.SetTip(prev, "Previous section");
        prev.Click += (_, _) => StepSection(-1);
        var next = new Button { Classes = { "ffbtn" }, Content = "›", Padding = new Thickness(8, 4) };
        ToolTip.SetTip(next, "Next section");
        next.Click += (_, _) => StepSection(+1);
        _sectionCombo.SelectionChanged += (_, _) =>
        {
            if (_syncingCombo) return;
            int i = _sectionCombo.SelectedIndex;
            if (i >= 0 && i < _comboSections.Count) { _search.Text = ""; Select(_comboSections[i]); }
        };
        _sectionCombo.DropDownOpened += (_, _) => SyncCompactHeader();
        ToolTip.SetTip(_compactSwitch, "This section on / off");
        _compactSwitch.AttachedToVisualTree += (_, _) => BindCompactSwitch();

        var find = new ToggleButton { Classes = { "ffbtn" }, Content = "⌕", Padding = new Thickness(8, 4) };
        ToolTip.SetTip(find, "Find a setting (Ctrl+F)");
        find.IsCheckedChanged += (_, _) =>
        {
            _searchSlotCompact.IsVisible = find.IsChecked == true;
            if (find.IsChecked == true) _search.Focus(); else _search.Text = "";
        };
        var more = new Button { Classes = { "ffbtn" }, Content = "⋯", Padding = new Thickness(8, 4) };
        ToolTip.SetTip(more, "Reset section, reset all");
        more.Click += (_, _) => CompactMenu().ShowAt(more);

        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto,Auto"), ColumnSpacing = 6 };
        bar.Children.Add(prev);
        Grid.SetColumn(_sectionCombo, 1); bar.Children.Add(_sectionCombo);
        Grid.SetColumn(next, 2); bar.Children.Add(next);
        Grid.SetColumn(_compactSwitch, 3); bar.Children.Add(_compactSwitch);
        Grid.SetColumn(find, 4); bar.Children.Add(find);
        Grid.SetColumn(more, 5); bar.Children.Add(more);
        var top = new Border { Child = bar, Padding = new Thickness(10, 8), BorderBrush = new SolidColorBrush(Color.Parse("#3A3A3A")), BorderThickness = new Thickness(0, 0, 0, 1) };

        var bottom = new Border { Child = _headerSlotCompact, Padding = new Thickness(10, 8), BorderBrush = new SolidColorBrush(Color.Parse("#3A3A3A")), BorderThickness = new Thickness(0, 1, 0, 0) };
        bottom.Bind(IsVisibleProperty, new Binding(nameof(ContentControl.Content)) { Source = _headerSlotCompact, Converter = ObjectConverters.IsNotNull });

        DockPanel.SetDock(_bannerSlotCompact, Dock.Top); _compactRoot.Children.Add(_bannerSlotCompact);
        DockPanel.SetDock(top, Dock.Top); _compactRoot.Children.Add(top);
        DockPanel.SetDock(_searchSlotCompact, Dock.Top); _compactRoot.Children.Add(_searchSlotCompact);
        DockPanel.SetDock(bottom, Dock.Bottom); _compactRoot.Children.Add(bottom);
        _compactRoot.Children.Add(_bodySlotCompact);
    }

    // Puts the shared controls into the slots of the layout that is showing.
    private void PlaceShared()
    {
        _headerSlotFull.Content = null; _headerSlotCompact.Content = null;
        _searchSlotFull.Content = null; _searchSlotCompact.Child = null;
        _bannerSlotFull.Content = null; _bannerSlotCompact.Content = null;
        _bodySlotFull.Content = null; _bodySlotCompact.Content = null;
        if (_compact)
        {
            _headerSlotCompact.Content = _header;
            _searchSlotCompact.Child = _search;
            _bannerSlotCompact.Content = _banner;
            _bodySlotCompact.Content = _contentScroll;
        }
        else
        {
            _headerSlotFull.Content = _header;
            _searchSlotFull.Content = _search;
            _bannerSlotFull.Content = _banner;
            _bodySlotFull.Content = _contentScroll;
        }
        _search.Width = _compact ? double.NaN : 280;
    }

    private void SetCompact(bool compact)
    {
        _compact = compact;
        Content = null;
        PlaceShared();
        Content = compact ? _compactRoot : _fullRoot;
        if (!compact) _searchSlotCompact.IsVisible = false;
        SyncCompactHeader();
        Rebuild();
    }

    private IReadOnlyList<InspectorSection> VisibleSections()
        => _sections.Where(s => !_railItems.TryGetValue(s, out var item) || item.IsVisible).ToList();

    private void StepSection(int delta)
    {
        var list = VisibleSections();
        if (list.Count == 0) return;
        int i = _current == null ? -1 : list.ToList().IndexOf(_current);
        int n = ((i + delta) % list.Count + list.Count) % list.Count;
        _search.Text = "";
        Select(list[n]);
    }

    private void SyncCompactHeader()
    {
        var list = VisibleSections();
        _syncingCombo = true;
        try
        {
            _comboSections.Clear();
            _comboSections.AddRange(list);
            var items = new List<string>();
            for (int i = 0; i < list.Count; i++) items.Add($"{list[i].Title}   {i + 1} / {list.Count}");
            _sectionCombo.ItemsSource = items;
            _sectionCombo.SelectedIndex = _current == null ? -1 : list.ToList().IndexOf(_current);
        }
        finally { _syncingCombo = false; }
        BindCompactSwitch();
    }

    private void BindCompactSwitch()
    {
        var prop = _current?.SwitchProp;
        _compactSwitch.IsVisible = prop != null;
        if (prop == null || !_compactSwitch.IsAttachedToVisualTree() || DataContext == null) return;
        _compactSwitch.Bind(ToggleButton.IsCheckedProperty, new Binding(prop) { Mode = BindingMode.TwoWay });
        if (_current!.SwitchEnabledWhen != null) BindCondition(_compactSwitch, IsEnabledProperty, _current.SwitchEnabledWhen);
        else _compactSwitch.IsEnabled = true;
    }

    private MenuFlyout CompactMenu()
    {
        var flyout = new MenuFlyout();
        if (_current != null)
        {
            var sec = _current;
            var rs = new MenuItem { Header = $"Reset {sec.Title}" };
            rs.Click += (_, _) => { foreach (var r in sec.Rows) ResetRow(r); };
            flyout.Items.Add(rs);
        }
        var all = new MenuItem { Header = "Reset all to defaults" };
        all.Click += (_, _) => { foreach (var s in _sections) foreach (var r in s.Rows) ResetRow(r); };
        flyout.Items.Add(all);
        return flyout;
    }

    // ── Workspace panel state (#2066) ───────────────────────────────────────

    /// <inheritdoc />
    public string? PanelSection => _current?.Key;

    /// <inheritdoc />
    public double PanelScroll => _contentScroll.Offset.Y;

    /// <inheritdoc />
    public void RestorePanel(string? section, double scroll)
    {
        var s = section == null ? null : _sections.FirstOrDefault(x => x.Key == section);
        if (_rail.Children.Count == 0)
        {
            // Not bound yet: open there once the view model arrives.
            _pendingSection = section;
            _pendingScroll = scroll;
            return;
        }
        if (s != null) { _search.Text = ""; Select(s); }
        ScrollLater(scroll);
    }

    private void ScrollLater(double y)
        => global::Avalonia.Threading.Dispatcher.UIThread.Post(
            () => _contentScroll.Offset = new Vector(0, y), global::Avalonia.Threading.DispatcherPriority.Background);

    private static readonly Dictionary<string, string> s_lastSection = new();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty && !ReferenceEquals(_bound, DataContext)) OnDataContextChanged();
    }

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
        string? want = _pendingSection ?? (s_lastSection.TryGetValue(_settingsKey, out var k) ? k : null);
        var last = want != null ? _sections.FirstOrDefault(s => s.Key == want) : null;
        Select(last ?? _sections.FirstOrDefault());
        if (_pendingScroll is double py) ScrollLater(py);
        _pendingSection = null;
        _pendingScroll = null;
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
                v = t.IsEnum ? Enum.ToObject(t, v) : Convert.ChangeType(v, t, CultureInfo.InvariantCulture);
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

    private void ResetRow(InspectorRow r)
    {
        if (r.Prop != null && _defaultVm != null && r.HasValue) Write(r.Prop, Read(_defaultVm, r.Prop));
    }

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
        r.Reset.Classes.Set("mod", mod);
        r.Reset.IsEnabled = mod;
        r.Value?.Classes.Set("mod", mod);
    }

    private void UpdateDots()
    {
        int total = 0;
        foreach (var s in _sections)
        {
            int n = s.Rows.Count(IsModified);
            total += n;
            if (_dots.TryGetValue(s, out var dot)) dot.IsVisible = n > 0;
        }
        _footerText.Text = total == 1 ? "1 setting changed from default" : $"{total} settings changed from default";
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
                    Text = group.ToUpperInvariant(), Classes = { "caps" }, Margin = new Thickness(10, group == _sections[0].Group ? 2 : 12, 0, 4),
                });
            }
            var title = new TextBlock { Text = s.Title, Classes = { "railText" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Yellow, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0), IsVisible = false };
            ToolTip.SetTip(dot, "Changed from the default");
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
            line.Children.Add(title);
            Grid.SetColumn(dot, 1);
            line.Children.Add(dot);
            if (s.SwitchProp != null)
            {
                var sw = new ToggleSwitch { OnContent = null, OffContent = null, MinWidth = 0, Margin = new Thickness(0, -6, -10, -6), VerticalAlignment = VerticalAlignment.Center };
                sw.Bind(ToggleButton.IsCheckedProperty, new Binding(s.SwitchProp) { Mode = BindingMode.TwoWay });
                if (s.SwitchEnabledWhen != null) BindCondition(sw, IsEnabledProperty, s.SwitchEnabledWhen);
                ToolTip.SetTip(sw, $"{s.Title} on / off");
                Grid.SetColumn(sw, 3);
                line.Children.Add(sw);
                // Section off: dim its name.
                title.Bind(TextBlock.ForegroundProperty, new Binding(s.SwitchProp)
                {
                    Converter = new FuncValueConverter<object?, IBrush>(v => v is true ? LabelBrush : Off),
                });
            }
            var item = new Border { Classes = { "railItem" }, Child = line };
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
        if (!ReferenceEquals(_current, s)) _currentCard = null;
        _current = s;
        if (s != null) s_lastSection[_settingsKey] = s.Key;
        foreach (var (sec, item) in _railItems) item.Classes.Set("sel", ReferenceEquals(sec, s));
        SyncCompactHeader();
        Rebuild();
    }

    // ── Content ─────────────────────────────────────────────────────────────

    private void Rebuild()
    {
        _rowsByProp.Clear();
        _liveUpdaters.Clear();
        _wraps.Clear();
        var panel = new StackPanel { Spacing = _compact ? 8 : 12, Margin = _compact ? new Thickness(12, 10, 10, 14) : new Thickness(22, 18, 22, 22) };
        string q = _search.Text ?? "";
        if (!string.IsNullOrWhiteSpace(q))
        {
            int hits = 0;
            foreach (var s in _sections)
            {
                var rows = s.Rows.Where(r => r.Matches(q, s)).ToList();
                if (rows.Count == 0) continue;
                hits += rows.Count;
                panel.Children.Add(SectionHead(s, clickable: true));
                var found = RowsWrap(s, rows);
                if (SectionTopic(s) is { } st) Controls.Help.SetTopic(found, st);
                panel.Children.Add(found);
            }
            if (hits == 0)
                panel.Children.Add(new TextBlock { Text = $"No setting matches “{q}”.", Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(40) });
        }
        else if (_current != null)
        {
            var s = _current;
            var rows = s.Rows.ToList();
            if (SectionTopic(s) is { } st) Controls.Help.SetTopic(panel, st);
            if (!_compact) panel.Children.Add(SectionHead(s, clickable: false));
            else if (!string.IsNullOrEmpty(s.Note) && s.Cards.Count == 0) panel.Children.Add(NoteText(s.Note));
            if (s.Cards.Count > 0) panel.Children.Add(CardsBlock(s, rows));
            // Strips (e.g. Animate) and plain rows, in schema order.
            var plain = new List<InspectorRow>();
            var seenStrips = new HashSet<string>();
            foreach (var r in rows.Where(r => r.Card == null))
            {
                if (r.Strip != null)
                {
                    if (!seenStrips.Add(r.Strip)) continue;
                    if (plain.Count > 0) { panel.Children.Add(RowsWrap(s, plain)); plain = new(); }
                    panel.Children.Add(Strip(r.Strip, rows.Where(x => x.Strip == r.Strip).ToList()));
                }
                else plain.Add(r);
            }
            if (plain.Count > 0) panel.Children.Add(RowsWrap(s, plain));
        }
        _contentScroll.Content = panel;
        foreach (var list in _rowsByProp.Values) foreach (var r in list) UpdateMarker(r);
        foreach (var u in _liveUpdaters) u();
        UpdateDots();
        UpdateColumns();
    }

    private Control SectionHead(InspectorSection s, bool clickable)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var title = new TextBlock { Text = s.Title, Classes = { "h1" }, VerticalAlignment = VerticalAlignment.Bottom };
        titleRow.Children.Add(title);
        if (!string.IsNullOrEmpty(s.Note))
            titleRow.Children.Add(new TextBlock { Text = s.Note, Classes = { "sub" }, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2), TextWrapping = TextWrapping.Wrap, MaxWidth = 520 });
        g.Children.Add(titleRow);
        if (clickable)
        {
            title.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(title, "Open this section");
            title.PointerPressed += (_, _) => { _search.Text = ""; Select(s); };
            return g;
        }
        var reset = new Button { Classes = { "pill" }, Content = "↺ Reset section", VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(reset, $"Put every {s.Title} setting back to its default");
        reset.Click += (_, _) => { foreach (var r in s.Rows) ResetRow(r); };
        Grid.SetColumn(reset, 3);
        g.Children.Add(reset);
        // #2093: "?" — this section of the form's guide, in the drawer.
        if (_helpTopic != null)
        {
            var help = new HelpButton { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(help, 2);
            g.Children.Add(help);
        }
        return g;
    }

    private static TextBlock NoteText(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontSize = 12,
    };

    private void BindCondition(Control c, AvaloniaProperty target, string condition)
    {
        var (prop, negate) = InspectorCondition.Parse(condition);
        c.Bind(target, new Binding(prop) { Converter = negate ? BoolConverters.Not : null, FallbackValue = true });
    }

    // Plain rows: two columns when the content area is wide.
    private Control RowsWrap(InspectorSection s, IReadOnlyList<InspectorRow> rows)
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var r in rows)
        {
            var c = BuildRow(s, r);
            if (c != null) wrap.Children.Add(c);
        }
        _wraps.Add(wrap);
        return wrap;
    }

    private void UpdateColumns()
    {
        double w = _contentScroll.Bounds.Width - (_compact ? 22 + 8 : 44 + 16);
        if (w <= 0) return;
        double item = w >= TwoColumnsFrom ? Math.Floor((w - 24) / 2) : w;
        foreach (var wrap in _wraps)
            foreach (var c in wrap.Children)
                if (c is Control ctl) ctl.Width = ctl.Tag as string == "wide" ? w : item;
    }

    // ── Per-light cards (board 6) ───────────────────────────────────────────

    private Control CardsBlock(InspectorSection s, IReadOnlyList<InspectorRow> rows)
    {
        var cards = s.Cards;
        _currentCard ??= cards[0];
        var block = new StackPanel { Spacing = 10 };
        var tabs = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
        var host = new ContentControl();
        var tabButtons = new List<(ToggleButton B, string Card)>();
        foreach (var card in cards)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (s.CardColors != null && s.CardColors.TryGetValue(card, out var hex))
                content.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.Parse(hex)), VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = card, VerticalAlignment = VerticalAlignment.Center });
            if (s.CardSubtitles != null && s.CardSubtitles.TryGetValue(card, out var subProp))
            {
                var sub = new TextBlock { Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                sub.Bind(TextBlock.TextProperty, new Binding(subProp));
                content.Children.Add(sub);
            }
            var b = new ToggleButton { Content = content, Classes = { "cardtab" } };
            var c = card;
            b.Click += (_, _) => { _currentCard = c; Show(); };
            tabButtons.Add((b, card));
            tabs.Children.Add(b);
        }
        void Show()
        {
            foreach (var (b, card) in tabButtons)
            {
                bool sel = card == _currentCard;
                b.IsChecked = sel;
            }
            host.Content = Card(s, rows.Where(r => r.Card == _currentCard).ToList());
            foreach (var list in _rowsByProp.Values) foreach (var r in list) UpdateMarker(r);
            foreach (var u in _liveUpdaters) u();
        }
        Show();
        block.Children.Add(tabs);
        block.Children.Add(host);
        return block;
    }

    // One card: dial on the left, its rows stacked on the right.
    private Control Card(InspectorSection s, IReadOnlyList<InspectorRow> rows)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = _compact ? 10 : 24 };
        var left = new StackPanel { Spacing = 6, Width = _compact ? 116 : 210 };
        var right = new StackPanel { Spacing = 2 };
        foreach (var r in rows)
        {
            if (r.Kind == RowKind.Dial)
            {
                var d = Dial(r, size: _compact ? 112 : 190);
                d.HorizontalAlignment = HorizontalAlignment.Center;
                left.Children.Add(d);
                if (!_compact) left.Children.Add(new TextBlock
                {
                    Text = "Drag to aim · centre = overhead · rim = horizon",
                    Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                });
                continue;
            }
            var c = BuildRow(s, r);
            if (c != null) right.Children.Add(c);
        }
        grid.Children.Add(left);
        grid.Children.Add(right);
        // Dial beside the rows when there is room (board 6); stacked above them
        // in a narrow window so the sliders and segmented choices keep their width.
        void Lay(double w)
        {
            // Compact panels keep the small dial beside the rows (board 10).
            bool stack = !_compact && w > 0 && w < 640;
            grid.ColumnDefinitions = new ColumnDefinitions(stack ? "*" : "Auto,*");
            grid.RowDefinitions = new RowDefinitions(stack ? "Auto,Auto" : "Auto");
            grid.RowSpacing = stack ? 14 : 0;
            Grid.SetColumn(right, stack ? 0 : 1);
            Grid.SetRow(right, stack ? 1 : 0);
            left.HorizontalAlignment = stack ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        }
        Lay(0);
        var card = new Border { Classes = { "card" }, Child = grid, Padding = new Thickness(_compact ? 10 : 18) };
        card.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) Lay(e.NewSize.Width); };
        return card;
    }

    // ── Strips (board 6 "Animate") ──────────────────────────────────────────

    private Control Strip(string name, IReadOnlyList<InspectorRow> rows)
    {
        var line = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(new TextBlock { Text = name, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        bool first = true;
        foreach (var r in rows)
        {
            if (r.Kind == RowKind.Command)
            {
                if (!first)
                    line.Children.Add(new Border { Width = 1, Height = 24, Background = new SolidColorBrush(Color.Parse("#3A3A3A")), Margin = new Thickness(12, 0) });
                first = false;
                var b = new Button { Classes = { "ffbtn" }, Content = r.Label, VerticalAlignment = VerticalAlignment.Center };
                b.Bind(Button.CommandProperty, new Binding(r.Prop!));
                if (r.LabelProp != null)
                {
                    // "▶ Orbit lights" while stopped; the view model's live label while running.
                    var lbl = r.Label;
                    b.Bind(ContentControl.ContentProperty, new Binding(r.LabelProp)
                    {
                        Converter = new FuncValueConverter<object?, string>(v =>
                            v is string sv && sv.StartsWith("Stop", StringComparison.OrdinalIgnoreCase) ? "■ " + lbl.TrimStart('▶', ' ') : lbl),
                    });
                }
                if (r.Tip != null) ToolTip.SetTip(b, r.Tip);
                line.Children.Add(b);
                continue;
            }
            line.Children.Add(new TextBlock { Text = r.Label, Foreground = Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) });
            var nud = Number(r, spinner: false);
            nud.Width = ValueWidth;
            line.Children.Add(nud);
            Track(r, new TextBlock(), new Button(), nud);
        }
        return new Border { Classes = { "card" }, Child = line, Padding = new Thickness(14, 10) };
    }

    // ── Rows ────────────────────────────────────────────────────────────────

    /// <summary>A bounded number shows as slider + value (as the boards do);
    /// only very wide ranges (seeds, pixel offsets) stay a plain number box.</summary>
    private static bool AsSlider(InspectorRow r)
        => r.Kind == RowKind.Slider
        || (r.Kind == RowKind.Number && r.Min.HasValue && r.Max.HasValue && (r.Max - r.Min) <= 1000);

    private Control? BuildRow(InspectorSection s, InspectorRow r)
    {
        Control editor;
        NumericUpDown? value = null;
        bool wide = false;
        bool labelled = true;
        switch (r.Kind)
        {
            case RowKind.Note:
            {
                var note = NoteText(r.Label);
                if (r.Highlight) note.Foreground = Yellow;
                var nb = new Border { Child = note, Tag = "wide", Margin = new Thickness(0, 2, 0, 4) };
                if (r.VisibleWhen != null) BindCondition(nb, IsVisibleProperty, r.VisibleWhen);
                return nb;
            }
            case RowKind.Status:
            {
                var st = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = r.Highlight ? Yellow : Dim, VerticalAlignment = VerticalAlignment.Center,
                    FontFamily = r.Prop == "ReliefMeshPrintStatus" ? new FontFamily("Consolas, monospace") : FontFamily.Default,
                };
                st.Bind(TextBlock.TextProperty, new Binding(r.Prop!));
                editor = st;
                wide = true;
                break;
            }
            case RowKind.Slider:
            case RowKind.Number when AsSlider(r):
            {
                // #2316 — unclamped: never write back a value the bar cannot show.
                var sl = new UnclampedSlider { Minimum = r.Min ?? 0, Maximum = r.Max ?? 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                sl.Bind(RangeBase.ValueProperty, Bound(r));
                editor = sl;
                value = Number(r, spinner: false);
                break;
            }
            case RowKind.Number:
            {
                var nud = Number(r, spinner: true);
                nud.HorizontalAlignment = HorizontalAlignment.Left;
                nud.Width = 160;
                editor = nud;
                break;
            }
            case RowKind.Toggle:
            {
                var cb = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
                cb.Bind(ToggleButton.IsCheckedProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay });
                editor = cb;
                break;
            }
            case RowKind.Choice:
                editor = Choice(r);
                break;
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
                var b = new Button { Classes = { "ffbtn" }, Content = r.Label, HorizontalAlignment = HorizontalAlignment.Left };
                if (r.LabelProp != null) b.Bind(ContentControl.ContentProperty, new Binding(r.LabelProp));
                b.Bind(Button.CommandProperty, new Binding(r.Prop!));
                editor = b;
                labelled = r.LabelProp != null;
                break;
            }
            case RowKind.Action:
            {
                var b = new Button { Classes = { "ffbtn" }, Content = r.Label, HorizontalAlignment = HorizontalAlignment.Left };
                b.Click += (_, _) => { if (r.Prop != null && _actions.TryGetValue(r.Prop, out var a)) a(); };
                editor = b;
                labelled = false;
                break;
            }
            case RowKind.Dial:
                editor = Dial(r, size: 130);
                editor.HorizontalAlignment = HorizontalAlignment.Left;
                break;
            case RowKind.Ladder:
                editor = Ladder();
                wide = true;
                break;
            default:
                return null;
        }

        var label = new TextBlock
        {
            Text = labelled ? r.Label : "",
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Foreground = LabelBrush, Margin = new Thickness(0, 0, _compact ? 6 : 10, 0),
            FontSize = _compact ? 12 : 13,
        };
        var reset = new Button { Classes = { "reset" }, Content = "↺", VerticalAlignment = VerticalAlignment.Center, IsVisible = r.HasValue && !_compact, IsEnabled = false };
        ToolTip.SetTip(reset, "Reset to default");
        reset.Click += (_, _) => ResetRow(r);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*,{(value != null ? ValueWidth : 0)},{(_compact ? 0 : 28)}"),
            Margin = _compact ? new Thickness(0, 1, 2, 1) : new Thickness(0, 3, 24, 3), MinHeight = _compact ? 28 : 32,
        };
        if (wide) grid.Tag = "wide";
        grid.Children.Add(label);
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        if (value != null)
        {
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);
        }
        Grid.SetColumn(reset, 3);
        grid.Children.Add(reset);
        if (r.Tip != null) { ToolTip.SetTip(label, r.Tip); ToolTip.SetTip(editor, r.Tip); }
        if (r.VisibleWhen != null) BindCondition(grid, IsVisibleProperty, r.VisibleWhen);
        if (r.EnabledWhen != null) { BindCondition(editor, IsEnabledProperty, r.EnabledWhen); if (value != null) BindCondition(value, IsEnabledProperty, r.EnabledWhen); }
        if (s.SwitchProp != null && r.Prop != s.SwitchProp) BindCondition(grid, IsEnabledProperty, s.SwitchProp);

        TagRowHelp(s, r, grid, label, editor, value);
        Track(r, label, reset, value);
        return grid;
    }

    private void Track(InspectorRow r, TextBlock label, Button reset, NumericUpDown? value)
    {
        if (!r.HasValue || r.Prop == null) return;
        var ui = new RowUi { Row = r, Label = label, Reset = reset, Value = value };
        if (!_rowsByProp.TryGetValue(r.Prop, out var list)) _rowsByProp[r.Prop] = list = new List<RowUi>();
        list.Add(ui);
    }

    /// <summary>Two-way binding, through the display scale (radians shown as degrees).</summary>
    private static Binding Bound(InspectorRow r)
        => new(r.Prop!) { Mode = BindingMode.TwoWay, Converter = r.Scale is double sc ? new ScaleConverter(sc) : null };

    private NumericUpDown Number(InspectorRow r, bool spinner)
    {
        double lo = r.Min ?? -1e9, hi = r.Max ?? 1e9;
        double step = r.Step ?? (r.Min.HasValue && r.Max.HasValue ? NiceStep((hi - lo) / 100) : 0.1);
        string fmt = CustomFormat(r.Format ?? FormatFor(step)) + (r.Unit ?? "");
        var nud = new NumericUpDown
        {
            Minimum = (decimal)lo, Maximum = (decimal)hi, Increment = (decimal)step,
            FormatString = fmt, ShowButtonSpinner = spinner,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, Classes = { "val" },
        };
        nud.Bind(NumericUpDown.ValueProperty, Bound(r));
        if (r.Tip != null) ToolTip.SetTip(nud, r.Tip);
        return nud;
    }

    /// <summary>"F2" → "0.00" so a unit suffix ("°") can follow it.</summary>
    private static string CustomFormat(string f)
    {
        if (f.Length >= 2 && (f[0] == 'F' || f[0] == 'f' || f[0] == 'N' || f[0] == 'n') && int.TryParse(f.AsSpan(1), out int d))
            return d == 0 ? "0" : "0." + new string('0', d);
        return f;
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

    /// <summary>Short option lists render as a segmented control (board 6
    /// "Directional · Point · Spot", board 7 "Linear · Sqrt · Log").</summary>
    private Control Choice(InspectorRow r)
    {
        var items = (Read(DataContext, r.Items) as IEnumerable)?.Cast<object?>().ToList();
        // Compact panels (#2066) keep a segmented bar only when its labels fit.
        if (items != null && items.Count is >= 2 and <= 4 && items.All(i => (i?.ToString()?.Length ?? 99) <= 14)
            && (!_compact || items.Sum(i => i?.ToString()?.Length ?? 0) <= 18))
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            string group = "seg-" + r.Prop + "-" + Guid.NewGuid().ToString("N");
            var buttons = new List<(RadioButton B, object? Item)>();
            bool syncing = false;
            foreach (var it in items)
            {
                var rb = new RadioButton { Classes = { "seg" }, Content = it?.ToString(), GroupName = group };
                var item = it;
                rb.IsCheckedChanged += (_, _) =>
                {
                    if (syncing || rb.IsChecked != true) return;
                    if (!Equals(Read(DataContext, r.Prop), item)) Write(r.Prop!, item);
                };
                buttons.Add((rb, it));
                bar.Children.Add(rb);
            }
            void Sync()
            {
                var cur = Read(DataContext, r.Prop);
                syncing = true;
                foreach (var (b, it) in buttons) b.IsChecked = Equals(cur, it) || Equals(cur?.ToString(), it?.ToString());
                syncing = false;
            }
            _liveUpdaters.Add(Sync);
            return new Border { Classes = { "segbar" }, Child = bar, HorizontalAlignment = HorizontalAlignment.Left };
        }
        var cb = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        if (r.Items != null) cb.Bind(ItemsControl.ItemsSourceProperty, new Binding(r.Items));
        cb.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay });
        return cb;
    }

    private DirectionDial Dial(InspectorRow r, double size)
    {
        var d = new DirectionDial
        {
            Degrees = r.DialDegrees, Width = size, Height = size,
            AzimuthMin = r.Min ?? -Math.PI, AzimuthMax = r.Max ?? Math.PI,
            ElevationMin = r.Min2 ?? 0, ElevationMax = r.Max2 ?? Math.PI / 2,
        };
        d.Bind(DirectionDial.AzimuthProperty, new Binding(r.Prop!) { Mode = BindingMode.TwoWay });
        d.Bind(DirectionDial.ElevationProperty, new Binding(r.Prop2!) { Mode = BindingMode.TwoWay });
        if (r.EnabledWhen != null) BindCondition(d, IsEnabledProperty, r.EnabledWhen);
        return d;
    }

    private Control ColorEditor(InspectorRow r)
    {
        var swatch = new Button { Width = 32, Height = 26, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(4) };
        ToolTip.SetTip(swatch, "Pick a colour");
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
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
            => value is uint u ? u.ToString("X8", CultureInfo.InvariantCulture) : value?.ToString();
        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            string h = (value as string ?? "").Trim().TrimStart('#');
            if (h.Length == 6) h = "FF" + h;
            return uint.TryParse(h, NumberStyles.HexNumber, null, out var v) ? v : BindingOperations.DoNothing;
        }
    }

    /// <summary>value × scale on the way to the control, ÷ scale on the way back.</summary>
    private sealed class ScaleConverter : IValueConverter
    {
        private readonly double _scale;
        public ScaleConverter(double scale) { _scale = scale; }
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value == null) return null;
            double v = System.Convert.ToDouble(value, CultureInfo.InvariantCulture) * _scale;
            return targetType == typeof(decimal) || targetType == typeof(decimal?) ? (object)(decimal)v : v;
        }
        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => value == null ? BindingOperations.DoNothing : System.Convert.ToDouble(value, CultureInfo.InvariantCulture) / _scale;
    }

    /// <summary>"AARRGGBB" (or "#…", or "RRGGBB") → colour; grey when unparsable.</summary>
    internal static Color ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return Colors.Gray;
        hex = hex.Trim().TrimStart('#');
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
        if (hex.Length == 6) hex = "FF" + hex;
        return uint.TryParse(hex, NumberStyles.HexNumber, null, out var v) ? Color.FromUInt32(v) : Colors.Gray;
    }

    private Control Ladder()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var state = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Dim, Margin = new Thickness(10, 0, 0, 0) };
        var buttons = new List<(RadioButton B, ReliefQualityLadder.Rung R)>();
        string group = "ladder-" + Guid.NewGuid().ToString("N");
        foreach (var rung in ReliefQualityLadder.Rungs)
        {
            var b = new RadioButton { Classes = { "seg" }, Content = rung.Name, GroupName = group };
            ToolTip.SetTip(b, rung.Tip);
            var rr = rung;
            b.Click += (_, _) =>
            {
                foreach (var kv in rr.Values) Write(kv.Key, kv.Value);
                Refresh();
            };
            buttons.Add((b, rung));
            bar.Children.Add(b);
        }
        void Refresh()
        {
            string cls = ReliefQualityLadder.Classify(p => Read(DataContext, p));
            foreach (var (b, rung) in buttons) b.IsChecked = rung.Name == cls;
            state.Text = cls == "Custom" ? "Custom" : "";
        }
        _liveUpdaters.Add(Refresh);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new Border { Classes = { "segbar" }, Child = bar }, state },
        };
    }
}
