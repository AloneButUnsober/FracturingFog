// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2498 — what a ColorGen theme has beside its source. DataContext: <see cref="ColorGenEditorViewModel"/>.</summary>
public sealed class ColorGenSectionsView : SectionsPanel
{
    private ColorGenEditorViewModel? _vm;

    public ColorGenSectionsView() : base("colorgen", "Every setting is at its default.")
    {
        Section("Theme", "--theme \"name\" · batch reads the saved theme", ThemeRows, "form.colorgen");
        Section("Inputs", "saved with the theme", Inputs, "form.colorgen");
        RestoreOpen();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnChanged;
            _vm = DataContext as ColorGenEditorViewModel;
            if (_vm != null) _vm.PropertyChanged += OnChanged;
            SyncChanged();
        };
        SyncChanged();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => SyncChanged();

    protected override bool OpensAtFirst(string title) => true;

    protected override (string Separator, (string Text, uint? Colour)[] Parts)? SummaryOf(string title)
        => _vm is not { } vm ? null
            : title == "Theme" ? (" · ", [(vm.ThemeName, null), (vm.Category, null)])
            : (" · ", [("trap " + vm.TrapShape, null), (vm.UseOutOfBounds ? "out of bounds" : "", vm.UseOutOfBounds ? vm.OutOfBoundsColor.ToUInt32() | 0xFF000000 : null)]);

    private static TextBox Plain(string path, string placeholder)
    {
        var t = TextValue(path, placeholder);
        t.FontFamily = FontFamily.Default;
        return t;
    }

    private Control ThemeRows()
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(Row("Name", Plain(nameof(ColorGenEditorViewModel.ThemeName), "a name"), "The name in the theme lists. Another name and Save renames the saved theme."));
        stack.Children.Add(Small(nameof(ColorGenEditorViewModel.NameNote), Warn));
        var category = new ComboBox { IsEditable = true, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 1) };
        category.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(nameof(ColorGenEditorViewModel.Categories)));
        category.Bind(ComboBox.TextProperty, new AvBinding(nameof(ColorGenEditorViewModel.Category)) { Mode = AvBindingMode.TwoWay });
        global::Avalonia.Automation.AutomationProperties.SetName(category, "Category");
        stack.Children.Add(Can(Row("Category", category, "Where the theme is filed in the lists. Pick one, or type a new one."), () => _vm != null && _vm.Current.Category != "User"));
        stack.Children.Add(Can(Row("Description", Plain(nameof(ColorGenEditorViewModel.Description), "optional"), "A line about the theme for the lists"), () => _vm?.Description.Length > 0));
        return stack;
    }

    private Control Inputs()
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(Can(Row("Trap shape", Pick(nameof(ColorGenEditorViewModel.TrapShapeChoices), nameof(ColorGenEditorViewModel.TrapShapeIndex)),
            "The shape that the input trap measures the orbit's distance to"), () => _vm != null && _vm.TrapShapeIndex != 0));
        stack.Children.Add(Note("For the input trap; Point is the same as trapMin. CPU only."));
        stack.Children.Add(Small(nameof(ColorGenEditorViewModel.TrapNote)));

        var on = new CheckBox { VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Margin = new Thickness(0, 0, 4, 0) };
        on.Bind(ToggleButton.IsCheckedProperty, new AvBinding(nameof(ColorGenEditorViewModel.UseOutOfBounds)) { Mode = AvBindingMode.TwoWay });
        global::Avalonia.Automation.AutomationProperties.SetName(on, "Out-of-bounds colour on");
        var colour = new ColorField("out-of-bounds colour", alpha: true);
        colour.Bind(ColorField.ColorProperty, new AvBinding(nameof(ColorGenEditorViewModel.OutOfBoundsColor)) { Mode = AvBindingMode.TwoWay });
        colour.Bind(IsEnabledProperty, new AvBinding(nameof(ColorGenEditorViewModel.UseOutOfBounds)));
        stack.Children.Add(Can(Row("Out of bounds", new StackPanel { Orientation = Orientation.Horizontal, Children = { on, colour } }),
            () => _vm?.UseOutOfBounds == true));
        stack.Children.Add(Note("The disk around the fractal when you zoom far out, beyond the escape radius. 2D escape-time types on the CPU."));
        return stack;
    }
}
