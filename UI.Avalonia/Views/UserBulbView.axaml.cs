// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2069 — User Bulb (3D) editor (boards 14 / 15). The XAML declares each
// section once as a named part; this code places the parts by the editor's
// width (DockedRenderFrame decides the mode):
//
//   Docked   header / code pane | render (gestures pill, light compass,
//            t timeline over it) | tabs: Params · Shape · Quality ·
//            Colour & light · Export
//   Floating header / code pane | tabs: Params · View · Shape · Quality ·
//            Colour & light · Export, with Animation (t) under them
//   Compact  ‹ section ▾ › / one of Params · Animation · View · Shape ·
//            Quality · Colour & light (the code stays in the full window)
//
// Error routing (#1365), the host-names provider (#1366) and help are as
// before the redesign.

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Modeless 3D bulb editor. The host wires the view model's events
/// (CompileRequested, RenderRequested, …) and drives AnimationTick; the view
/// owns HelpRequested and the error underlines.
/// </summary>
public sealed partial class UserBulbView : UserControl, IDockedRenderClient
{
    private UserBulbViewModel? _vm;
    private readonly DslCodeEditor _sourceEditor;
    private readonly ItemsControl _chainItems;
    private DockedRenderFrame? _frame;
    private DockedRenderMode _mode = (DockedRenderMode)(-1);

    private readonly ContentControl _host;
    private readonly Control _header, _code, _params, _shape, _quality, _colour, _view, _export, _anim;

    // Inspector tabs.
    private readonly ContentControl _tabBody = new();
    private readonly WrapPanel _tabStrip = new() { Orientation = Orientation.Horizontal, ItemSpacing = 2, LineSpacing = 2 };
    private List<(string Title, Control Part)> _tabs = new();
    private int _tabIndex;

    // Compact stepper.
    private readonly ComboBox _sectionCombo = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ContentControl _compactBody = new();
    private List<(string Title, Control Part)> _sections = new();
    private int _sectionIndex;

    // Docked overlays.
    private AngleCompass? _overlayCompass;

    public UserBulbView()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
        _host = this.FindControl<ContentControl>("LayoutHost")!;
        _header = Part("HeaderBar");
        _code = Part("CodePane");
        _params = Part("ParamsPart");
        _shape = Part("ShapePart");
        _quality = Part("QualityPart");
        _colour = Part("ColourPart");
        _view = Part("ViewPart");
        _export = Part("ExportPart");
        _anim = Part("AnimPart");
        _sourceEditor = this.FindControl<DslCodeEditor>("SourceEditor")!;
        _chainItems = this.FindControl<ItemsControl>("ChainItems")!;

        DataContextChanged += OnDataContextChanged;
        // #1366 — params and chain-step outputs are in scope in every box here.
        DslCodeEditor.SetHostNamesProvider(this, () => _vm == null
            ? Array.Empty<string>()
            : _vm.Params.Select(p => p.Name).Concat(_vm.Chain.Select(s => s.OutputName)));

        WireCodeTabs();
        _sectionCombo.SelectionChanged += (_, _) =>
        {
            if (_sectionCombo.SelectedIndex >= 0 && _sectionCombo.SelectedIndex != _sectionIndex) ShowSection(_sectionCombo.SelectedIndex);
        };
        Loaded += (_, _) =>
        {
            if (_mode == (DockedRenderMode)(-1)) ApplyRenderMode(DockedRenderLayout.ModeFor(Bounds.Width, DockPreference.Auto));
        };
    }

    private Control Part(string name) => this.FindControl<Control>(name)!;

    // ── IDockedRenderClient ─────────────────────────────────────────────────

    public void AttachFrame(DockedRenderFrame frame) => _frame = frame;

    public void ApplyRenderMode(DockedRenderMode mode)
    {
        if (mode == _mode) return;
        _mode = mode;
        DetachAll();
        _host.Content = mode switch
        {
            DockedRenderMode.Docked => BuildDocked(),
            DockedRenderMode.Compact => BuildCompact(),
            _ => BuildFloating(),
        };
    }

    private void DetachAll()
    {
        foreach (var c in new[] { _header, _code, _params, _shape, _quality, _colour, _view, _export, _anim })
            Detach(c);
        if (_frame != null)
        {
            Detach(_frame.Mirror);
            _frame.Mirror.TopOverlay = null;
            _frame.Mirror.BottomOverlay = null;
            _frame.Mirror.CornerOverlay = null;
        }
        Detach(_tabStrip);
        Detach(_tabBody);
        _tabBody.Content = null;
        Detach(_sectionCombo);
        Detach(_compactBody);
        _compactBody.Content = null;
    }

    private static void Detach(Control c)
    {
        switch (c.Parent)
        {
            case Panel p: p.Children.Remove(c); break;
            case ContentControl cc when ReferenceEquals(cc.Content, c): cc.Content = null; break;
            case Decorator d when ReferenceEquals(d.Child, c): d.Child = null; break;
            case global::Avalonia.Controls.Presenters.ContentPresenter cp when ReferenceEquals(cp.Content, c): cp.Content = null; break;
        }
    }

    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));

    private Control Tabs(params (string, Control)[] tabs)
    {
        _tabs = tabs.ToList();
        _tabStrip.Children.Clear();
        for (int i = 0; i < _tabs.Count; i++)
        {
            int idx = i;
            var b = new ToggleButton { Classes = { "cardtab" }, Content = _tabs[i].Item1 };
            b.Click += (_, _) => ShowTab(idx);
            _tabStrip.Children.Add(b);
        }
        var dock = new DockPanel { LastChildFill = true };
        var strip = new Border { Child = _tabStrip, Padding = new Thickness(10, 8, 10, 6), BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(strip, Dock.Top);
        dock.Children.Add(strip);
        dock.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new Border { Padding = new Thickness(14, 10), Child = _tabBody } });
        ShowTab(Math.Min(_tabIndex, _tabs.Count - 1));
        return dock;
    }

    private void ShowTab(int index)
    {
        if (_tabs.Count == 0) return;
        _tabIndex = index;
        _tabBody.Content = null;
        var part = _tabs[index].Item2;
        Detach(part);
        _tabBody.Content = part;
        for (int i = 0; i < _tabStrip.Children.Count; i++)
            if (_tabStrip.Children[i] is ToggleButton t) t.IsChecked = i == index;
    }

    private Control BuildDocked()
    {
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("0.36*,0.64*,400") };

        grid.Children.Add(new Border { Child = _code, BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 1, 0) });

        if (_frame != null)
        {
            var m = _frame.Mirror;
            m.IsVisible = true;
            m.TopOverlay = new Border
            {
                Classes = { "overlayPill" },
                Child = new TextBlock { Text = "Orbit: drag · Zoom: wheel · Pan: right-drag", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#DCDCDC")) },
            };
            _overlayCompass ??= NewOverlayCompass();
            m.CornerOverlay = new Border { Classes = { "overlayPill" }, CornerRadius = new CornerRadius(70), Padding = new Thickness(4), Child = _overlayCompass };
            m.BottomOverlay = new Border { Classes = { "overlayPill" }, Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 150, 0), Child = _anim };
            Grid.SetColumn(m, 1);
            grid.Children.Add(m);
        }

        var tabs = Tabs(("Params", _params), ("Shape", _shape), ("Quality", _quality), ("Colour & light", _colour), ("Export", _export));
        var rb = new Border { Child = tabs, BorderBrush = Rule, BorderThickness = new Thickness(1, 0, 0, 0) };
        Grid.SetColumn(rb, 2);
        grid.Children.Add(rb);
        root.Children.Add(grid);
        return root;
    }

    private AngleCompass NewOverlayCompass()
    {
        var c = new AngleCompass { Width = 120, Height = 120, TagText = "L", DataContext = DataContext };
        c.Bind(AngleCompass.ThetaProperty, new global::Avalonia.Data.Binding(nameof(UserBulbViewModel.LightThetaDeg)) { Mode = global::Avalonia.Data.BindingMode.TwoWay });
        c.Bind(AngleCompass.PhiProperty, new global::Avalonia.Data.Binding(nameof(UserBulbViewModel.LightPhiDeg)) { Mode = global::Avalonia.Data.BindingMode.TwoWay });
        ToolTip.SetTip(c, "Drag to aim the light (top-down; the centre is straight above)");
        return c;
    }

    private Control BuildFloating()
    {
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("0.55*,0.45*") };
        grid.Children.Add(new Border { Child = _code, BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 1, 0) });

        var right = new DockPanel { LastChildFill = true };
        var bottom = new StackPanel { Spacing = 6, Margin = new Thickness(12, 8) };
        bottom.Children.Add(new TextBlock { Text = "Animation (t)", FontWeight = FontWeight.SemiBold });
        bottom.Children.Add(_anim);
        var snap = new Button { Classes = { "pill" }, Content = "Snap render window beside me" };
        ToolTip.SetTip(snap, "Move the render window next to this editor without overlapping it");
        snap.Click += (_, _) => _frame?.SnapBeside();
        var dock = new Button { Classes = { "pill", "dock" }, Content = "Dock render here" };
        ToolTip.SetTip(dock, "Show the render inside this editor (widens the window when the screen allows)");
        dock.Click += (_, _) => _frame?.Dock();
        bottom.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { snap, dock } });
        var bb = new Border { Child = bottom, BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0) };
        DockPanel.SetDock(bb, Dock.Bottom);
        right.Children.Add(bb);
        right.Children.Add(Tabs(("Params", _params), ("View", _view), ("Shape", _shape), ("Quality", _quality), ("Colour & light", _colour), ("Export", _export)));
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        root.Children.Add(grid);
        return root;
    }

    private Control BuildCompact()
    {
        _sections = new List<(string, Control)>
        {
            ("Params", _params), ("Animation (t)", _anim), ("View", _view),
            ("Shape", _shape), ("Quality", _quality), ("Colour & light", _colour),
        };
        var root = new DockPanel { LastChildFill = true };
        var prev = new Button { Content = "‹", Classes = { "pill" } };
        var next = new Button { Content = "›", Classes = { "pill" } };
        prev.Click += (_, _) => ShowSection((_sectionIndex + _sections.Count - 1) % _sections.Count);
        next.Click += (_, _) => ShowSection((_sectionIndex + 1) % _sections.Count);
        var apply = new Button { Classes = { "action", "go" }, Content = "▶" };
        apply.Bind(Button.CommandProperty, new global::Avalonia.Data.Binding(nameof(UserBulbViewModel.ApplyNowCommand)));
        ToolTip.SetTip(apply, "Apply (Ctrl+Enter)");
        var stepper = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 6, Margin = new Thickness(10, 8, 10, 6) };
        stepper.Children.Add(prev);
        Grid.SetColumn(_sectionCombo, 1);
        stepper.Children.Add(_sectionCombo);
        Grid.SetColumn(next, 2);
        stepper.Children.Add(next);
        Grid.SetColumn(apply, 3);
        stepper.Children.Add(apply);
        DockPanel.SetDock(stepper, Dock.Top);
        root.Children.Add(stepper);
        var note = new TextBlock
        {
            Text = "The code editor stays in the full window; in a workspace you mostly tweak params, camera and light.",
            Foreground = new SolidColorBrush(Color.Parse("#8C8C8C")), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 4, 12, 10),
        };
        DockPanel.SetDock(note, Dock.Bottom);
        root.Children.Add(note);
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new Border { Padding = new Thickness(12, 4), Child = _compactBody } });
        _sectionCombo.ItemsSource = _sections.Select((s, i) => $"{s.Item1}   {i + 1} / {_sections.Count}").ToList();
        ShowSection(Math.Min(_sectionIndex, _sections.Count - 1));
        return root;
    }

    private void ShowSection(int index)
    {
        if (_sections.Count == 0) return;
        _sectionIndex = index;
        _compactBody.Content = null;
        var part = _sections[index].Item2;
        Detach(part);
        _compactBody.Content = part;
        if (_sectionCombo.SelectedIndex != index) _sectionCombo.SelectedIndex = index;
    }

    // ── Code tabs ───────────────────────────────────────────────────────────

    private void WireCodeTabs()
    {
        var step = this.FindControl<ToggleButton>("TabStep")!;
        var de = this.FindControl<ToggleButton>("TabDe")!;
        var chain = this.FindControl<ToggleButton>("TabChain")!;
        var dePanel = this.FindControl<Control>("DePanel")!;
        var chainPanel = this.FindControl<Control>("ChainPanel")!;
        void Pick(int i)
        {
            step.IsChecked = i == 0; de.IsChecked = i == 1; chain.IsChecked = i == 2;
            _sourceEditor.IsVisible = i == 0;
            dePanel.IsVisible = i == 1;
            chainPanel.IsVisible = i == 2;
        }
        step.Click += (_, _) => Pick(0);
        de.Click += (_, _) => Pick(1);
        chain.Click += (_, _) => Pick(2);
        // Leaving NonEscaping hides the DE tab: fall back to Step.
        de.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && !de.IsVisible && de.IsChecked == true) Pick(0); };
        _pickCodeTab = Pick;
    }

    private Action<int>? _pickCodeTab;

    // ── View model ──────────────────────────────────────────────────────────

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm != null)
        {
            _vm.HelpRequested -= OnHelpRequested;
            _vm.ErrorSpanChanged -= OnErrorSpanChanged;
        }
        _vm = DataContext as UserBulbViewModel;
        if (_vm != null)
        {
            _vm.HelpRequested += OnHelpRequested;
            _vm.ErrorSpanChanged += OnErrorSpanChanged;
        }
        if (_overlayCompass != null) _overlayCompass.DataContext = DataContext;
    }

    private void OnHelpRequested(object? sender, (string DocId, string? Anchor, string Title) args)
        => HelpViewerLauncher.Show(TopLevel.GetTopLevel(this) as Window, args.DocId, args.Anchor, args.Title);

    // #1365 — route the compile error to the box it belongs to: the source
    // editor, or (#1102) the chain step's editor, and clear the others. A chain
    // error opens the Chain tab so the underline is visible.
    private void OnErrorSpanChanged(object? sender, EventArgs e)
    {
        if (_vm == null) return;
        int step = _vm.ErrorSpanStep;
        int start = _vm.ErrorSpanStart, len = _vm.ErrorSpanLength;
        string? message = _vm.StatusMessage;

        if (step < 0) _sourceEditor.ShowError(start, len, message);
        else { _sourceEditor.ClearError(); if (len > 0) _pickCodeTab?.Invoke(2); }

        for (int i = 0; i < _chainItems.ItemCount; i++)
        {
            var editor = _chainItems.ContainerFromIndex(i)?
                .GetVisualDescendants().OfType<DslCodeEditor>().FirstOrDefault();
            if (editor == null) continue;
            if (i == step) editor.ShowError(start, len, message);
            else editor.ClearError();
        }
    }
}
