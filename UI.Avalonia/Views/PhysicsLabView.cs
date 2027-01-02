// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// PhysicsLabView.cs (#2256, Physics Lab P5b — boards 39-41 and 46 in Docs/Design/Physics-Lab/)
//
// The Physics Lab window on the shared code-editor shell (#2491, CodeEditorShell), which lays out the code, the
// render and the inspector by the width of the window. The Lab brings the header, the inspector (#2257: the
// shared User System sections) and the drawer's Symbols, Derived and Basins (#2484: what is only read).
//
// When the live type is not a User System type the Lab shows its Start view (board 46): try an
// example, write your own, or convert the User Potential / User Hamiltonian on screen.
// DataContext: the shell's PhysicsLabViewModel.

using System;
using System.ComponentModel;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Views;

public sealed class PhysicsLabView : UserControl, IDockedRenderClient
{
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));
    private static readonly IBrush Panel2 = new SolidColorBrush(Color.Parse("#1B1B1B"));
    private static readonly FontFamily Mono = new("Consolas, Cascadia Mono, monospace");

    private readonly CodeEditorShell _shell;
    // #2257 — the right column: the shared User System sections.
    private readonly SectionScroll _inspector;
    private readonly UserSystemSectionsView _sections = new() { Host = "lab", Margin = new Thickness(10, 8) };
    private readonly TextBlock _noSections = new()
    {
        Text = "Open or write a system to see its params, launch, outcomes, colouring and integrator.",
        Margin = new Thickness(12, 10), TextWrapping = TextWrapping.Wrap,
    };
    private readonly TextBlock _noBasins = new()
    {
        Text = "Open or write a system to see where its launches end.", Margin = new Thickness(12, 10), TextWrapping = TextWrapping.Wrap,
    };
    private readonly StackPanel _symbols = new() { Spacing = 6, Margin = new Thickness(12, 8) };
    private readonly StackPanel _derived = new() { Spacing = 10, Margin = new Thickness(12, 8) };
    private readonly Control _start;
    private PhysicsLabViewModel? _vm;

    public PhysicsLabView()
    {
        RedesignTheme.Apply(this);
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(this, "form.physics-lab"); FracturingFog.UI.Avalonia.Controls.Help.SetLabel(this, "Physics Lab");
        _sections.Bind(DataContextProperty, new AvBinding(nameof(PhysicsLabViewModel.Sections)));
        _inspector = new SectionScroll(new StackPanel { Children = { _noSections, _sections } }, _sections);
        _shell = new CodeEditorShell("PhysicsLab", "the Physics Lab", DslLanguage.System, BuildHeader(), _inspector)
        {
            CodeColumnHolds = "the system text, its problems and symbols",
            Apply = () => _vm?.Apply(),
            ApplyFix = () => _vm?.ApplyFix(),
        };
        _shell.Editor.PlaceholderText = "state x v\nx' = v\nv' = -x";
        _shell.Editor.Bind(DslCodeEditor.TextProperty, new AvBinding(nameof(PhysicsLabViewModel.Text)) { Mode = AvBindingMode.TwoWay });
        var symbols = new ScrollViewer { Content = _symbols, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var derived = new ScrollViewer { Content = _derived, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var basins = BuildBasins();
        _shell.Drawer.Add("symbols", "Symbols", symbols, "What the text declares: state, params, fates and monitors");
        _shell.Drawer.Add("derived", "Derived", derived, "What FF will integrate: the equations written out, and the Jacobian");
        _shell.Drawer.Add("basins", "Basins", basins, "Where the launches of the last frame ended, and how far to trust it");
        // #2168 — Help.Topic per pane: the code box opens the language reference, the rest their Lab sections.
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(_shell.Editor, "physics.language"); FracturingFog.UI.Avalonia.Controls.Help.SetLabel(_shell.Editor, "System");
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(symbols, "physics.symbols");
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(derived, "physics.derived");
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(basins, "physics.basins");
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(_shell.ProblemsPane, "physics.problems");
        FracturingFog.UI.Avalonia.Controls.Help.SetTopic(_inspector, "physics.inspector");   // the sections carry their own
        SyncSectionsVisibility();
        _start = BuildStart();
        Content = _shell;

        DataContextChanged += (_, _) => Attach(DataContext as PhysicsLabViewModel);
    }

    private void Attach(PhysicsLabViewModel? vm)
    {
        if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
        _vm = vm;
        _shell.Problems = vm?.Problems;
        if (vm == null) return;
        vm.PropertyChanged += OnVmChanged;
        RefreshBanner();
        RefreshStatus();
        RefreshSymbols();
        RefreshDerived();
        SyncSectionsVisibility();
        SyncStart();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PhysicsLabViewModel.LastGoodBanner):
            case nameof(PhysicsLabViewModel.BannerIsWarning):
                RefreshBanner();
                break;
            case nameof(PhysicsLabViewModel.StatusLine):
                RefreshStatus();
                break;
            case nameof(PhysicsLabViewModel.Symbols):
                RefreshSymbols();
                break;
            case nameof(PhysicsLabViewModel.JacobianCells):   // raised with the symbols too
                RefreshDerived();
                break;
            case nameof(PhysicsLabViewModel.IsStart):
                SyncStart();
                break;
            case nameof(PhysicsLabViewModel.Sections):
                SyncSectionsVisibility();
                break;
        }
    }

    private void SyncSectionsVisibility()
    {
        bool has = _vm?.Sections != null;
        _sections.IsVisible = _inspector.HasSections = has;
        _noSections.IsVisible = _noBasins.IsVisible = !has;
    }

    private void SyncStart() => _shell.Start = _vm?.IsStart == true ? _start : null;

    private void RefreshBanner()
    {
        if (_vm != null) _shell.SetBanner(_vm.LastGoodBanner, _vm.BannerIsWarning);
    }

    private void RefreshStatus()
    {
        if (_vm != null) _shell.SetStatus(_vm.StatusLine, _vm.Checking ? CodeStatus.Busy : _vm.IsValid ? CodeStatus.Good : CodeStatus.Warning);
    }

    // ── IDockedRenderClient ──

    public void AttachFrame(DockedRenderFrame frame) => _shell.AttachFrame(frame);

    public void ApplyRenderMode(DockedRenderMode mode) => _shell.ApplyRenderMode(mode);

    // ── Header: system picker, Examples, Save, Save as, Revert, Apply ──

    private Control BuildHeader()
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 8, 12, 6) };
        Thickness gap = new(0, 0, 8, 4);

        var pick = new ComboBox { MinWidth = 240, Margin = gap, PlaceholderText = "Unsaved system" };
        pick.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(PhysicsLabViewModel.Systems)));
        pick.Bind(SelectingItemsControl.SelectedItemProperty, new AvBinding(nameof(PhysicsLabViewModel.Picked)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(pick, "Open a built-in example or one of your saved systems (Library › Systems)");
        row.Children.Add(pick);

        var examples = new Button { Classes = { "action", "neutral" }, Content = "Examples ▾", Margin = gap };
        ToolTip.SetTip(examples, "Start from a built-in example: it opens with its own view");
        examples.Click += (_, _) =>
        {
            if (_vm == null) return;
            var menu = new MenuFlyout();
            foreach (var group in _vm.Examples.GroupBy(x => x.Group))
            {
                var sub = new MenuItem { Header = group.Key };
                foreach (var ex in group)
                {
                    var item = new MenuItem { Header = ex.Name };
                    if (ex.Note is { Length: > 0 } note) ToolTip.SetTip(item, note);
                    string name = ex.Name;
                    item.Click += (_, _) => _vm?.RequestOpen(name);
                    sub.Items.Add(item);
                }
                menu.Items.Add(sub);
            }
            menu.ShowAt(examples);
        };
        row.Children.Add(examples);

        var save = new Button { Classes = { "action", "go" }, Content = "Save", Margin = gap };
        save.Bind(Button.CommandProperty, new AvBinding(nameof(PhysicsLabViewModel.SaveCommand)));
        ToolTip.SetTip(save, "Save over this saved system; an example or an unsaved text is saved under the name beside Save as");
        row.Children.Add(save);

        var name = new TextBox { Width = 170, Margin = gap, PlaceholderText = "Name" };
        name.Bind(TextBox.TextProperty, new AvBinding(nameof(PhysicsLabViewModel.SaveName)) { Mode = AvBindingMode.TwoWay });
        row.Children.Add(name);
        var saveAs = new Button { Classes = { "action", "neutral" }, Content = "Save as", Margin = gap };
        saveAs.Bind(Button.CommandProperty, new AvBinding(nameof(PhysicsLabViewModel.SaveAsCommand)));
        ToolTip.SetTip(saveAs, "Save as a new system under this name (example names are taken)");
        row.Children.Add(saveAs);

        var revert = new Button { Classes = { "action", "neutral" }, Content = "Revert", Margin = gap };
        revert.Bind(Button.CommandProperty, new AvBinding(nameof(PhysicsLabViewModel.RevertCommand)));
        revert.Bind(IsEnabledProperty, new AvBinding(nameof(PhysicsLabViewModel.IsDirty)));
        ToolTip.SetTip(revert, "Back to the text the render shows");
        row.Children.Add(revert);

        var apply = new Button { Classes = { "action", "go" }, Content = "Apply", Margin = gap };
        apply.Bind(Button.CommandProperty, new AvBinding(nameof(PhysicsLabViewModel.ApplyCommand)));
        apply.Bind(IsEnabledProperty, new AvBinding(nameof(PhysicsLabViewModel.CanApply)));
        apply.Bind(ToolTip.TipProperty, new AvBinding(nameof(PhysicsLabViewModel.ApplyTip)));
        row.Children.Add(apply);

        var auto = new CheckBox { Content = "Auto-apply", Margin = gap, VerticalAlignment = VerticalAlignment.Center };
        auto.Bind(ToggleButton.IsCheckedProperty, new AvBinding(nameof(PhysicsLabViewModel.AutoApply)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(auto, "Render every text that compiles, 1.2 s after typing stops");
        row.Children.Add(auto);

        var status = new TextBlock { Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        status.Bind(TextBlock.TextProperty, new AvBinding(nameof(PhysicsLabViewModel.Status)));
        row.Children.Add(status);

        // #2258 — Route / Model / Drift badges, the slow-render state and the node-budget refusal.
        var badges = new PhysicsBadgeStrip { ShowStates = true, Margin = new Thickness(12, 0, 12, 6) };
        badges.Bind(DataContextProperty, new AvBinding(nameof(PhysicsLabViewModel.Badges)));
        var stack = new StackPanel();
        stack.Children.Add(row);
        stack.Children.Add(badges);
        return new Border { Child = stack, BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    // ── Basins (#2484): figures of the last frame ──

    private Control BuildBasins()
    {
        var fates = new ItemsControl { ItemTemplate = new FuncDataTemplate<UserSysFateRow>((r, _) => ShareRow(r), true) };
        fates.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(FractalParamsViewModel.UserSysFates)));
        var figures = new BasinFiguresView();
        figures.Bind(DataContextProperty, new AvBinding(nameof(FractalParamsViewModel.Basins)));
        var reliability = new ReliabilityView { StartsOpen = true };   // #2235
        reliability.Bind(DataContextProperty, new AvBinding(nameof(FractalParamsViewModel.Reliability)));
        var all = new StackPanel { Spacing = 6, Margin = new Thickness(12, 8), Children = { Heading("Share of the launches in the last frame"), fates, figures, reliability } };
        all.Bind(DataContextProperty, new AvBinding(nameof(PhysicsLabViewModel.Sections)));
        all.Bind(IsVisibleProperty, new AvBinding(nameof(PhysicsLabViewModel.Sections)) { Converter = global::Avalonia.Data.Converters.ObjectConverters.IsNotNull });
        return new ScrollViewer { Content = new Panel { Children = { _noBasins, all } }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private static Control ShareRow(UserSysFateRow? r)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,80,*,Auto"), Margin = new Thickness(0, 1) };
        if (r == null) return g;
        var colour = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        colour.Bind(Border.BackgroundProperty, new AvBinding(nameof(UserSysFateRow.Colour))
        {
            Converter = new global::Avalonia.Data.Converters.FuncValueConverter<uint, IBrush>(c => new SolidColorBrush(Color.FromUInt32(c))),
        });
        g.Children.Add(colour);
        void Cell(int column, TextBlock t)
        {
            t.FontFamily = Mono;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(t, column);
            g.Children.Add(t);
        }
        Cell(1, new TextBlock { Text = r.Name });
        var rule = new TextBlock { Text = r.Rule, Foreground = Dim, Margin = new Thickness(8, 0) };
        ToolTip.SetTip(rule, r.Rule);
        Cell(2, rule);
        var share = new TextBlock();
        share.Bind(TextBlock.TextProperty, new AvBinding(nameof(UserSysFateRow.ShareText)));
        Cell(3, share);
        return g;
    }

    // ── Symbols ──

    private void RefreshSymbols()
    {
        _symbols.Children.Clear();
        var vm = _vm;
        if (vm == null) return;
        if (!vm.HasSymbols)
        {
            _symbols.Children.Add(NotCompiled("symbols"));
            return;
        }
        _symbols.Children.Add(Pair("Kind", vm.SymKind));
        _symbols.Children.Add(Pair("State", vm.SymState));
        _symbols.Children.Add(Pair("Params", vm.SymParams));
        _symbols.Children.Add(Pair("Lets", vm.SymLets));
        _symbols.Children.Add(Pair("Fates", vm.SymFates));
        _symbols.Children.Add(Pair("Monitors", vm.SymMonitors));
        _symbols.Children.Add(Pair("Invariants", vm.SymInvariants));
    }

    private static Control NotCompiled(string what) => new TextBlock
    {
        Text = $"The text does not compile yet, so there are no {what}. The render keeps the last good system.", Foreground = Dim, TextWrapping = TextWrapping.Wrap,
    };

    // ── Derived ──

    private void RefreshDerived()
    {
        _derived.Children.Clear();
        var vm = _vm;
        if (vm == null) return;
        if (!vm.HasSymbols)
        {
            _derived.Children.Add(NotCompiled("equations"));
            return;
        }
        _derived.Children.Add(Heading("What FF will integrate"));
        _derived.Children.Add(new TextBlock
        {
            Text = "The equations after the potential / hamiltonian shorthand and the lets are expanded.",
            Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap,
        });
        foreach (var eq in vm.Equations)
            _derived.Children.Add(Formula(eq.Lhs + " =", eq.Rhs));
        if (vm.EnergyText is { } energy)
            _derived.Children.Add(Formula("energy =", energy));

        _derived.Children.Add(Heading("Jacobian"));
        var toggle = new ToggleButton { Content = vm.ShowJacobian ? "Hide Jacobian" : "Show Jacobian", IsChecked = vm.ShowJacobian, Classes = { "action", "neutral" } };
        ToolTip.SetTip(toggle, "∂(rate)/∂(state) by the same symbolic rules as d(f, v); computed on demand");
        toggle.Click += (_, _) => { if (_vm != null) _vm.ShowJacobian = !_vm.ShowJacobian; };
        var jrow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        jrow.Children.Add(toggle);
        jrow.Children.Add(new TextBlock { Text = vm.JacobianSummary, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
        _derived.Children.Add(jrow);
        if (vm.ShowJacobian) _derived.Children.Add(JacobianGrid(vm));
    }

    private static Control JacobianGrid(PhysicsLabViewModel vm)
    {
        int n = vm.JacobianSize;
        var cols = vm.JacobianColumns;
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (int j = 0; j < n; j++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (int i = 0; i <= n; i++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int j = 0; j < n; j++)
            Put(grid, new TextBlock { Text = "∂/∂" + cols[j], Foreground = Dim, FontSize = 11, Margin = new Thickness(6, 0) }, 0, j + 1);
        bool map = vm.Symbols?.System.IsMap == true;
        for (int i = 0; i < n; i++)
            Put(grid, new TextBlock { Text = cols[i] + (map ? " →" : "'"), Foreground = Dim, FontFamily = Mono, Margin = new Thickness(0, 2, 6, 2) }, i + 1, 0);
        foreach (var c in vm.JacobianCells)
        {
            var cell = new TextBlock
            {
                Text = c.Text, FontFamily = Mono, FontSize = 11, Opacity = c.Opacity, MaxWidth = 160,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 2),
            };
            ToolTip.SetTip(cell, $"∂{cols[c.Row]}{(map ? "→" : "'")}/∂{cols[c.Column]} = {c.Text}");
            Put(grid, cell, c.Row + 1, c.Column + 1);
        }
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        // The sparse list: the non-zero entries in full (the grid trims long ones).
        if (vm.JacobianSparse.Count > 0)
        {
            var list = new Expander { Header = $"Non-zero entries ({vm.JacobianSparse.Count})", IsExpanded = n > 6 };
            var lines = new StackPanel { Spacing = 2 };
            foreach (var s in vm.JacobianSparse)
                lines.Children.Add(new SelectableTextBlock { Text = s, FontFamily = Mono, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            list.Content = lines;
            stack.Children.Add(list);
        }
        return stack;
    }

    private static void Put(Grid g, Control c, int row, int col)
    {
        Grid.SetRow(c, row);
        Grid.SetColumn(c, col);
        g.Children.Add(c);
    }

    private static Control Heading(string text) => new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 0) };

    private static Control Pair(string key, string value)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("84,*") };
        g.Children.Add(new TextBlock { Text = key, Foreground = Dim });
        var v = new SelectableTextBlock { Text = value, FontFamily = Mono, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        return g;
    }

    // Typeset through the shared math renderer (UI.Avalonia/Latex, #755) when it reads the
    // expression; the plain text otherwise (and always as the tooltip and for copying).
    private static Control Formula(string lhs, string rhs)
    {
        var box = new StackPanel { Spacing = 2 };
        global::Avalonia.Media.Imaging.Bitmap? image = null;
        try { image = Latex.MathImageRenderer.TryRender(rhs, 0xFFDCDCDCu); }
        catch (InvalidOperationException) { image = null; }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new TextBlock { Text = lhs, FontFamily = Mono, VerticalAlignment = VerticalAlignment.Center });
        if (image != null)
        {
            var img = new Image { Source = image, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(img, rhs);
            row.Children.Add(img);
            box.Children.Add(row);
        }
        else
        {
            box.Children.Add(row);
            box.Children.Add(new SelectableTextBlock { Text = rhs, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 0, 0) });
        }
        return new Border { Child = box, Background = Panel2, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 6) };
    }

    // ── Start view (board 46) ──

    private Control BuildStart()
    {
        var stack = new StackPanel { Spacing = 14, Margin = new Thickness(24, 20), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(new TextBlock { Text = "Physics Lab", FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White });
        stack.Children.Add(new TextBlock
        {
            Text = "Write a dynamical system as text: its state, how each part changes, and how a launch ends. " +
                   "FF integrates it from every pixel and colours each launch by its fate.",
            Foreground = Dim, TextWrapping = TextWrapping.Wrap,
        });
        stack.Children.Add(StartCard("Try an example", "Open a built-in system (a pendulum, Duffing wells, Hénon–Heiles …) with its own view.",
            nameof(PhysicsLabViewModel.TryExampleCommand), null));
        stack.Children.Add(StartCard("Write your own", "Start from a six-line template: a damped spring with one attractor.",
            nameof(PhysicsLabViewModel.WriteOwnCommand), null));
        stack.Children.Add(StartCard("Convert a formula you already have", "Turn the User Potential or User Hamiltonian on screen into system text, keeping its view.",
            nameof(PhysicsLabViewModel.ConvertCommand), nameof(PhysicsLabViewModel.CanConvert)));
        return new ScrollViewer { Content = stack };
    }

    private static Control StartCard(string title, string body, string command, string? enabledBy)
    {
        var text = new StackPanel { Spacing = 4 };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White });
        text.Children.Add(new TextBlock { Text = body, Foreground = Dim, TextWrapping = TextWrapping.Wrap });
        var b = new Button
        {
            Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 10), Background = Panel2,
        };
        b.Bind(Button.CommandProperty, new AvBinding(command));
        if (enabledBy != null) b.Bind(IsEnabledProperty, new AvBinding(enabledBy));
        return b;
    }
}
