// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.ComponentModel;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;
using FfHelp = FracturingFog.UI.Avalonia.Controls.Help;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2492 (design boards 63 and 64) — the Equation Studio, the editor of the User Equation type (#1089: one equation
/// editor), on the code-editor shell. The header has the saved equations and Apply; the inspector
/// (<see cref="EquationSectionsView"/>) what is set beside the equation; the drawer's Derived tab what FF works out from it.
/// DataContext: <see cref="UserEquationViewModel"/>, whose host events the bootstrap wires. The clipboard is the view's.</summary>
public sealed class UserEquationView : UserControl, IDockedRenderClient
{
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));
    private static readonly FontFamily Mono = new("Consolas, Cascadia Mono, monospace");

    private readonly CodeEditorShell _shell;
    private UserEquationViewModel? _vm;

    public UserEquationView()
    {
        RedesignTheme.Apply(this);
        FfHelp.SetTopic(this, "form.calcgen");
        var sections = new EquationSectionsView { Margin = new Thickness(10, 8) };
        var inspector = new SectionScroll(sections, sections);
        _shell = new CodeEditorShell("UserEquation", "the Equation Studio", DslLanguage.Equation, BuildHeader(), inspector)
        {
            CodeFirst = true,
            CodeColumnHolds = "the equation, its problems and the derived maths",
            Apply = () => Run(_vm?.ApplyCommand),
            ApplyFix = () => Run(_vm?.ApplyFixCommand),
        };
        _shell.Editor.FontSize = 14;
        _shell.Editor.PlaceholderText = "z*z + c   (C#-style text is accepted too: Ctrl+. converts it)";
        _shell.Editor.Bind(DslCodeEditor.TextProperty, new AvBinding(nameof(UserEquationViewModel.Source)) { Mode = AvBindingMode.TwoWay });
        var derived = BuildDerived();
        _shell.Drawer.Add("derived", "Derived", derived, "What FF works out from the equation: derivatives, deep zoom, normals, LaTeX");
        FfHelp.SetTopic(_shell.Editor, "equation.grammar");
        FfHelp.SetTopic(_shell.ProblemsPane, "equation.problems");
        FfHelp.SetTopic(derived, "equation.derived");
        FfHelp.SetTopic(inspector, "type.UserEquation");
        Content = _shell;

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control), Command = ReactiveUI.ReactiveCommand.Create(() => Run(_vm?.SaveSelectedCommand)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift), Command = ReactiveUI.ReactiveCommand.Create(() => Run(_vm?.SaveCommand)) });
        DataContextChanged += (_, _) => Attach(DataContext as UserEquationViewModel);
    }

    private static void Run(System.Windows.Input.ICommand? command)
    {
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void Attach(UserEquationViewModel? vm)
    {
        if (_vm != null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.HelpRequested -= OnHelpRequested;
        }
        _vm = vm;
        _shell.Problems = vm?.Problems;
        if (vm == null) return;
        vm.PropertyChanged += OnVmChanged;
        vm.HelpRequested += OnHelpRequested;
        RefreshBanner();
        RefreshStatus();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UserEquationViewModel.Banner) or nameof(UserEquationViewModel.BannerIsWarning)) RefreshBanner();
        else if (e.PropertyName is nameof(UserEquationViewModel.StatusLine) or nameof(UserEquationViewModel.StatusIsError)) RefreshStatus();
    }

    private void RefreshBanner()
    {
        if (_vm != null) _shell.SetBanner(_vm.Banner, _vm.BannerIsWarning);
    }

    private void RefreshStatus()
    {
        if (_vm != null) _shell.SetStatus(_vm.StatusLine, _vm.IsCompiling ? CodeStatus.Busy : _vm.StatusIsError ? CodeStatus.Warning : CodeStatus.Good);
    }

    private void OnHelpRequested(string docId, string? anchor, string title)
        => HelpViewerLauncher.Show(TopLevel.GetTopLevel(this) as Window, docId, anchor, title);

    // ── IDockedRenderClient ──

    public void AttachFrame(DockedRenderFrame frame) => _shell.AttachFrame(frame);

    public void ApplyRenderMode(DockedRenderMode mode) => _shell.ApplyRenderMode(mode);

    // ── Header ──

    private Control BuildHeader()
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 8, 12, 6) };
        Thickness gap = new(0, 0, 8, 4);

        var pick = new ComboBox { MinWidth = 220, Margin = gap, PlaceholderText = "Unsaved equation" };
        pick.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(UserEquationViewModel.SavedNames)));
        pick.Bind(SelectingItemsControl.SelectedItemProperty, new AvBinding(nameof(UserEquationViewModel.SelectedSavedName)) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(pick, "Open one of your saved equations, with its settings");
        row.Children.Add(pick);

        void Add(string text, string command, string tip, bool go = false)
        {
            var b = new Button { Classes = { "action", go ? "go" : "neutral" }, Content = text, Margin = gap };
            b.Bind(Button.CommandProperty, new AvBinding(command));
            ToolTip.SetTip(b, tip);
            row.Children.Add(b);
        }
        void Check(string text, string path, string tip, string? enabled = null)
        {
            var c = new CheckBox { Content = text, Margin = gap, VerticalAlignment = VerticalAlignment.Center };
            c.Bind(ToggleButton.IsCheckedProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay });
            if (enabled != null) c.Bind(IsEnabledProperty, new AvBinding(enabled));
            ToolTip.SetTip(c, tip);
            row.Children.Add(c);
        }
        Add("Examples…", nameof(UserEquationViewModel.OpenCookbookCommand), "Pick a curated equation from the cookbook. Replaces the equation and re-centres the view.");
        Add("Save", nameof(UserEquationViewModel.SaveSelectedCommand), "Save over the selected equation, with its settings (Ctrl+S). An unsaved equation asks for a name.", go: true);
        Add("Save as…", nameof(UserEquationViewModel.SaveCommand), "Save the equation and its settings under a name (Ctrl+Shift+S)");
        Add("Revert", nameof(UserEquationViewModel.RevertCommand), "Back to the equation as it was saved or opened, with the settings that are saved with it");
        Add("Morph…", nameof(UserEquationViewModel.OpenMorphCommand), "Render an N-frame PNG sequence morphing between two equations (1-t)·A + t·B.");

        var more = new Button { Classes = { "action", "neutral" }, Content = "⋯", Margin = gap };
        ToolTip.SetTip(more, "Import, delete, paste LaTeX or MathML, CalcGen files, guides");
        global::Avalonia.Automation.AutomationProperties.SetName(more, "More");
        more.Click += (_, _) => More().ShowAt(more);
        row.Children.Add(more);

        Check("In fractal list", nameof(UserEquationViewModel.Promote), "Promote the saved equation to the fractal list", nameof(UserEquationViewModel.PromoteEnabled));
        Check("CalcGen", nameof(UserEquationViewModel.UseCalcGen),
            "Off: the interpreter renders the equation. On: Apply also compiles it with CalcGen, for SIMD speed and deep zoom. The interpreter keeps rendering every edit either way.");
        Check("Auto-apply", nameof(UserEquationViewModel.AutoApply), "Render every edit, about two seconds after typing stops");

        var apply = new Button { Classes = { "action", "go" }, Content = "Apply", Margin = gap };
        apply.Bind(Button.CommandProperty, new AvBinding(nameof(UserEquationViewModel.ApplyCommand)));
        apply.Bind(ToolTip.TipProperty, new AvBinding(nameof(UserEquationViewModel.UseCalcGen))
        {
            Converter = new FuncValueConverter<bool, string>(calcGen => calcGen
                ? "Compile the equation with CalcGen and load it as the calculator, without a rebuild (Ctrl+Enter)"
                : "Render the equation now (Ctrl+Enter)"),
        });
        row.Children.Add(apply);
        return new Border { Child = row, BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    internal MenuFlyout More()
    {
        var menu = new MenuFlyout();
        void Item(string text, System.Windows.Input.ICommand? command, string tip)
        {
            var m = new MenuItem { Header = text, Command = command };
            ToolTip.SetTip(m, tip);
            menu.Items.Add(m);
        }
        void Do(string text, Func<Task> run, string tip)
        {
            var m = new MenuItem { Header = text };
            m.Click += async (_, _) => await run();
            ToolTip.SetTip(m, tip);
            menu.Items.Add(m);
        }
        if (_vm is not { } vm) return menu;
        Item("Import equations…", vm.ImportCommand, "Import saved equations from JSON (one equation or many)");
        Item(vm.SelectedSavedName is { } name ? $"Delete \"{name}\"…" : "Delete…", vm.DeleteCommand, "Delete the selected saved equation");
        menu.Items.Add(new Separator());
        Do("Paste LaTeX", PasteLatex, "Convert LaTeX math on the clipboard into an equation (best-effort subset)");
        Do("Paste MathML", PasteMathml, "Convert presentation MathML on the clipboard (e.g. from Word / LibreOffice) into an equation");
        var tidy = new MenuItem { Header = "Tidy brackets of a paste", ToggleType = MenuItemToggleType.CheckBox, IsChecked = vm.MinimiseImportBrackets, StaysOpenOnClick = true };
        ToolTip.SetTip(tidy, "On: Paste LaTeX and Paste MathML drop redundant brackets from the imported equation, e.g. ((z^2)) + (c) becomes z^2 + c. A bracket is removed only when the equation's meaning (its parse tree) is unchanged; an import that does not parse is left exactly as converted. Remembered between sessions.");
        tidy.Click += (_, _) => vm.MinimiseImportBrackets = tidy.IsChecked;
        menu.Items.Add(tidy);
        menu.Items.Add(new Separator());
        Item("Compile + Save calculator", vm.HotLoadAndPersistCommand, "With CalcGen on: compile and load, and write the generated source under %LOCALAPPDATA%/FracturingFog/UserCalculators/. The calculator is loaded again on the next launch.");
        Item("Generate via CalcGen", vm.GenerateViaCalcGenCommand, "With CalcGen on: write a generated calculator to Calculators/Generated/. Rebuild the app to pick it up.");
        menu.Items.Add(new Separator());
        Item("Help for this editor", vm.OpenEditorHelpCommand, "The Equation Studio at a glance");
        Item("Equation Guide", vm.OpenEquationGuideCommand, "The Fractal Equation Design Guide: how equations work, what to change for which result, with worked examples");
        Item("CalcGen Help", vm.OpenCalcGenHelpCommand, "The CalcGen User Guide: grammar, operators, examples, gating rules");
        return menu;
    }

    // ── Derived maths ──

    // Straight from the parsed equation: the flags are the gates CalcGen puts into the generated calculator. A text that does
    // not parse leaves the last good one here.
    private Control BuildDerived()
    {
        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(12, 8) };
        // Typeset math (#755), scaled down to the width and never cut off.
        var image = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxHeight = 112, HorizontalAlignment = HorizontalAlignment.Center };
        image.Bind(Image.SourceProperty, new AvBinding(nameof(UserEquationViewModel.MathImage)));
        var box = new Border { Child = image, Background = new SolidColorBrush(Color.Parse("#1B1B1B")), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 6) };
        box.Bind(IsVisibleProperty, new AvBinding(nameof(UserEquationViewModel.HasMathImage)));
        stack.Children.Add(box);

        Button Copy(string text, string label, Func<UserEquationViewModel, string> value, string tip)
        {
            var b = new Button { Classes = { "pill" }, Content = text, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 0, 0, 0) };
            b.Click += async (_, _) => { if (_vm is { } vm) await CopyToClipboard(value(vm), label); };
            ToolTip.SetTip(b, tip);
            return b;
        }
        void Line(string label, string path, params Button[] copies)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("92,*,Auto") };
            g.Children.Add(new TextBlock { Text = label, Foreground = Dim });
            var v = new SelectableTextBlock { FontFamily = Mono, TextWrapping = TextWrapping.Wrap };
            v.Bind(TextBlock.TextProperty, new AvBinding(path));
            Grid.SetColumn(v, 1);
            g.Children.Add(v);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.AddRange(copies);
            Grid.SetColumn(buttons, 2);
            g.Children.Add(buttons);
            stack.Children.Add(g);
        }
        Line("AST", nameof(UserEquationViewModel.PreviewAstText), Copy("Copy", "AST", vm => vm.PreviewAstText, "Copy the parsed equation"));
        Line("LaTeX", nameof(UserEquationViewModel.PreviewLatexText),
            Copy("Copy", "LaTeX", vm => vm.PreviewLatexText, "Copy the interpreted equation as portable LaTeX (Overleaf / KaTeX / MathJax / Word)."),
            Copy("Copy MathML", "MathML", vm => vm.PreviewMathmlText, "Copy the interpreted equation as presentation MathML — paste/import into Word or LibreOffice as an editable equation."));
        Line("dz/dc", nameof(UserEquationViewModel.PreviewDpDcText), Copy("Copy", "dz/dc", vm => vm.PreviewDpDcText, "Copy the derivative by c"));
        Line("dz/dz", nameof(UserEquationViewModel.PreviewDpDzText), Copy("Copy", "dz/dz", vm => vm.PreviewDpDzText, "Copy the derivative by z"));
        Line("SA", nameof(UserEquationViewModel.PreviewSaText));
        Line("Perturbation", nameof(UserEquationViewModel.PreviewPerturbText));
        Line("DE / normals", nameof(UserEquationViewModel.PreviewDeText));
        Line("Flags", nameof(UserEquationViewModel.PreviewFlagsText));
        // What CalcGen accelerates, or why it cannot compile the equation.
        var report = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        report.Bind(TextBlock.TextProperty, new AvBinding(nameof(UserEquationViewModel.CalcGenReport)));
        stack.Children.Add(report);
        return new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    // ── Clipboard ──

    private async Task CopyToClipboard(string? text, string label)
    {
        if (_vm == null || string.IsNullOrEmpty(text) || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try
        {
            await clipboard.SetValueAsync(DataFormat.Text, text);
            _vm.ShowStatus($"✓ {label} copied");
        }
        catch (Exception ex)
        {
            _vm.ShowStatus($"Copy failed: {ex.Message}", isError: true);
        }
    }

    // #764 / #765 — MathML / LaTeX from the clipboard; the view model converts it and reports.
    private async Task PasteMathml() { if (await ReadClipboardText() is { } text) _vm?.ImportMathmlFromText(text); }

    private async Task PasteLatex() { if (await ReadClipboardText() is { } text) _vm?.ImportLatexFromText(text); }

    private async Task<string?> ReadClipboardText()
    {
        if (_vm == null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return null;
        try
        {
            return await clipboard.TryGetTextAsync() ?? string.Empty;
        }
        catch (Exception ex)
        {
            _vm.ShowStatus($"Clipboard read failed: {ex.Message}", isError: true);
            return null;
        }
    }
}
