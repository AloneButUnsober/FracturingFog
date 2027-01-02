// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;
using FfHelp = FracturingFog.UI.Avalonia.Controls.Help;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2493 (design board 64) — the editor of the Sandbox type, on the code-editor shell and in a window of its own.
/// DataContext: <see cref="SandboxViewModel"/>, whose host events the bootstrap wires.</summary>
public sealed class SandboxView : UserControl, IDockedRenderClient
{
    private readonly CodeEditorShell _shell;
    private SandboxViewModel? _vm;

    public SandboxView()
    {
        RedesignTheme.Apply(this);
        FfHelp.SetTopic(this, "form.sandbox"); FfHelp.SetLabel(this, "Sandbox");
        var sections = new SandboxSectionsView { Margin = new Thickness(10, 8) };
        _shell = new CodeEditorShell("Sandbox", "the Sandbox editor", DslLanguage.Sandbox, BuildHeader(), new SectionScroll(sections, sections))
        {
            CodeFirst = true,
            CodeColumnHolds = "the equation, its problems and a summary of the language",
            Apply = () => Run(_vm?.ApplyCommand),
            ApplyFix = () => Run(_vm?.ApplyFixCommand),
        };
        _shell.Editor.FontSize = 14;
        _shell.Editor.PlaceholderText = "z*z + c";
        _shell.Editor.Bind(DslCodeEditor.TextProperty, new AvBinding(nameof(SandboxViewModel.Source)) { Mode = AvBindingMode.TwoWay });
        _shell.Drawer.Add("language", "Language", BuildLanguage(), "Variables, functions and operators at a glance");
        FfHelp.SetTopic(_shell.Editor, "equation.grammar"); FfHelp.SetLabel(_shell.Editor, "Equation");
        FfHelp.SetTopic(_shell.ProblemsPane, "type.Sandbox");
        Content = _shell;

        Key(Key_S, KeyModifiers.Control, () => _vm?.SaveSelectedCommand);
        Key(Key_S, KeyModifiers.Control | KeyModifiers.Shift, () => _vm?.SaveCommand);
        DataContextChanged += (_, _) => Attach(DataContext as SandboxViewModel);
    }

    private const Key Key_S = global::Avalonia.Input.Key.S;

    private void Key(Key key, KeyModifiers modifiers, System.Func<System.Windows.Input.ICommand?> command)
        => KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(key, modifiers), Command = ReactiveUI.ReactiveCommand.Create(() => Run(command())) });

    private static void Run(System.Windows.Input.ICommand? command)
    {
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void Attach(SandboxViewModel? vm)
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
        Refresh();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SandboxViewModel.Banner) or nameof(SandboxViewModel.StatusText) or nameof(SandboxViewModel.StatusIsError)) Refresh();
    }

    private void Refresh()
    {
        if (_vm is not { } vm) return;
        _shell.SetBanner(vm.Banner, vm.Banner.Length > 0 && vm.StatusIsError);
        _shell.SetStatus(vm.StatusText, vm.StatusIsError ? CodeStatus.Warning : CodeStatus.Good);
    }

    private void OnHelpRequested(string docId, string? anchor, string title)
        => HelpViewerLauncher.Show(TopLevel.GetTopLevel(this) as Window, docId, anchor, title);

    public void AttachFrame(DockedRenderFrame frame) => _shell.AttachFrame(frame);

    public void ApplyRenderMode(DockedRenderMode mode) => _shell.ApplyRenderMode(mode);

    private Control BuildHeader()
    {
        var h = new EditorHeader();
        h.Names(nameof(SandboxViewModel.SavedNames), nameof(SandboxViewModel.SelectedSavedName), "Unsaved equation", "Open one of your saved Sandbox equations");
        h.Button("Save", nameof(SandboxViewModel.SaveSelectedCommand), "Save over the selected equation (Ctrl+S). An unsaved equation asks for a name.", go: true);
        h.Button("Save as…", nameof(SandboxViewModel.SaveCommand), "Save the equation under a name (Ctrl+Shift+S)");
        h.Button("Revert", nameof(SandboxViewModel.RevertCommand), "Back to the equation as it was saved or opened");
        h.More("Import, export, delete, help", More);
        h.Check("In fractal list", nameof(SandboxViewModel.Promote), "Promote the saved equation to the fractal list", nameof(SandboxViewModel.PromoteEnabled));
        h.Check("Auto-apply", nameof(SandboxViewModel.AutoApply), "Render every edit, half a second after typing stops");
        h.Button("Apply", nameof(SandboxViewModel.ApplyCommand), "Render the equation now (Ctrl+Enter)", go: true);
        return h;
    }

    internal MenuFlyout More()
    {
        var menu = new MenuFlyout();
        if (_vm is not { } vm) return menu;
        EditorHeader.Item(menu, "Import equations…", vm.ImportCommand, "Add saved Sandbox equations from a JSON file");
        EditorHeader.Item(menu, "Export all equations…", vm.ExportCommand, "Write all saved Sandbox equations to a JSON file");
        EditorHeader.Item(menu, vm.SelectedSavedName is { } name ? $"Delete \"{name}\"…" : "Delete…", vm.DeleteCommand, "Delete the selected saved equation");
        menu.Items.Add(new Separator());
        EditorHeader.Item(menu, "Help for this editor", vm.OpenHelpCommand, "Help for the Sandbox equation editor");
        return menu;
    }

    private static Control BuildLanguage() => new ScrollViewer
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Content = new SelectableTextBlock
        {
            Margin = new Thickness(12, 8), TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#B4B4B4")),
            Text = "The expression gives the next z. F1 in the equation opens the whole language.\n\n"
                 + "Variables:  z, c, n, prev\n"
                 + "Functions:  sin cos tan sinh cosh tanh exp log sqrt abs norm conj re im arg pow(a, b)\n"
                 + "Constants:  pi, e, i\n"
                 + "Operators:  + - * / ^   < > <= >= == !=   && || !\n"
                 + "Choice:  cond ? a : b   or   if cond then a else b\n"
                 + "Names:  let x = expr in body\n\n"
                 + "Example:  let zz = z*z in zz + c",
        },
    };
}
