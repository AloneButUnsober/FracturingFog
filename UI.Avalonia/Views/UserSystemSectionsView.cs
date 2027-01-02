// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemSectionsView.cs (#2257, Physics Lab P5c — epic #2159)
//
// The shared User System inspector sections of design board 42, one control in two hosts: the
// User System Params form (PhysicsBasinsForm) and the Physics Lab's inspector. DataContext is a
// FractalParamsViewModel (FractalParamsViewModel.UserSystemSections.cs); every control binds to a
// FractalParameters key, shown grey at the foot of each section as its --param mapping (batch parity: no
// control here is live-only).
//
// Sections: Params · Launch · Outcomes · Colouring · Integrator. Changed values follow the house
// rule: yellow #FFCC00 for warnings and highlights, never red / green (the user is colour-blind).
// #2484: each row that is a setting says whether it is changed (from the text for a param, from the
// default otherwise), for the yellow labels and "Changed only" (SectionScroll in the Physics Lab).
// #2486 (board 52): each section is a card that opens and closes. Closed, its header has the values on one line
// (FractalParamsViewModel.UserSysSummary); its --param keys are at the foot of the open card.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2257 — the User System inspector sections (board 42), shared by the Params form and the Physics Lab.</summary>
public sealed class UserSystemSectionsView : SectionsPanel
{
    private static readonly IBrush WarnBack = new SolidColorBrush(Color.Parse("#2A2610"));
    private readonly WrapPanel _colourings = new() { ItemSpacing = 5, LineSpacing = 5, Margin = new Thickness(0, 0, 0, 2) };
    private readonly List<(UserSysColouring Colouring, RadioButton Chip)> _chips = new();
    private readonly TextBlock _colouringText = Note("");
    private readonly StackPanel _colouringWarnings = new() { Spacing = 2 };
    private FractalParamsViewModel? _vm;

    private static readonly FractalParameters Default = new();
    private readonly List<INotifyPropertyChanged> _rows = new();
    private Control _maxTime = null!;

    /// <summary>#2487 — the sections shown here, with commas; the others are in another part of the form. With Launch
    /// beside it, Integrator leaves out the time limit, which is Launch's Time span.</summary>
    public string Only
    {
        get => string.Join(",", Sections.Select(s => s.Title));
        set
        {
            var keep = value.Split(',');
            foreach (var s in Sections.Where(s => !keep.Contains(s.Title)).ToList()) Drop(s);
            if (!keep.Contains("Launch") || !keep.Contains("Integrator") || _maxTime.Parent is not Panel rows) return;
            DropRow(_maxTime);
            if (rows.Children[^1] is TextBlock keys) keys.Text = keys.Text!.Replace("UserSysMaxTime · ", "");
        }
    }

    public UserSystemSectionsView() : base("params", "Every setting is as the text and the defaults have it.")
    {
        // #2168 — each section's Help.Topic opens its own page (Docs/Help/authoring/physics-lab/*.md); F1 on any
        // control inside a section resolves to the nearest topic up the tree.
        Section("Params", "--param UserSysP0…P7", ParamsSection, "physics.section.params");
        Section("Launch", "--param UserSysText (launch / init) · UserSysMaxTime", LaunchSection, "physics.section.launch");
        Section("Outcomes", "--param UserSysFateColors=#4881F2,… · UserSysNoFateColor", OutcomesSection, "physics.section.outcomes");
        Section("Colouring", "--param UserSysColourBy · UserSysShadeByTime · UserSysChannelScale", ColouringSection, "physics.section.colouring");
        Section("Integrator", "--param UserSysTolerance · UserSysMaxStep · UserSysMaxTime · UserSysStepBudget", IntegratorSection, "physics.section.integrator");
        RestoreOpen();
        DataContextChanged += (_, _) => Attach(DataContext as FractalParamsViewModel);
    }

    private void Attach(FractalParamsViewModel? vm)
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.UserSysSliders.CollectionChanged -= OnRowsChanged;
            _vm.UserSysFates.CollectionChanged -= OnRowsChanged;
        }
        _vm = vm;
        if (_vm != null)
        {
            _vm.PropertyChanged += OnVmChanged;
            _vm.UserSysSliders.CollectionChanged += OnRowsChanged;
            _vm.UserSysFates.CollectionChanged += OnRowsChanged;
        }
        FollowRows();
        SyncColourings();
        ForgetKept();
        SyncChanged();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FractalParamsViewModel.UserSysColourBy) or nameof(FractalParamsViewModel.UserSysHasEnergy) or nameof(FractalParamsViewModel.UserSysHasInvariants)
            or nameof(FractalParamsViewModel.UserSysChaosNote) or nameof(FractalParamsViewModel.LagrangianNote))
            SyncColourings();
        if (e.PropertyName == nameof(FractalParamsViewModel.UserSysHasParams))   // another text
            ForgetKept();
        SyncChanged();
    }

    // ── #2486 — open and closed ─────────────────────────────────────────────────────────────────

    protected override bool OpensAtFirst(string title) => title is "Params" or "Colouring";

    // The rows of a closed section are not built, so the summaries follow the values themselves.
    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) { FollowRows(); SyncChanged(); }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(UserSysFateRow.ShareText)) SyncChanged();   // the share comes with every frame
    }

    private void FollowRows()
    {
        foreach (var r in _rows) r.PropertyChanged -= OnRowChanged;
        _rows.Clear();
        if (_vm == null) return;
        _rows.AddRange(_vm.UserSysSliders);
        _rows.AddRange(_vm.UserSysFates);
        foreach (var r in _rows) r.PropertyChanged += OnRowChanged;
    }

    protected override (string Separator, (string Text, uint? Colour)[] Parts)? SummaryOf(string title)
        => _vm == null ? null : (title == "Outcomes" ? "  " : " · ", _vm.UserSysSummary(title));

    // A row that is a setting; hidden rows (another colouring's) do not count.
    private T Can<T>(T row, Func<FractalParamsViewModel, bool> changed, Func<FractalParamsViewModel, bool>? applies = null) where T : Control
        => Can(row, () => _vm is { } vm && (applies?.Invoke(vm) ?? true) && changed(vm));

    // ── Params ──────────────────────────────────────────────────────────────────────────────────

    private Control ParamsSection()
    {
        var stack = new StackPanel { Spacing = 4 };
        var section = Building;
        var sliders = new ItemsControl { ItemTemplate = new FuncDataTemplate<UserSysSlotRow>((r, _) => SlotRow(r, section), true) };
        sliders.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysSliders)));
        stack.Children.Add(Can(sliders, vm => vm.UserSysSliders.Any(r => r.IsChanged)));   // also while its rows are not built
        var none = Note("No param lines: add `param NAME = value [lo, hi]` to the text to get a slider.");
        none.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysHasParams)) { Converter = global::Avalonia.Data.Converters.BoolConverters.Not });
        stack.Children.Add(none);

        var frozenText = new TextBlock { Foreground = Warn, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        frozenText.Bind(TextBlock.TextProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysFrozenNote)));
        var frozenBox = new Border
        {
            BorderBrush = Warn, BorderThickness = new Thickness(1), Background = WarnBack, CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 6), Child = frozenText,
        };
        var frozenPanel = new StackPanel { Spacing = 4 };
        frozenPanel.Children.Add(frozenBox);
        var frozen = new ItemsControl
        {
            ItemTemplate = new FuncDataTemplate<UserSysFrozenParam>((p, _) =>
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*,Auto") };
                g.Children.Add(new TextBlock { Text = p?.Name ?? "", Foreground = Brushes.Gainsboro });
                var mid = new TextBlock { Text = "fixed · from text", Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(mid, 1); g.Children.Add(mid);
                var v = new TextBlock { Text = p?.Value ?? "", FontFamily = Mono, Foreground = Dim };
                Grid.SetColumn(v, 2); g.Children.Add(v);
                return g;
            }, true),
        };
        frozen.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysFrozen)));
        frozenPanel.Children.Add(frozen);
        frozenPanel.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysHasFrozen)));
        stack.Children.Add(frozenPanel);
        stack.Children.Add(Note("From the text's param lines · ∿ animate · ♪ bind to audio. The first eight params get the UserSysP0–P7 slots."));
        return stack;
    }

    private Control SlotRow(UserSysSlotRow? r, PanelSection section)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*,Auto,Auto,Auto"), Margin = new Thickness(0, 1) };
        if (r == null) return g;
        var name = new TextBlock { Text = r.Name, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gainsboro };
        ToolTip.SetTip(name, $"{r.SlotKey} · range {r.Min:G6} … {r.Max:G6} from the param line");
        g.Children.Add(name);
        // #2316 — unclamped: the number box beside it takes any value, and a plain Slider cut one
        // outside the param line's range to its end whenever a layout rebuild re-bound it.
        var slider = new FracturingFog.UI.Avalonia.Controls.UnclampedSlider { Minimum = r.Min, Maximum = r.Max, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        slider.Bind(RangeBase.ValueProperty, new AvBinding(nameof(UserSysSlotRow.Value)) { Mode = AvBindingMode.TwoWay });
        Grid.SetColumn(slider, 1); g.Children.Add(slider);
        var num = new NumericUpDown { Increment = (decimal)r.Increment };
        Num.SetKind(num, NumKind.Short);
        Num.SetScrub(name, num);
        num.Bind(NumericUpDown.ValueProperty, new AvBinding(nameof(UserSysSlotRow.Value)) { Mode = AvBindingMode.TwoWay, Converter = Num.Exact });
        Grid.SetColumn(num, 2); g.Children.Add(num);

        var anim = new Button { Content = "∿", Padding = new Thickness(6, 0), Margin = new Thickness(4, 0, 0, 0), Background = Brushes.Transparent };
        ToolTip.SetTip(anim, $"Animate {r.Name} ({r.SlotKey}) in the Animation Editor.");
        anim.Click += (_, _) => _vm?.RequestUserSysAnimate(r.SlotKey);
        Grid.SetColumn(anim, 3); g.Children.Add(anim);

        var audio = new Button { Content = "♪", Padding = new Thickness(6, 0), Background = Brushes.Transparent };
        ToolTip.SetTip(audio, $"Bind {r.Name} ({r.SlotKey}) to live audio.");
        audio.Click += (_, _) =>
        {
            var row = _vm?.UserSysAudioRow(r.SlotKey);
            Control body = row == null
                ? new TextBlock { Text = "Audio drive is not available for this slot.", Foreground = Dim }
                : new AudioBindingEditor { DataContext = row.Editor, Width = 380 };
            new Flyout { Content = body, Placement = PlacementMode.BottomEdgeAlignedRight }.ShowAt(audio);
        };
        Grid.SetColumn(audio, 4); g.Children.Add(audio);
        CanWhileShown(section, g, name, () => r.IsChanged);
        return g;
    }

    // ── Launch ──────────────────────────────────────────────────────────────────────────────────

    private Control LaunchSection()
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(AxisRow("X axis ↔", nameof(FractalParamsViewModel.UserSysLaunchAxisA), nameof(FractalParamsViewModel.UserSysAxisRangeA),
            (vm, name) => vm.UserSysLaunchAxisA = name, vm => vm.UserSysLaunchAxisA));
        stack.Children.Add(AxisRow("Y axis ↕", nameof(FractalParamsViewModel.UserSysLaunchAxisB), nameof(FractalParamsViewModel.UserSysAxisRangeB),
            (vm, name) => vm.UserSysLaunchAxisB = name, vm => vm.UserSysLaunchAxisB));
        stack.Children.Add(Row("Others", Bound(nameof(FractalParamsViewModel.UserSysOthersText), mono: true),
            "The other state variables' launch values: their init lines (0 without one). Edit them in the text."));
        var span = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        span.Children.Add(new TextBlock { Text = "0  …", VerticalAlignment = VerticalAlignment.Center, Foreground = Dim });
        var tmax = Number(nameof(FractalParamsViewModel.UserSysMaxTime), 0.001, 100000, 50, NumKind.Short);
        span.Children.Add(tmax);
        span.Children.Add(new TextBlock { Text = "t units", VerticalAlignment = VerticalAlignment.Center, Foreground = Dim });
        stack.Children.Add(Can(Row("Time span", span, "A launch with no fate by the end of the time span is classified (classify) or has no fate yet."), MaxTimeChanged));
        stack.Children.Add(Row("Section every", Bound(nameof(FractalParamsViewModel.UserSysSectionText), mono: true),
            "From the text's section every line (driven systems: strobe the state once per period)."));
        stack.Children.Add(Note("Axis ranges are the view: pan / zoom the render to change them. Picking an axis rewrites the text's launch line."));
        return stack;
    }

    private static bool MaxTimeChanged(FractalParamsViewModel vm) => vm.UserSysMaxTime != Default.UserSysMaxTime;

    // The pick is shown one way from the view model and written back after the ComboBox's own selection
    // change has finished: the write rewrites the launch line, which re-raises this axis, the other one
    // and the item list, and doing that inside a two-way binding write left the pickers stuck (smoke test
    // on #2269: no pick took).
    private static Control AxisRow(string label, string axisPath, string rangePath,
        Action<FractalParamsViewModel, string> set, Func<FractalParamsViewModel, string> get)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*") };
        var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 1, 8, 1) };
        combo.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysStateNames)));
        combo.Bind(SelectingItemsControl.SelectedItemProperty, new AvBinding(axisPath) { Mode = AvBindingMode.OneWay });
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.DataContext is not FractalParamsViewModel vm || combo.SelectedItem is not string name) return;
            if (name == get(vm)) return;   // the view model's own update
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // Not a pick: the names of another system came in, and the axis of the text after them.
                if (combo.SelectedItem as string != name) return;
                set(vm, name);
                if (combo.SelectedItem as string != get(vm)) combo.SelectedItem = get(vm);   // a refused pick shows the axis again
            });
        };
        g.Children.Add(combo);
        var range = Bound(rangePath, mono: true);
        Grid.SetColumn(range, 1); g.Children.Add(range);
        return Row(label, g, "The state variable along this screen axis (the text's launch line).");
    }

    // ── Outcomes ────────────────────────────────────────────────────────────────────────────────

    private Control OutcomesSection()
    {
        var stack = new StackPanel { Spacing = 4 };
        var section = Building;
        var rows = new ItemsControl { ItemTemplate = new FuncDataTemplate<UserSysFateRow>((r, _) => FateRow(r, section), true) };
        rows.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysFates)));
        stack.Children.Add(Can(rows, vm => vm.UserSysFates.Any(r => r.IsCustom)));
        var foot = new DockPanel();
        var reset = new Button { Content = "Reset colours", FontSize = 11, Padding = new Thickness(8, 2) };
        reset.Bind(Button.CommandProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysResetColoursCommand)));
        ToolTip.SetTip(reset, "Every fate back to the default palette (board 43), no fate yet back to #2A2A2A.");
        DockPanel.SetDock(reset, Dock.Right);
        foot.Children.Add(reset);
        foot.Children.Add(Note("Rows come from exit if / attractor / classify, numbered in text order. % = share of the launches in the last frame. A categorical colour theme overrides these colours."));
        stack.Children.Add(foot);
        return stack;
    }

    private Control FateRow(UserSysFateRow? r, PanelSection section)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,80,*,Auto"), Margin = new Thickness(0, 1) };
        if (r == null) return g;
        var swatch = new Button
        {
            Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0),
            BorderBrush = Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
        };
        void Paint()
        {
            swatch.Background = new SolidColorBrush(Color.FromUInt32(r.Colour));
            swatch.BorderBrush = r.IsCustom ? Warn : Rule;   // a changed colour is marked yellow
        }
        Paint();
        r.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(UserSysFateRow.Colour) or nameof(UserSysFateRow.IsCustom)) Paint(); };
        ToolTip.SetTip(swatch, "Colour of " + r.Name + ": pick from the safe palette or type #RRGGBB.");
        swatch.Click += (_, _) => CategoryColourFlyout.Create(r.Name, r.Hex, r.SetColour).ShowAt(swatch);
        g.Children.Add(swatch);

        var name = new TextBlock { Text = r.Name, FontFamily = Mono, Foreground = Brushes.Gainsboro, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1); g.Children.Add(name);
        var rule = new TextBlock { Text = r.Rule, FontFamily = Mono, FontSize = 11, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(rule, r.Rule);
        Grid.SetColumn(rule, 2); g.Children.Add(rule);
        var share = new TextBlock { FontFamily = Mono, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        share.Bind(TextBlock.TextProperty, new AvBinding(nameof(UserSysFateRow.ShareText)));
        Grid.SetColumn(share, 3); g.Children.Add(share);
        CanWhileShown(section, g, name, () => r.IsCustom);
        return g;
    }

    // ── Colouring ───────────────────────────────────────────────────────────────────────────────

    private Control ColouringSection()
    {
        var stack = new StackPanel { Spacing = 4 };
        BuildColourings();
        stack.Children.Add(Can(_colourings, vm => vm.UserSysColourBy != Default.UserSysColourBy));
        stack.Children.Add(_colouringText);
        stack.Children.Add(_colouringWarnings);
        var shade = new Slider { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        shade.Bind(RangeBase.ValueProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysShadeByTime)) { Mode = AvBindingMode.TwoWay });
        var shadeNum = Number(nameof(FractalParamsViewModel.UserSysShadeByTime), 0, 1, 0.05, NumKind.Unit, "0.00");
        var shadeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        shadeRow.Children.Add(shade);
        Grid.SetColumn(shadeNum, 1); shadeRow.Children.Add(shadeNum);
        var shadeLine = Row("Shade by time", shadeRow, "Fate colouring: how much darker the latest outcomes are (0 = flat fate colours).");
        shadeLine.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysColourIsFate)));
        stack.Children.Add(Can(shadeLine, vm => vm.UserSysShadeByTime != Default.UserSysShadeByTime, vm => vm.UserSysColourIsFate));
        var scaleLine = Row("Palette scale", Number(nameof(FractalParamsViewModel.UserSysChannelScale), 0.01, 100, 0.1, NumKind.Short),
            "Palette units per unit of the channel (× 24): higher values cycle the active palette faster. FTLE, FLI, MEGNO and exponents: higher values reach the end of the scale sooner.");
        scaleLine.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysColourIsChannel)));
        stack.Children.Add(Can(scaleLine, vm => vm.UserSysChannelScale != Default.UserSysChannelScale, vm => vm.UserSysColourIsChannel));
        // #2262 — the angle variable, and hue = fate with the channel as brightness.
        var angle = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        angle.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.PhysicsAngleNames)));
        angle.Bind(SelectingItemsControl.SelectedIndexProperty, new AvBinding(nameof(FractalParamsViewModel.PhysicsAngleState)) { Mode = AvBindingMode.TwoWay });
        var angleLine = Row("Angle variable", angle, "The state variable read as an angle in radians (one of the first eight). --param PhysicsAngleState counts them from 0.");
        angleLine.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysPicksAngle)));
        stack.Children.Add(Can(angleLine, vm => vm.PhysicsAngleState != Default.PhysicsAngleState, vm => vm.UserSysPicksAngle));
        // #2234 — which exponent.
        var exponent = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        exponent.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.PhysicsLyapunovChoices)));
        exponent.Bind(SelectingItemsControl.SelectedIndexProperty, new AvBinding(nameof(FractalParamsViewModel.PhysicsLyapunovIndex)) { Mode = AvBindingMode.TwoWay });
        var exponentLine = Row("Exponent", exponent, "Which exponent of the Lyapunov spectrum to draw; a system has one per state variable. The sum is how fast a small volume grows (negative: the motion loses energy). --param PhysicsLyapunovIndex=2 (0 = the sum)");
        exponentLine.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.PicksLyapunov)));
        stack.Children.Add(Can(exponentLine, vm => vm.PhysicsLyapunovIndex != Default.PhysicsLyapunovIndex, vm => vm.PicksLyapunov));
        // #2263 — the Lagrangian descriptor: window, what is summed, p.
        var windowLine = Row("Window", Number(nameof(FractalParamsViewModel.PhysicsLagrangianWindow), 0.01, 100000, 1, NumKind.Short),
            "How far to follow each orbit, in the system's own time (a map: iterations), after the launch and before it. A longer window shows finer creases; it is never longer than the time limit. --param PhysicsLagrangianWindow=10");
        windowLine.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.PicksLagrangian)));
        stack.Children.Add(Can(windowLine, vm => vm.PhysicsLagrangianWindow != Default.PhysicsLagrangianWindow, vm => vm.PicksLagrangian));
        var norm = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        norm.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.PhysicsLagrangianNorms)));
        norm.Bind(SelectingItemsControl.SelectedIndexProperty, new AvBinding(nameof(FractalParamsViewModel.PhysicsLagrangianNormIndex)) { Mode = AvBindingMode.TwoWay });
        var normLine = Row("Adds up", norm, "Arc length: the length of the orbit in the space of its state variables. p-norm: every variable's speed to the power p, which draws the creases sharper. --param PhysicsLagrangianNorm=PNorm");
        normLine.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.PicksLagrangian)));
        stack.Children.Add(Can(normLine, vm => vm.PhysicsLagrangianNormIndex != (int)Default.PhysicsLagrangianNorm, vm => vm.PicksLagrangian));
        var powerLine = Row("p", Number(nameof(FractalParamsViewModel.PhysicsLagrangianPower), 0.05, 1, 0.05, NumKind.Unit), "The power of the p-norm (0.05 to 1). Smaller: sharper creases. --param PhysicsLagrangianPower=0.5");
        powerLine.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.PicksLagrangianPower)));
        stack.Children.Add(Can(powerLine, vm => vm.PhysicsLagrangianPower != Default.PhysicsLagrangianPower, vm => vm.PicksLagrangianPower));
        foreach (var line in new[] { windowLine, normLine, powerLine }) FracturingFog.UI.Avalonia.Controls.Help.SetTopic(line, "params.lagrangian");
        var fates = new CheckBox { Content = "Hue = fate, brightness = this channel" };
        fates.Bind(ToggleButton.IsCheckedProperty, new AvBinding(nameof(FractalParamsViewModel.PhysicsShadeFates)) { Mode = AvBindingMode.TwoWay });
        fates.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysColourIsChannel)));
        ToolTip.SetTip(fates, "Keep each fate's colour and draw the channel as brightness stripes on it (FTLE, FLI, MEGNO: from dark to bright). --param PhysicsShadeFates=true");
        stack.Children.Add(Can(fates, vm => vm.PhysicsShadeFates, vm => vm.UserSysColourIsChannel));
        // #2049 — solid blocks (the 2D view; a launch volume has none).
        var solid = new CheckBox { Content = "Solid blocks (flat colours)" };
        solid.Bind(ToggleButton.IsCheckedProperty, new AvBinding(nameof(FractalParamsViewModel.PhysicsSolidBlocks)) { Mode = AvBindingMode.TwoWay });
        solid.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.IsUserSystemBasins)));
        ToolTip.SetTip(solid, "With flat fate colours (Shade by time 0), trace only the ring of each 16 x 16 tile and fill tiles whose ring has one fate. Faster on large basins; can miss an island of another fate smaller than a tile. --param PhysicsSolidBlocks=true");
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(solid, "params.solid-blocks");
        stack.Children.Add(Can(solid, vm => vm.PhysicsSolidBlocks, vm => vm.IsUserSystemBasins));
        var waits = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#FFCC00")) };
        waits.Bind(TextBlock.TextProperty, new AvBinding(nameof(FractalParamsViewModel.SolidBlocksWaitingText)));
        waits.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.SolidBlocksWaiting)));
        stack.Children.Add(waits);
        return stack;
    }

    private void BuildColourings()
    {
        foreach (var c in FractalParamsViewModel.UserSysColourings)
        {
            var by = c.By;
            var chip = new RadioButton { Content = c.Label, GroupName = "usColour" + GetHashCode(), Classes = { "chip" } };
            ToolTip.SetTip(chip, char.ToUpperInvariant(c.Description[0]) + c.Description[1..] + ". " + c.Note);
            if (by is UserSystemColourBy.Ftle or UserSystemColourBy.Fli or UserSystemColourBy.Megno or UserSystemColourBy.FtleMax or UserSystemColourBy.Lyapunov)   // #2149, #2234
                FracturingFog.UI.Avalonia.Controls.Help.SetTopic(chip, "params.chaos");
            else if (by >= UserSystemColourBy.LagrangianForward)   // #2263
                FracturingFog.UI.Avalonia.Controls.Help.SetTopic(chip, "params.lagrangian");
            chip.IsCheckedChanged += (_, _) => { if (chip.IsChecked == true && _vm != null) _vm.UserSysColourBy = by; };
            _chips.Add((c, chip));
            _colourings.Children.Add(chip);
        }
    }

    private void SyncColourings()
    {
        var vm = _vm;
        foreach (var (c, chip) in _chips)
        {
            bool on = vm != null && c.By == vm.UserSysColourBy;
            chip.IsChecked = on;
            if (on) _colouringText.Text = ToolTip.GetTip(chip) as string;
        }
        var warnings = _colouringWarnings.Children;
        warnings.Clear();
        if (vm != null && vm.UserSysColourBy == UserSystemColourBy.EnergyDrift && !vm.UserSysHasEnergy)
            warnings.Add(new TextBlock
            {
                Text = "This system declares no energy (add an energy line), so every launch shows the no-fate colour.",
                Foreground = Warn, FontSize = 11, TextWrapping = TextWrapping.Wrap,
            });
        if (vm != null && vm.UserSysColourBy == UserSystemColourBy.InvariantDrift && !vm.UserSysHasInvariants)   // #2234
            warnings.Add(new TextBlock
            {
                Text = "This system declares no invariant (add a line such as: invariant L = x*vy - y*vx), so every launch shows the no-fate colour.",
                Foreground = Warn, FontSize = 11, TextWrapping = TextWrapping.Wrap,
            });
        if (vm?.UserSysChaosNote is { Length: > 0 } why)   // #2149
            warnings.Add(new TextBlock { Text = why, Foreground = Warn, FontSize = 11, TextWrapping = TextWrapping.Wrap });
    }

    // ── Integrator ──────────────────────────────────────────────────────────────────────────────

    // #2235 — a setting of the adaptive method: grey while the text picks a fixed step.
    private static T Adaptive<T>(T row) where T : Control
    {
        row.Bind(IsEnabledProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysAdaptive)));
        return row;
    }

    private Control IntegratorSection()
    {
        var stack = new StackPanel { Spacing = 2 };
        var method = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var methodName = new TextBlock { Foreground = Warn };
        methodName.Bind(TextBlock.TextProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysMethod)));
        method.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#3A3A1E")), BorderBrush = Warn, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 2),
            Child = methodName,
        });
        stack.Children.Add(Row("Method", method, "Adaptive Dormand–Prince 5(4) (Dormand & Prince 1980), unless the text has a method line: method verlet step 0.05 (or symplectic4, midpoint) takes equal steps, which keeps the energy of a conservative system within bounds on long runs. The tolerance and the first step are not used then."));

        var tol = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var seg = new SegChoice { Margin = new Thickness(0, 0, 6, 0) };
        seg.Bind(SegChoice.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysTolerancePresets)));
        seg.Bind(SegChoice.SelectedItemProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysToleranceChoice)) { Mode = AvBindingMode.TwoWay });
        tol.Children.Add(seg);
        var tolNum = Number(nameof(FractalParamsViewModel.UserSysTolerance), 1e-13, 1e-3, 1e-9, NumKind.Sci);
        Grid.SetColumn(tolNum, 1); tol.Children.Add(tolNum);
        stack.Children.Add(Can(Adaptive(Row("Tolerance", tol, "Relative tolerance per step (absolute = 1e-3 × relative). Pick a preset or type a value.")),
            vm => vm.UserSysTolerance != Default.UserSysTolerance));
        stack.Children.Add(Can(Row("Max step", Number(nameof(FractalParamsViewModel.UserSysMaxStep), 1e-6, 10, 0.05, NumKind.Sci),
            "Largest integrator step (a maxstep line in the text can lower it further). It also caps the step of a method line."),
            vm => vm.UserSysMaxStep != Default.UserSysMaxStep));
        stack.Children.Add(_maxTime = Can(Row("Max time", Number(nameof(FractalParamsViewModel.UserSysMaxTime), 0.001, 100000, 50, NumKind.Short),
            "Same as Launch › Time span end."), MaxTimeChanged));
        stack.Children.Add(Can(Adaptive(Row("First step", Number(nameof(FractalParamsViewModel.UserSysInitialStep), 1e-9, 10, 0.01, NumKind.Sci),
            "First trial step of each launch.")), vm => vm.UserSysInitialStep != Default.UserSysInitialStep));
        stack.Children.Add(Can(Row("Step cap", Number(nameof(FractalParamsViewModel.UserSysStepBudget), 1000, 100000000, 10000, NumKind.Big),
            "Most steps per launch; a launch that hits it gets \"no fate yet\"."), vm => vm.UserSysStepBudget != Default.UserSysStepBudget));
        var gpu = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 1) };
        gpu.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.BlackHoleGpuPrecisions)));
        gpu.Bind(SelectingItemsControl.SelectedItemProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysGpuPrecision)) { Mode = AvBindingMode.TwoWay });
        var gpuRow = Row("GPU precision", gpu,
            "On the GPU when it is allowed. Double traces in fp64 at the tolerance you set (a card with double support; slower than fp32 on most cards). Single traces in fp32 (tolerance floored at 2e-5, so basin edges can move). Live frames may still use fp32: Control Center > Performance > Physics live precision.");
        gpuRow.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.IsUserSystemBasins)));
        stack.Children.Add(Can(gpuRow, vm => vm.UserSysGpuPrecision != Default.UserSysGpuPrecision, vm => vm.IsUserSystemBasins));
        var aa = new CheckBox { Content = "Adaptive anti-aliasing" };
        aa.Bind(ToggleButton.IsCheckedProperty, new AvBinding(nameof(FractalParamsViewModel.AdaptiveAa)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(aa, "With the High / Ultra / Extreme quality presets, re-run only the pixels that differ from a neighbour. Also used by export and --batch.");
        var aaRow = Row("", aa);
        aaRow.Bind(IsVisibleProperty, new AvBinding(nameof(FractalParamsViewModel.IsUserSystemBasins)));
        stack.Children.Add(Can(aaRow, vm => vm.AdaptiveAa != Default.AdaptiveAa, vm => vm.IsUserSystemBasins));
        return stack;
    }
}
