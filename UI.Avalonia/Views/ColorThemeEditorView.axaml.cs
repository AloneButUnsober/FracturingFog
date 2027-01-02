// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2068 — Color Theme Editor (boards 12 / 13). The XAML declares each section
// once as a named part; this code places the parts into one of three layouts
// by the editor's width (DockedRenderFrame decides the mode):
//
//   Docked   header / [library + random] | [render + gradient + blend] | [kind inspector]
//   Floating header / gradient / [library] | [settings] | [previews, snap, random]; under 900 px wide
//            the third column goes under the settings (#2515)
//   Compact  header / gradient / ‹ section ▾ › / one section
//
// It also feeds the gradient bar's histogram from the render (throttled,
// off the UI thread), keeps the A side of A | B compare (the last frame shown
// before the first edit), builds the library list, and keeps the light card
// on the Key / Fill / Rim tab that is picked (or grabbed on the compass).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Colour theme editor view. Hosted modeless by MainWindow.SyncEditor (inside a
/// DockedRenderFrame), which owns the window chrome and the unsaved-changes
/// guard; the host wires the view model's events.
/// </summary>
public sealed partial class ColorThemeEditorView : UserControl, IDockedRenderClient
{
    private ColorThemeEditorViewModel? _boundVm;
    private DockedRenderFrame? _frame;
    private DockedRenderMode _mode = (DockedRenderMode)(-1);
    private bool _sortMenuAttached;

    // Parts.
    private readonly ContentControl _host;
    private readonly Control _header, _gradient, _blend, _kind, _trap, _prime, _bivariate, _categorical, _lighting,
        _inSet, _background, _cycle, _postFx, _identity, _random, _library, _previewOn;
    private readonly GradientBar _bar;
    private readonly ToggleButton _histToggle;

    // Docked render toolbar + floating preview.
    private readonly ToggleButton _compareToggle = new() { Classes = { "chip" }, Content = "A | B compare" };
    private RenderMirrorView? _preview;
    private readonly ThemePreviews _previews = new();
    private bool _narrow;

    /// <summary>#2515 — from here on the floating layout has a third column.</summary>
    internal const double ThreeColumnsFrom = 900;

    // Compact stepper.
    private readonly ComboBox _sectionCombo = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ContentControl _compactBody = new();
    private List<(string Title, Func<Control> Build)> _compactSections = new();
    private int _compactIndex;

    // Histogram.
    private readonly DispatcherTimer _histTimer;
    private bool _histBusy;

    public ColorThemeEditorView()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);

        _host = this.FindControl<ContentControl>("LayoutHost")!;
        _header = Part("HeaderBar");
        _gradient = Part("GradientCore");
        _blend = Part("BlendSection");
        _kind = Part("KindSection");
        _trap = Part("OrbitTrapSection");
        _prime = Part("PrimeBandsSection");
        _bivariate = Part("BivariateSection");   // #2266
        _twoChannelImage = this.FindControl<Image>("TwoChannelImage");
        _categorical = Part("CategoricalSection");
        _lighting = Part("LightingSection");
        _inSet = Part("InSetSection");
        _background = Part("BackgroundSection");
        _cycle = Part("CycleSection");
        _postFx = Part("PostFxSection");
        _identity = Part("IdentitySection");
        _random = Part("RandomPanel");
        _library = Part("LibraryPanel");
        _previewOn = Part("PreviewOnRow");
        _bar = this.FindControl<GradientBar>("Bar")!;
        _histToggle = this.FindControl<ToggleButton>("HistogramToggle")!;
        _histToggle.IsCheckedChanged += (_, _) => _bar.ShowHistogram = _histToggle.IsChecked == true;

        _histTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_, _) => { _histTimer!.Stop(); UpdateHistogram(); });

        WireLightTabs();
        WireLibrary();
        _compareToggle.IsCheckedChanged += (_, _) => { if (_frame != null) _frame.Mirror.IsComparing = _compareToggle.IsChecked == true; };
        ToolTip.SetTip(_compareToggle, "Drag the divider: A = the theme as loaded or last saved, B = your edit");
        _sectionCombo.SelectionChanged += (_, _) =>
        {
            if (_sectionCombo.SelectedIndex >= 0 && _sectionCombo.SelectedIndex != _compactIndex) ShowCompactSection(_sectionCombo.SelectedIndex);
        };

        // #2515 — asks the library when it is needed: a theme may have been saved or deleted elsewhere.
        if (this.FindControl<Button>("MoreButton")?.Flyout is PopupFlyoutBase more) more.Opening += (_, _) => _boundVm?.RefreshCanDelete();
        SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < ThreeColumnsFrom;
            if (narrow == _narrow) return;
            _narrow = narrow;
            if (_mode == DockedRenderMode.Floating) { _mode = (DockedRenderMode)(-1); ApplyRenderMode(DockedRenderMode.Floating); }
        };
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) =>
        {
            AttachSortMenu();
            if (_mode == (DockedRenderMode)(-1)) ApplyRenderMode(DockedRenderLayout.ModeFor(Bounds.Width, DockPreference.Auto));
        };
    }

    private Control Part(string name) => this.FindControl<Control>(name)!;

    // ── IDockedRenderClient ─────────────────────────────────────────────────

    public void AttachFrame(DockedRenderFrame frame)
    {
        _frame = frame;
        frame.Host.FrameBufferChanged += (_, _) => Dispatcher.UIThread.Post(KickHistogram);
        frame.Mirror.FrameShown += (_, _) => MaybeCaptureA();
        frame.Mirror.SetCompareLabels("A · saved theme", "B · your edit");
    }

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
        KickHistogram();
    }

    // ── Layouts ─────────────────────────────────────────────────────────────

    private void DetachAll()
    {
        foreach (var c in new[] { _header, _gradient, _blend, _kind, _trap, _prime, _bivariate, _categorical, _lighting, _inSet, _background, _cycle, _postFx, _identity, _random, _library, _previewOn })
            Detach(c);
        if (_frame != null) Detach(_frame.Mirror);
        if (_preview != null) Detach(_preview);
        Detach(_previews);
        Detach(_compareToggle);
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

    private static Border Pane(Control child, double pad = 14) => new() { Padding = new Thickness(pad, 12), Child = child };

    private static Expander Fold(string title, string hint, Control body) => new()
    {
        Header = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = hint, Foreground = new SolidColorBrush(Color.Parse("#8C8C8C")), FontSize = 11, VerticalAlignment = VerticalAlignment.Center },
            },
        },
        Content = body,
    };

    private static Border Rule() => new() { Height = 1, Background = new SolidColorBrush(Color.Parse("#2E2E2E")), Margin = new Thickness(0, 6) };

    private Control KindInspector(bool foldMost)
    {
        var s = new StackPanel { Spacing = 10 };
        s.Children.Add(_kind);
        s.Children.Add(_trap);
        s.Children.Add(_prime);
        s.Children.Add(_bivariate);
        s.Children.Add(_categorical);
        s.Children.Add(_lighting);
        if (foldMost)
        {
            s.Children.Add(Fold("Cycle", "speed, density, wrap, sparkle", _cycle).Also(e => e.Bind(IsVisibleProperty, new global::Avalonia.Data.Binding(nameof(ColorThemeEditorViewModel.ShowCycle)))));
            s.Children.Add(Fold("In-set & surround", "interior colour, alpha", _inSet));
            s.Children.Add(Fold("Background (2D)", "checkerboard, solid, gradient, image", _background).Also(e => e.Bind(IsVisibleProperty, new global::Avalonia.Data.Binding(nameof(ColorThemeEditorViewModel.HasViewParams)))));
        }
        s.Children.Add(Fold("Post-FX defaults", "brightness, contrast, adaptive", _postFx));
        s.Children.Add(Fold("Identity", "name, category, description, max zoom", _identity));
        return s;
    }

    private Control BuildDocked()
    {
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);

        var grid = StudioColumns.BuildThree(new("ThemeEditor.Library", 280, 200), new("ThemeEditor.Inspector", 410, 350), 360);

        // Left: library + random.
        var left = new DockPanel { LastChildFill = true, Margin = new Thickness(12, 12, 8, 12) };
        DockPanel.SetDock(_random, Dock.Bottom);
        _random.Margin = new Thickness(0, 10, 0, 0);
        left.Children.Add(_random);
        left.Children.Add(_library);
        grid.Children.Add(left);

        // Centre: render toolbar, render, gradient + blend.
        var centre = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 10, 12, 8) };
        tools.Children.Add(_previewOn);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        right.Children.Add(_compareToggle);
        var floatBtn = new Button { Classes = { "pill" }, Content = "⧉ Float" };
        ToolTip.SetTip(floatBtn, "Show the render in its own window instead");
        floatBtn.Click += (_, _) => _frame?.Float();
        right.Children.Add(floatBtn);
        Grid.SetColumn(right, 1);
        tools.Children.Add(right);
        centre.Children.Add(tools);
        if (_frame != null)
        {
            Grid.SetRow(_frame.Mirror, 1);
            _frame.Mirror.IsVisible = true;
            _frame.Mirror.TopOverlay = null;
            centre.Children.Add(_frame.Mirror);
        }
        var under = new StackPanel { Spacing = 12, Margin = new Thickness(14, 10, 14, 12) };
        under.Children.Add(_gradient);
        under.Children.Add(_blend);
        var underBorder = new Border { Child = under, BorderBrush = new SolidColorBrush(Color.Parse("#2E2E2E")), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(underBorder, 2);
        centre.Children.Add(underBorder);
        Grid.SetColumn(centre, 2);
        grid.Children.Add(centre);

        // Right: kind inspector.
        var insp = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = Pane(KindInspector(foldMost: true)) };
        Grid.SetColumn(insp, 4);
        grid.Children.Add(insp);

        root.Children.Add(grid);
        return root;
    }

    private Control BuildFloating()
    {
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);
        var grad = new Border
        {
            Child = _gradient, Padding = new Thickness(14, 10, 14, 10),
            BorderBrush = new SolidColorBrush(Color.Parse("#2E2E2E")), BorderThickness = new Thickness(0, 0, 0, 1),
        };
        DockPanel.SetDock(grad, Dock.Top);
        root.Children.Add(grad);

        StudioColumns.Side library = new("ThemeEditor.LibraryFloating", 250, 170), previews = new("ThemeEditor.Previews", 300, 250);
        var grid = _narrow ? StudioColumns.BuildTwo(library, 344) : StudioColumns.BuildThree(library, previews, 344);
        grid.Children.Add(new Border { Child = _library, Padding = new Thickness(12, 12, 8, 12) });

        var settings = new StackPanel { Spacing = 12 };
        settings.Children.Add(_kind);
        settings.Children.Add(_trap);
        settings.Children.Add(_prime);
        settings.Children.Add(_bivariate);
        settings.Children.Add(_categorical);
        settings.Children.Add(Titled("Interpolation", _blend));
        settings.Children.Add(Titled("In-set & surround", _inSet));
        settings.Children.Add(Titled("Background (2D)", _background).Also(t => t.Bind(IsVisibleProperty, new global::Avalonia.Data.Binding(nameof(ColorThemeEditorViewModel.HasViewParams)))));
        settings.Children.Add(_lighting);
        settings.Children.Add(Titled("Cycle", _cycle).Also(t => t.Bind(IsVisibleProperty, new global::Avalonia.Data.Binding(nameof(ColorThemeEditorViewModel.ShowCycle)))));
        settings.Children.Add(Fold("Post-FX defaults", "brightness, contrast, adaptive", _postFx));
        settings.Children.Add(Fold("Identity", "name, category, description, max zoom", _identity));
        var top = PreviewPart();
        if (_narrow)
        {
            settings.Children.Add(top);
            _random.Margin = new Thickness(0);
            settings.Children.Add(_random);
        }
        var mid = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = Pane(settings, 16) };
        Grid.SetColumn(mid, 2);
        grid.Children.Add(mid);
        if (!_narrow)
        {
            var right = new DockPanel { LastChildFill = false, Margin = new Thickness(10, 12, 12, 12) };
            DockPanel.SetDock(top, Dock.Top);
            right.Children.Add(top);
            DockPanel.SetDock(_random, Dock.Bottom);
            _random.Margin = new Thickness(0, 10, 0, 0);
            right.Children.Add(_random);
            grid.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = right }.Also(c => Grid.SetColumn(c, 4)));
        }

        root.Children.Add(grid);
        return root;
    }

    // The live copy of the render and three regions with the theme (#2515), snap / dock.
    private StackPanel PreviewPart()
    {
        var top = new StackPanel { Spacing = 8 };
        var others = new Button { Classes = { "pill" }, Content = "Other regions" };
        ToolTip.SetTip(others, "Show the next three saved regions. Starred regions come first.");
        others.Click += (_, _) => _previews.OtherRegions();
        DockPanel.SetDock(others, Dock.Right);
        top.Children.Add(new DockPanel
        {
            LastChildFill = false,
            Children = { others, new TextBlock { Text = "Preview", FontWeight = FontWeight.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center } },
        });
        if (_frame != null)
        {
            _preview ??= _frame.CreateMirror();
            var live = new Border { Child = _preview, CornerRadius = new CornerRadius(4), ClipToBounds = true, BorderBrush = SelBorder, BorderThickness = new Thickness(1) };
            ToolTip.SetTip(live, "The render as it is now");
            _previews.Live = live;
        }
        top.Children.Add(_previews);
        top.Children.Add(new TextBlock
        {
            Text = "The render as it is now, and saved regions with this theme. Click one to go there.",
            Foreground = CapsBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap,
        });
        top.Children.Add(_previewOn);
        var snap = new Button { Classes = { "action", "neutral" }, Content = "Snap render window beside me", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(snap, "Move the render window next to this editor, the same height, without overlapping it");
        snap.Click += (_, _) => _frame?.SnapBeside();
        var dock = new Button { Classes = { "pill", "dock" }, Content = "Dock render here", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(dock, "Show the render inside this editor (widens the window when the screen allows)");
        dock.Click += (_, _) => _frame?.Dock();
        top.Children.Add(snap);
        top.Children.Add(dock);
        return top;
    }

    private static Control Titled(string title, Control body)
    {
        var s = new StackPanel { Spacing = 8 };
        s.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 13 });
        s.Children.Add(body);
        return s;
    }

    private Control BuildCompact()
    {
        var vm = _boundVm;
        _compactSections = new List<(string, Func<Control>)>
        {
            ("Blend", () => _blend),
            ("Kind", () => Stack(_kind, _trap, _prime, _bivariate, _categorical)),
        };
        if (vm == null || vm.Show3D) _compactSections.Add(("Lighting (3D)", () => _lighting));
        _compactSections.Add(("In-set & background", () => Stack(_inSet, Rule(), _background)));
        if (vm == null || vm.ShowCycle) _compactSections.Add(("Cycle", () => _cycle));
        _compactSections.Add(("Post-FX", () => _postFx));
        _compactSections.Add(("Random", () => _random));
        _compactSections.Add(("Identity", () => _identity));
        _compactSections.Add(("Library", () => Stack(_previewOn, _library)));

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);
        var grad = new Border { Child = _gradient, Padding = new Thickness(10, 8) };
        DockPanel.SetDock(grad, Dock.Top);
        root.Children.Add(grad);

        var prev = new Button { Content = "‹", Classes = { "pill" } };
        var next = new Button { Content = "›", Classes = { "pill" } };
        ToolTip.SetTip(prev, "Previous section");
        ToolTip.SetTip(next, "Next section");
        prev.Click += (_, _) => ShowCompactSection((_compactIndex + _compactSections.Count - 1) % _compactSections.Count);
        next.Click += (_, _) => ShowCompactSection((_compactIndex + 1) % _compactSections.Count);
        var stepper = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6, Margin = new Thickness(10, 4, 10, 6) };
        stepper.Children.Add(prev);
        Grid.SetColumn(_sectionCombo, 1);
        stepper.Children.Add(_sectionCombo);
        Grid.SetColumn(next, 2);
        stepper.Children.Add(next);
        DockPanel.SetDock(stepper, Dock.Top);
        root.Children.Add(stepper);
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new Border { Padding = new Thickness(12, 4, 12, 12), Child = _compactBody } });

        _sectionCombo.ItemsSource = _compactSections.Select((s, i) => $"{s.Title}   {i + 1} / {_compactSections.Count}").ToList();
        ShowCompactSection(Math.Min(_compactIndex, _compactSections.Count - 1));
        return root;
    }

    private static StackPanel Stack(params Control[] parts)
    {
        var s = new StackPanel { Spacing = 12 };
        foreach (var p in parts) { Detach(p); s.Children.Add(p); }
        return s;
    }

    private void ShowCompactSection(int index)
    {
        if (_compactSections.Count == 0) return;
        // Release the parts of the section that was showing.
        if (_compactBody.Content is Control old)
        {
            _compactBody.Content = null;
            if (old is StackPanel sp && !IsPart(old)) sp.Children.Clear();
        }
        _compactIndex = index;
        var body = _compactSections[index].Build();
        Detach(body);
        _compactBody.Content = body;
        if (_sectionCombo.SelectedIndex != index) _sectionCombo.SelectedIndex = index;
    }

    private bool IsPart(Control c) => c == _blend || c == _kind || c == _lighting || c == _cycle || c == _postFx
        || c == _random || c == _identity || c == _inSet || c == _background || c == _library;

    // ── Light tabs ──────────────────────────────────────────────────────────

    private void WireLightTabs()
    {
        var key = this.FindControl<ToggleButton>("TabKey")!;
        var fill = this.FindControl<ToggleButton>("TabFill")!;
        var rim = this.FindControl<ToggleButton>("TabRim")!;
        var card = this.FindControl<Control>("LightCard")!;
        void Pick(string tag)
        {
            key.IsChecked = tag == "K";
            fill.IsChecked = tag == "F";
            rim.IsChecked = tag == "R";
            card.DataContext = _boundVm == null ? null : tag switch
            {
                "F" => _boundVm.FillLight,
                "R" => _boundVm.RimLight,
                _ => _boundVm.KeyLight,
            };
            card.IsEnabled = tag != "R" || _boundVm?.UseRim == true;
            _lightTag = tag;
        }
        key.Click += (_, _) => Pick("K");
        fill.Click += (_, _) => Pick("F");
        rim.Click += (_, _) => Pick("R");
        this.FindControl<LightCompassControl>("Compass")!.LightPicked += (_, tag) => Pick(tag);
        _pickLight = Pick;
    }

    private string _lightTag = "K";
    private Action<string>? _pickLight;

    // ── Library ─────────────────────────────────────────────────────────────

    private void WireLibrary()
    {
        var search = this.FindControl<TextBox>("LibrarySearch")!;
        var all = this.FindControl<ToggleButton>("FilterAll")!;
        ToggleButton[] narrow = [.. new[] { "FilterStar", "FilterMine", "FilterKind" }.Select(n => this.FindControl<ToggleButton>(n)!)];
        search.TextChanged += (_, _) => BuildLibrary();
        all.Click += (_, _) => { all.IsChecked = true; foreach (var t in narrow) t.IsChecked = false; BuildLibrary(); };
        foreach (var t in narrow)
            t.Click += (_, _) => { all.IsChecked = narrow.All(x => x.IsChecked != true); BuildLibrary(); };
    }

    private static readonly IBrush CapsBrush = new SolidColorBrush(Color.Parse("#8C8C8C"));
    private static readonly IBrush SelBorder = new SolidColorBrush(Color.Parse("#C8C864"));
    private static readonly IBrush StarBrush = new SolidColorBrush(Color.Parse("#FFCC00"));

    private void BuildLibrary()
    {
        var list = this.FindControl<StackPanel>("LibraryList");
        var vm = _boundVm;
        if (list == null || vm == null) return;
        list.Children.Clear();
        string q = this.FindControl<TextBox>("LibrarySearch")?.Text?.Trim() ?? "";
        bool mine = this.FindControl<ToggleButton>("FilterMine")?.IsChecked == true;
        bool sameKind = this.FindControl<ToggleButton>("FilterKind")?.IsChecked == true;
        bool starred = this.FindControl<ToggleButton>("FilterStar")?.IsChecked == true;
        var isStar = ColorThemeEditorViewModel.Favourites();
        string kindName = vm.Kind.ToString();

        var themes = vm.LibraryThemes.Where(t =>
            (q.Length == 0 || t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
            && (!mine || string.Equals(t.Category, "User", StringComparison.OrdinalIgnoreCase))
            && (!starred || isStar(t.Name))
            && (!sameKind || KindMatches(t.Kind, kindName)));

        string current = vm.LoadedThemeName ?? "";
        foreach (var g in themes.GroupBy(t => string.IsNullOrWhiteSpace(t.Category) ? "Other" : t.Category).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            list.Children.Add(new TextBlock { Text = g.Key.ToUpperInvariant(), Classes = { "caps" }, Foreground = CapsBrush, FontSize = 10, Margin = new Thickness(4, 10, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis });
            foreach (var t in g)
            {
                var swatch = new Border
                {
                    Width = 54, Height = 16, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center,
                    Background = ThemeGalleryViewModel.BuildSwatch(t.Swatch),
                };
                var text = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = t.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock { Text = t.Kind, FontSize = 10, Foreground = CapsBrush, TextTrimming = TextTrimming.CharacterEllipsis });
                bool fav = isStar(t.Name);
                var name = t.Name;
                var star = new TextBlock
                {
                    Text = fav ? "★" : "☆", Foreground = fav ? StarBrush : CapsBrush, FontSize = 14, Padding = new Thickness(4, 2),
                    Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTip.SetTip(star, (fav ? "Remove from" : "Add to") + " your favourites (every kind of this palette, as in the toolbar's theme gallery)");
                star.PointerPressed += (_, e) => { e.Handled = true; ColorThemeEditorViewModel.ToggleFavourite(name); BuildLibrary(); };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
                row.Children.Add(swatch);
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                Grid.SetColumn(star, 2);
                row.Children.Add(star);
                bool sel = string.Equals(t.Name, current, StringComparison.Ordinal);
                var item = new Border
                {
                    Child = row, Padding = new Thickness(6, 4), CornerRadius = new CornerRadius(4), Cursor = new Cursor(StandardCursorType.Hand),
                    BorderThickness = new Thickness(1), BorderBrush = sel ? SelBorder : Brushes.Transparent,
                    Background = sel ? new SolidColorBrush(Color.Parse("#26261A")) : Brushes.Transparent,
                };
                ToolTip.SetTip(item, string.IsNullOrWhiteSpace(t.Description) ? t.Name : t.Name + "\n" + t.Description);
                item.PointerPressed += (_, e) => { vm.OpenTheme(name); e.Handled = true; };
                list.Children.Add(item);
            }
        }
        if (list.Children.Count == 0)
            list.Children.Add(new TextBlock { Text = starred && q.Length == 0 && !mine && !sameKind ? "No favourite yet. Click ☆ on a theme to add one." : "No theme matches.", TextWrapping = TextWrapping.Wrap, Foreground = CapsBrush, Margin = new Thickness(6, 12) });
    }

    private static bool KindMatches(string themeKind, string editorKind)
    {
        string a = themeKind.Replace(" ", "").ToLowerInvariant(), b = editorKind.ToLowerInvariant();
        return a == b || (b == "gradient" && a.StartsWith("gradient")) || (b == "cycling" && (a.Contains("cycl") || a == "gradientcyclic"))
            || (b == "phong3d" && a.Contains("phong")) || (b == "pbr3d" && a.Contains("pbr"));
    }

    // ── Histogram ───────────────────────────────────────────────────────────

    private void KickHistogram()
    {
        if (!IsLoaded) return;
        _histTimer.Stop();
        _histTimer.Start();
    }

    private void UpdateHistogram()
    {
        var host = _frame?.Host;
        var strip = _boundVm?.GradientStrip;
        if (host == null || strip == null || _histBusy || _histToggle.IsChecked != true) return;
        _histBusy = true;
        Task.Run(() =>
        {
            double[]? hist = null;
            try
            {
                var frame = host.SnapshotFrame(out int w, out int h);
                if (w > 0 && h > 0) hist = GradientHistogram.Compute(frame, w, h, strip);
            }
            catch { }
            Dispatcher.UIThread.Post(() =>
            {
                _histBusy = false;
                if (hist != null) _bar.Histogram = hist;
            });
        });
    }

    // ── A | B compare ───────────────────────────────────────────────────────

    // A = the last frame shown while the theme was still as loaded / saved, so
    // it follows pans and zooms until the first edit, then holds.
    private void MaybeCaptureA()
    {
        if (_frame == null || _boundVm == null || _boundVm.IsDirty) return;
        var bmp = _frame.Mirror.CaptureBitmap();
        if (bmp != null) _frame.Mirror.CompareImage = bmp;
    }

    // ── View model ──────────────────────────────────────────────────────────

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundVm != null)
        {
            _boundVm.FocusNameRequested -= OnFocusNameRequested;
            _boundVm.LibraryChanged -= OnLibraryChanged;
            _boundVm.PropertyChanged -= OnVmChanged;
            _boundVm.ThemeLoaded -= OnThemeLoaded;
        }
        _boundVm = DataContext as ColorThemeEditorViewModel;
        _previews.Editor = _boundVm;
        if (_boundVm != null)
        {
            _boundVm.FocusNameRequested += OnFocusNameRequested;
            _boundVm.LibraryChanged += OnLibraryChanged;
            _boundVm.PropertyChanged += OnVmChanged;
            _boundVm.ThemeLoaded += OnThemeLoaded;
            BuildLibrary();
            _pickLight?.Invoke(_lightTag);
        }
        SyncStopFields();
        SyncTwoChannelSquare();
    }

    // #2266 — the 2D palette between its corner pickers.
    private Image? _twoChannelImage;
    private void SyncTwoChannelSquare()
    {
        if (_twoChannelImage == null) return;
        const int n = ColorThemeEditorViewModel.SquareSamples;
        var argb = _boundVm?.TwoChannelSquare;
        var old = _twoChannelImage.Source as IDisposable;
        _twoChannelImage.Source = argb is { Length: n * n } ? SquareBitmap(argb, n) : null;
        old?.Dispose();
    }

    private static global::Avalonia.Media.Imaging.WriteableBitmap SquareBitmap(uint[] argb, int n)
    {
        var bmp = new global::Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(n, n), new Vector(96, 96),
            global::Avalonia.Platform.PixelFormat.Bgra8888, global::Avalonia.Platform.AlphaFormat.Opaque);
        using var fb = bmp.Lock();
        var row = new int[n];
        for (int y = 0; y < n; y++)
        {
            Buffer.BlockCopy(argb, y * n * 4, row, 0, n * 4);
            System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, n);
        }
        return bmp;
    }

    private void SyncStopFields()
    {
        if (this.FindControl<Control>("StopFields") is { } f) f.IsVisible = _boundVm?.SelectedStop != null;
    }

    private void OnLibraryChanged(object? sender, EventArgs e) => BuildLibrary();

    private void OnThemeLoaded(object? sender, EventArgs e)
    {
        BuildLibrary();
        if (_frame != null) _frame.Mirror.CompareImage = null;   // retaken from the next clean frame
        KickHistogram();
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ColorThemeEditorViewModel.GradientStrip):
                KickHistogram();
                break;
            case nameof(ColorThemeEditorViewModel.TwoChannelSquare):
                SyncTwoChannelSquare();
                break;
            case nameof(ColorThemeEditorViewModel.SelectedStop):
                SyncStopFields();
                break;
            case nameof(ColorThemeEditorViewModel.Kind):
                if (this.FindControl<ToggleButton>("FilterKind")?.IsChecked == true) BuildLibrary();
                if (_mode == DockedRenderMode.Compact)
                {
                    // Sections that exist for the kind changed (Lighting, Cycle).
                    _mode = (DockedRenderMode)(-1);
                    ApplyRenderMode(DockedRenderMode.Compact);
                }
                break;
            case nameof(ColorThemeEditorViewModel.UseRim):
                _pickLight?.Invoke(_lightTag);
                break;
        }
    }

    private void OnFocusNameRequested(object? sender, EventArgs e)
    {
        // After "Save" in the unsaved-changes prompt: bring the window forward
        // and put the caret in the Name field (opening Identity if folded).
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (TopLevel.GetTopLevel(this) is not Window w || !w.IsVisible) return;
                w.Activate();
                if (_identity.FindAncestorOfType<Expander>() is { } exp) exp.IsExpanded = true;
                if (_mode == DockedRenderMode.Compact)
                {
                    int i = _compactSections.FindIndex(s => s.Title == "Identity");
                    if (i >= 0) ShowCompactSection(i);
                }
                var tb = this.FindControl<TextBox>("NameField");
                tb?.Focus();
                tb?.SelectAll();
            }
            catch { }
        }, DispatcherPriority.Background);
    }

    private void AttachSortMenu()
    {
        if (_sortMenuAttached || DataContext is not ColorThemeEditorViewModel vm) return;
        ComboSortMenu.Attach(this.FindControl<ComboBox>("RegionCombo"), vm.BuildRegionSortMenu);
        _sortMenuAttached = true;
    }

    private void OnHelpClick(object? sender, RoutedEventArgs e)
        => HelpViewerLauncher.Show(
            TopLevel.GetTopLevel(this) as Window,
            "User/ColorThemeEditor-Guide.md",
            null,
            "Colour Theme Editor — Help");
}

internal static class ControlExtensions
{
    /// <summary>Run <paramref name="f"/> on <paramref name="c"/> and return it (inline setup).</summary>
    public static T Also<T>(this T c, Action<T> f) where T : Control { f(c); return c; }
}
