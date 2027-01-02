// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.ComponentModel;
using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;
using FfHelp = FracturingFog.UI.Avalonia.Controls.Help;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2498 (design board 68) — the ColorGen Editor on the code-editor shell. DataContext:
/// <see cref="ColorGenEditorViewModel"/>, which the bootstrap wires to the palette list and the render.</summary>
public sealed class ColorGenEditorView : UserControl, IDockedRenderClient
{
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));

    private readonly CodeEditorShell _shell;
    private readonly Border _strip = new() { Height = 26, CornerRadius = new CornerRadius(4), BorderBrush = new SolidColorBrush(Color.Parse("#3A3A3A")), BorderThickness = new Thickness(1) };
    private readonly TextBlock _stripNote = new() { FontSize = 11, Foreground = Dim, TextWrapping = TextWrapping.Wrap };
    private ColorGenEditorViewModel? _vm;

    public ColorGenEditorView()
    {
        RedesignTheme.Apply(this);
        FfHelp.SetTopic(this, "form.colorgen"); FfHelp.SetLabel(this, "ColorGen Editor");
        var sections = new ColorGenSectionsView { Margin = new Thickness(10, 8) };
        _shell = new CodeEditorShell("ColorGen", "the ColorGen Editor", DslLanguage.ColorGen, BuildHeader(),
            new ScrollViewer { Content = sections, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled })
        {
            CodeFirst = true,
            CodeColumnHolds = "the source, its problems and a summary of the language",
            RenderTop = BuildStrip(),
            Apply = () => Run(_vm?.ApplyCommand),
            ApplyFix = () => Run(_vm?.ApplyFixCommand),
        };
        _shell.Editor.FontSize = 14;
        _shell.Editor.PlaceholderText = "return hsv(smooth * 0.03, 0.85, 1);";
        _shell.Editor.Bind(DslCodeEditor.TextProperty, new AvBinding(nameof(ColorGenEditorViewModel.Source)) { Mode = AvBindingMode.TwoWay });
        _shell.Drawer.Add("language", "Language", BuildLanguage(), "Every input and function with a line about it");
        Content = _shell;

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control), Command = ReactiveUI.ReactiveCommand.Create(() => Run(_vm?.SaveCommand)) });
        DataContextChanged += (_, _) => Attach(DataContext as ColorGenEditorViewModel);
    }

    private static void Run(ICommand? command)
    {
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void Attach(ColorGenEditorViewModel? vm)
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
        ShowStrip();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ColorGenEditorViewModel.Banner) or nameof(ColorGenEditorViewModel.StatusText) or nameof(ColorGenEditorViewModel.StatusIsError)) Refresh();
        else if (e.PropertyName == nameof(ColorGenEditorViewModel.Strip)) ShowStrip();
    }

    private void Refresh()
    {
        if (_vm is not { } vm) return;
        _shell.SetBanner(vm.Banner, vm.Problems.Count > 0);
        _shell.SetStatus(vm.StatusText, vm.StatusIsError ? CodeStatus.Warning : CodeStatus.Good);
    }

    private void ShowStrip()
    {
        _strip.Background = ThemeGalleryViewModel.BuildSwatch(_vm?.Strip);
        _stripNote.Text = "Colours by iteration, from 0 to 500. " + (_vm?.StripNote is { Length: > 0 } note ? note + " " : "") + _vm?.WarpNote;
    }

    private void OnHelpRequested(string docId, string? anchor, string title)
        => HelpViewerLauncher.Show(TopLevel.GetTopLevel(this) as Window, docId, anchor, title);

    public void AttachFrame(DockedRenderFrame frame) => _shell.AttachFrame(frame);

    public void ApplyRenderMode(DockedRenderMode mode) => _shell.ApplyRenderMode(mode);

    private Control BuildStrip()
    {
        global::Avalonia.Automation.AutomationProperties.SetName(_strip, "Colours of the theme");
        return new StackPanel { Margin = new Thickness(12, 8), Spacing = 4, Children = { _strip, _stripNote } };
    }

    private Control BuildHeader()
    {
        var h = new EditorHeader();
        h.Names(nameof(ColorGenEditorViewModel.SavedNames), nameof(ColorGenEditorViewModel.SelectedSavedName), "Unsaved theme", "Open one of your saved ColorGen themes");
        h.Button("Save", nameof(ColorGenEditorViewModel.SaveCommand), "Save the theme (Ctrl+S). With another name in the Theme section it is renamed.", go: true);
        var copy = h.Button("Save as…", "", "Save a copy under another name");
        copy.Click += (_, _) => { if (_vm is { } vm) EditorHeader.AskCopyName(copy, vm.ThemeName + " copy", name => vm.Save(name)); };
        h.Button("Revert", nameof(ColorGenEditorViewModel.RevertCommand), "Back to the theme as it was saved or opened");
        h.More("New, write as C#, delete, help", More);
        h.Check("Auto-apply", nameof(ColorGenEditorViewModel.AutoApply), "Put every edit on the render, half a second after typing stops");
        h.Button("Apply", nameof(ColorGenEditorViewModel.ApplyCommand), "Compile the theme, put it in the theme list and on the render (Ctrl+Enter)", go: true);
        return h;
    }

    internal MenuFlyout More()
    {
        var menu = new MenuFlyout();
        if (_vm is not { } vm) return menu;
        EditorHeader.Item(menu, "New theme", vm.NewCommand, "Start again from the small example");
        EditorHeader.Item(menu, "Generate via ColorGen", vm.GenerateCommand, "Write the theme as a C# class under Models/ColorSchemes/Generated. It is in the application after the next build.");
        EditorHeader.Item(menu, vm.SelectedSavedName is { } name ? $"Delete \"{name}\"…" : "Delete…", vm.DeleteCommand, "Delete the saved theme");
        menu.Items.Add(new Separator());
        EditorHeader.Item(menu, "ColorGen guide", vm.OpenHelpCommand, "The language with examples, and this editor");
        return menu;
    }

    private static Control BuildLanguage()
    {
        var text = new SelectableTextBlock { Margin = new Thickness(12, 8), TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#B4B4B4")) };
        var lines = text.Inlines = new InlineCollection();
        void Title(string s) => lines.Add(new Run((lines.Count > 0 ? "\n" : "") + s + "\n") { FontWeight = FontWeight.SemiBold, Foreground = Brushes.Gainsboro });
        void Line(string name, string doc)
        {
            lines.Add(new Run(name) { Foreground = DslPalette.For(DslTokenKind.Function), FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace") });
            lines.Add(new Run("  " + doc + "\n"));
        }
        Title("A theme");
        lines.Add(new Run("let name = expression;   as many as you like, then one   return colour;\n"
            + "Operators: + - * / % ^   < <= > >= == !=   && || !   condition ? a : b   and .r .g .b of a colour\n"));
        foreach (var group in ColorGenVocabulary.Inputs)
        {
            Title(group.Title);
            foreach (var i in group.Inputs) Line(i.Name, i.Doc);
        }
        Title("Constants");
        foreach (var i in ColorGenVocabulary.Constants) Line(i.Name, i.Doc);
        Title("Functions");
        foreach (var f in DslSignatures.For(DslDialect.ColorGen).Values) Line(f.Display, f.Doc);
        return new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = text };
    }
}
