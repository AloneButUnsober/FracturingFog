// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2493 — the header of an editor on the <see cref="CodeEditorShell"/>: the saved entries, buttons, switches and
/// a menu for the rest. It wraps in a narrow window. Commands and values are bound by name.</summary>
public sealed class EditorHeader : Border
{
    private static readonly Thickness Gap = new(0, 0, 8, 4);
    private readonly WrapPanel _row = new() { Margin = new Thickness(12, 8, 12, 6) };

    public EditorHeader()
    {
        Child = _row;
        BorderBrush = new SolidColorBrush(Color.Parse("#2E2E2E"));
        BorderThickness = new Thickness(0, 0, 0, 1);
    }

    public void Names(string items, string selected, string placeholder, string tip)
    {
        var pick = new ComboBox { MinWidth = 220, Margin = Gap, PlaceholderText = placeholder };
        pick.Bind(ItemsControl.ItemsSourceProperty, new AvBinding(items));
        pick.Bind(SelectingItemsControl.SelectedItemProperty, new AvBinding(selected) { Mode = AvBindingMode.TwoWay });
        ToolTip.SetTip(pick, tip);
        global::Avalonia.Automation.AutomationProperties.SetName(pick, placeholder);
        _row.Children.Add(pick);
    }

    public Button Button(string text, string command, string tip, bool go = false)
    {
        var b = new Button { Classes = { "action", go ? "go" : "neutral" }, Content = text, Margin = Gap };
        if (command.Length > 0) b.Bind(global::Avalonia.Controls.Button.CommandProperty, new AvBinding(command));
        ToolTip.SetTip(b, tip);
        _row.Children.Add(b);
        return b;
    }

    public void Check(string text, string path, string tip, string? enabled = null)
    {
        var c = new CheckBox { Content = text, Margin = Gap, VerticalAlignment = VerticalAlignment.Center };
        c.Bind(ToggleButton.IsCheckedProperty, new AvBinding(path) { Mode = AvBindingMode.TwoWay });
        if (enabled != null) c.Bind(IsEnabledProperty, new AvBinding(enabled));
        ToolTip.SetTip(c, tip);
        _row.Children.Add(c);
    }

    /// <summary>The ⋯ button; the menu is made when it opens.</summary>
    public void More(string tip, Func<MenuFlyout> menu)
    {
        var more = new Button { Classes = { "action", "neutral" }, Content = "⋯", Margin = Gap };
        ToolTip.SetTip(more, tip);
        global::Avalonia.Automation.AutomationProperties.SetName(more, "More");
        more.Click += (_, _) => menu().ShowAt(more);
        _row.Children.Add(more);
    }

    /// <summary>"Save as…": asks for the name beside the button, not in a window of its own.
    /// <paramref name="save"/> gives back why it did not save, or null.</summary>
    public static void AskCopyName(Control anchor, string suggested, Func<string, string?> save, string ask = "Name of the copy", string button = "Save copy")
    {
        var name = new TextBox { Text = suggested, MinWidth = 220 };
        global::Avalonia.Automation.AutomationProperties.SetName(name, ask);
        var why = new TextBlock { Foreground = Brush.Parse("#FFCC00"), FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 240, IsVisible = false };
        var ok = new Button { Classes = { "action", "go" }, Content = button, HorizontalAlignment = HorizontalAlignment.Right };
        var flyout = new Flyout { Content = new StackPanel { Classes = { "ffr" }, Spacing = 8, Children = { new TextBlock { Text = ask }, name, why, ok } } };
        void Save()
        {
            if (save(name.Text ?? "") is not { } problem) { flyout.Hide(); return; }
            (why.Text, why.IsVisible) = (problem, true);
        }
        ok.Click += (_, _) => Save();
        name.KeyDown += (_, e) => { if (e.Key == global::Avalonia.Input.Key.Enter) { e.Handled = true; Save(); } };
        flyout.Opened += (_, _) => { name.Focus(); name.SelectAll(); };
        flyout.ShowAt(anchor);
    }

    public static void Item(MenuFlyout menu, string text, ICommand? command, string tip)
    {
        var m = new MenuItem { Header = text, Command = command };
        ToolTip.SetTip(m, tip);
        menu.Items.Add(m);
    }
}
