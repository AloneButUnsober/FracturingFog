// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Cards of settings, one for each section (#2257, #2484, #2486; shared since #2492). A card opens and closes, and
/// closed it shows its values on one line; which are open is kept for each host in sections.json. A changed setting has a
/// yellow label, and "Changed only" leaves out the others. The derived view builds the rows and says what is changed.</summary>
public abstract class SectionsPanel : UserControl, IPanelSections
{
    protected static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    protected static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));
    protected static readonly FontFamily Mono = new("Consolas,Menlo,monospace");
    private static readonly IBrush Grey = new SolidColorBrush(Color.Parse("#6F6F6F"));
    private static readonly IBrush CardBack = new SolidColorBrush(Color.Parse("#1F1F1F"));
    protected static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));

    /// <summary>Label column width.</summary>
    public const double LabelWidth = 104;

    // #2484 — the rows that are settings, and what is hidden by "Changed only".
    private sealed class Setting(PanelSection section, Control row, TextBlock? label, Func<bool> changed)
    {
        public readonly PanelSection Section = section;
        public readonly Control Row = row;
        public readonly TextBlock? Label = label;
        public readonly IBrush? Plain = label?.Foreground;
        public readonly Func<bool> Changed = changed;
        /// <summary>Was changed while the filter was on: it stays, also back at its default, so that a row does not vanish under the mouse.</summary>
        public bool Kept;
        public IDisposable? Hidden;
    }

    private readonly List<PanelSection> _sections = new();
    private readonly List<Setting> _settings = new();
    // Beside the settings: notes, what comes from the text, buttons. "Changed only" leaves them out.
    private readonly List<(Control Row, IDisposable? Hidden)> _others = new();
    private readonly TextBlock _nothing;
    private readonly StackPanel _root = new() { Spacing = 8 };
    private bool _changedOnly;

    // #2486 — open or closed.
    private static readonly SavedLayout<Dictionary<string, bool>> s_open = new("sections.json");
    private readonly Dictionary<PanelSection, StackPanel> _bodies = new();
    private readonly StackPanel _all = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private string _host;
    private bool _setting;

    /// <param name="host">See <see cref="Host"/>.</param>
    /// <param name="nothing">Shown when "Changed only" finds none.</param>
    protected SectionsPanel(string host, string nothing)
    {
        _host = host;
        _nothing = Note(nothing);
        _nothing.IsVisible = false;
        _all.IsVisible = host == "params";
        _all.Children.Add(new TextBlock { Text = "Sections", Foreground = Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        foreach (bool open in new[] { true, false })
        {
            var b = new Button { Classes = { "pill" }, Content = open ? "Expand all" : "Collapse all" };
            b.Click += (_, _) => OpenAll(open);
            _all.Children.Add(b);
        }
        _root.Children.Add(_all);
        _root.Children.Add(_nothing);
        Content = _root;
    }

    /// <summary>The host this one is in: which sections are open is kept for each. The Params form ("params") has buttons for all of them.</summary>
    public string Host
    {
        get => _host;
        set { _host = value; _all.IsVisible = value == "params"; RestoreOpen(); }
    }

    /// <summary>Tests: read the file again.</summary>
    internal static void Reload() => s_open.Reload();

    // ── What the derived view says ──────────────────────────────────────────────────────────────

    /// <summary>What people change most is open at first.</summary>
    protected abstract bool OpensAtFirst(string title);

    /// <summary>The values of a section on one line, or null for now.</summary>
    protected abstract (string Separator, (string Text, uint? Colour)[] Parts)? SummaryOf(string title);

    /// <summary>False for a section that has no part in what is on screen: its card is not there.</summary>
    protected virtual bool Applies(string title) => true;

    // ── #2486 — open and closed ─────────────────────────────────────────────────────────────────

    public event Action<PanelSection>? Toggled;

    /// <summary>After the last section was added.</summary>
    protected void RestoreOpen()
    {
        var saved = s_open.Get(_host);
        _setting = true;
        foreach (var s in _sections)
            ((SectionHeader)s.Header).IsChecked = saved != null && saved.TryGetValue(s.Title, out bool open) ? open : OpensAtFirst(s.Title);
        _setting = false;
        SyncOpen();
    }

    public bool IsOpen(PanelSection section) => ((SectionHeader)section.Header).IsChecked == true;

    public void Open(PanelSection section) => ((SectionHeader)section.Header).IsChecked = true;

    public void OpenAll(bool open)
    {
        _setting = true;
        foreach (var s in _sections) ((SectionHeader)s.Header).IsChecked = open;
        _setting = false;
        SaveOpen();
        SyncOpen();
    }

    private void OnToggled(PanelSection section)
    {
        if (_setting) return;
        SaveOpen();
        SyncOpen();
        Toggled?.Invoke(section);
    }

    private void SaveOpen()
    {
        var all = new Dictionary<string, bool>(s_open.Get(_host) ?? new());
        foreach (var s in _sections) all[s.Title] = IsOpen(s);
        s_open.Set(_host, all);
    }

    // "Changed only" shows its rows also in a closed section.
    private void SyncOpen()
    {
        foreach (var s in _sections)
        {
            ((SectionHeader)s.Header).Locked = _changedOnly;
            _bodies[s].IsVisible = _changedOnly || IsOpen(s);
        }
    }

    private void SyncSummaries()
    {
        foreach (var s in _sections)
        {
            if (SummaryOf(s.Title) is not { } summary) continue;
            var header = (SectionHeader)s.Header;
            var key = string.Join("|", summary.Parts);
            if (key == header.Tag as string) continue;
            header.Tag = key;
            header.SetSummary(summary.Separator, summary.Parts);
        }
    }

    // ── #2484 — changed settings ────────────────────────────────────────────────────────────────

    public IReadOnlyList<PanelSection> Sections => _sections;

    public event Action? ChangedSettings;

    public bool ChangedOnly
    {
        get => _changedOnly;
        set
        {
            if (value == _changedOnly) return;
            _changedOnly = value;
            ForgetKept();
            SyncOpen();
            SyncChanged();
        }
    }

    public bool IsChanged(PanelSection section) => _settings.Any(s => s.Section == section && s.Changed());

    /// <summary>The section whose rows are being built.</summary>
    protected PanelSection Building { get; private set; } = null!;

    /// <summary>A row that is a setting; <paramref name="changed"/> is false for a hidden row, such as another colouring's.</summary>
    protected T Can<T>(T row, Func<bool> changed) where T : Control
    {
        var label = (row as Panel)?.Children.OfType<TextBlock>().FirstOrDefault();
        _settings.Add(new Setting(Building, row, label, changed));
        return row;
    }

    /// <summary>The same for a row a list makes and drops.</summary>
    protected void CanWhileShown(PanelSection section, Control row, TextBlock label, Func<bool> changed)
    {
        var s = new Setting(section, row, label, changed);
        row.AttachedToVisualTree += (_, _) => { _settings.Add(s); SyncChanged(); };
        row.DetachedFromVisualTree += (_, _) => _settings.Remove(s);
    }

    /// <summary>Other content: nothing is kept in view because it was changed before.</summary>
    protected void ForgetKept() { foreach (var s in _settings) s.Kept = false; }

    /// <summary>A value may have changed.</summary>
    protected void SyncChanged()
    {
        foreach (var s in _settings)
        {
            bool changed = s.Changed();
            if (s.Label != null) s.Label.Foreground = changed ? Warn : s.Plain;
            if (_changedOnly && changed) s.Kept = true;
            Hide(ref s.Hidden, s.Row, _changedOnly && !s.Kept);
        }
        for (int i = 0; i < _others.Count; i++)
        {
            var (row, hidden) = _others[i];
            Hide(ref hidden, row, _changedOnly);
            _others[i] = (row, hidden);
        }
        bool any = false;
        foreach (var section in _sections)
        {
            bool shows = Applies(section.Title) && (!_changedOnly || _settings.Any(s => s.Section == section && s.Kept));
            section.Card.IsVisible = shows;
            any |= shows;
        }
        _nothing.IsVisible = !any;
        SyncSummaries();
        ChangedSettings?.Invoke();
    }

    // Above the row's own binding, which is there again when the filter is off.
    private static void Hide(ref IDisposable? hidden, Control c, bool hide)
    {
        if (hide) hidden ??= c.SetValue(IsVisibleProperty, false, global::Avalonia.Data.BindingPriority.Animation);
        else { hidden?.Dispose(); hidden = null; }
    }

    // ── Cards and rows ──────────────────────────────────────────────────────────────────────────

    protected void Section(string title, string batch, Func<Control> body, string helpTopic)
    {
        var dot = SectionScroll.Dot();
        var header = new SectionHeader(title, dot);
        var stack = new StackPanel();
        var card = new Border
        {
            Background = CardBack, BorderBrush = Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = stack,
        };
        var section = Building = new PanelSection(title, card, header, dot);
        _sections.Add(section);
        stack.Children.Add(header);
        var rows = (StackPanel)body();
        rows.Margin = new Thickness(10, 2, 10, 8);
        rows.Children.Add(new TextBlock { Text = batch, FontFamily = Mono, FontSize = 10.5, Foreground = Grey, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        stack.Children.Add(rows);
        _bodies[section] = rows;
        header.IsCheckedChanged += (_, _) => OnToggled(section);
        foreach (var c in rows.Children)
            if (!_settings.Any(s => s.Row == c)) _others.Add((c, null));
        Help.SetTopic(card, helpTopic);
        _root.Children.Add(card);
    }

    /// <summary>Takes a section away for good.</summary>
    protected void Drop(PanelSection section)
    {
        _root.Children.Remove(section.Card);
        _others.RemoveAll(o => _bodies[section].Children.Contains(o.Row));
        _settings.RemoveAll(x => x.Section == section);
        _bodies.Remove(section);
        _sections.Remove(section);
    }

    /// <summary>Takes a row that is a setting away for good.</summary>
    protected void DropRow(Control row)
    {
        _settings.RemoveAll(x => x.Row == row);
        (row.Parent as Panel)?.Children.Remove(row);
    }

    protected static Grid Row(string label, Control value, string? tip = null)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*"), Margin = new Thickness(0, 1) };
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gainsboro };
        g.Children.Add(l);
        Grid.SetColumn(value, 1);
        g.Children.Add(value);
        // Dragging the label changes the number, also one beside a slider or a picker.
        if ((value as NumericUpDown ?? (value as Panel)?.Children.OfType<NumericUpDown>().FirstOrDefault()) is { } number) Num.SetScrub(l, number);
        if (tip != null) { ToolTip.SetTip(l, tip); ToolTip.SetTip(value, tip); }
        return g;
    }

    protected static TextBlock Note(string text) => new()
    {
        Text = text, Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap,
    };

    protected static TextBlock Bound(string path, bool mono = false, IBrush? brush = null)
    {
        var t = new TextBlock { Foreground = brush ?? Dim, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (mono) t.FontFamily = Mono;
        t.Bind(TextBlock.TextProperty, new AvBinding(path));
        return t;
    }

    protected static CheckBox Check(string text, string path, string tip)
    {
        var c = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
        c.Bind(ToggleButton.IsCheckedProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(c, tip);
        return c;
    }

    protected static TextBox TextValue(string path, string placeholder)
    {
        var t = new TextBox { PlaceholderText = placeholder, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1) };
        t.Bind(TextBox.TextProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay });
        return t;
    }

    protected static ComboBox Pick(string items, string index)
    {
        var c = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 1) };
        c.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(items));
        c.Bind(SelectingItemsControl.SelectedIndexProperty, new AvBinding(index) { Mode = AvBindingMode.TwoWay });
        return c;
    }

    protected static T ShownWith<T>(T c, string path, IValueConverter? converter = null) where T : Control
    {
        c.Bind(IsVisibleProperty, new AvBinding(path) { Converter = converter });
        return c;
    }

    /// <summary>A small line that is there when it says something.</summary>
    protected static TextBlock Small(string path, IBrush? brush = null)
    {
        var t = Bound(path, brush: brush);
        t.FontSize = 11;
        return ShownWith(t, path, StringConverters.IsNotNullOrEmpty);
    }

    // Width, spinner and display come from the number-field rule (#2436).
    protected static NumericUpDown Number(string path, double min, double max, double step, NumKind kind, string? format = null)
    {
        var n = new NumericUpDown { Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, Margin = new Thickness(0, 1) };
        if (format != null) n.FormatString = format;
        Num.SetKind(n, kind);
        n.Bind(NumericUpDown.ValueProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay, Converter = Num.Exact });
        return n;
    }
}
