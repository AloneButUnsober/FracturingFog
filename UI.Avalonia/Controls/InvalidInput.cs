// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2516 — a text that cannot be used (letters in a number field, half a colour) keeps the keyboard focus
// when the user tabs on, with a yellow frame and the reason. Before, it was dropped without a word. Esc
// puts the old value back, and so does a click somewhere else: the mouse is never held back.

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Keeps the focus in a text box whose text cannot be used (#2516).</summary>
public static class InvalidInput
{
    public const string Class = "invalid";

    /// <summary>In XAML: the text box takes a colour (#RRGGBB).</summary>
    public static readonly AttachedProperty<bool> ColorProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("Color", typeof(InvalidInput));

    public static bool GetColor(TextBox t) => t.GetValue(ColorProperty);
    public static void SetColor(TextBox t, bool v) => t.SetValue(ColorProperty, v);

    static InvalidInput() => ColorProperty.Changed.AddClassHandler<TextBox>((t, e) =>
    {
        if (e.NewValue is true) Hold(t, () => IsHex(t.Text) ? null : NotAColor,
            () => BindingOperations.GetBindingExpressionBase(t, TextBox.TextProperty)?.UpdateTarget());
    });

    public const string NotAColor = "Not a colour: #RRGGBB";

    // As the view models read it: 0x and short forms too.
    private static bool IsHex(string? text)
    {
        string h = (text ?? "").Trim().TrimStart('#');
        if (h.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) h = h[2..];
        return uint.TryParse(h, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
    }

    /// <param name="problem">What is wrong with the text now, or null.</param>
    /// <param name="giveUp">Shows the value again.</param>
    public static void Hold(TextBox box, Func<string?> problem, Action giveUp)
    {
        box.Styles.Add(new Style(x => x.OfType<TextBox>().Class(Class).Template().OfType<Border>().Name("PART_BorderElement"))
        {
            Setters = { new Setter(Border.BorderBrushProperty, Brush.Parse("#FFCC00")), new Setter(Border.BorderThicknessProperty, new Thickness(2)) },
        });
        object? tip = null;
        bool escape = false;

        string? Problem() => string.IsNullOrWhiteSpace(box.Text) || box.IsReadOnly ? null : problem();
        void Clear()
        {
            if (!box.Classes.Remove(Class)) return;
            ToolTip.SetIsOpen(box, false);
            ToolTip.SetTip(box, tip);
            box.ClearValue(AutomationProperties.HelpTextProperty);
        }

        box.LosingFocus += (_, e) =>
        {
            if (e.NavigationMethod is not (NavigationMethod.Tab or NavigationMethod.Directional) || Problem() is not { } what || !e.TryCancel()) return;
            what += ". Esc: back to the old value.";
            if (!box.Classes.Contains(Class)) { tip = ToolTip.GetTip(box); box.Classes.Add(Class); }
            AutomationProperties.SetHelpText(box, what);
            ToolTip.SetTip(box, what);
            ToolTip.SetIsOpen(box, true);
        };
        box.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty && box.Classes.Contains(Class) && Problem() == null) Clear(); };
        box.LostFocus += (_, _) => Clear();
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || Problem() == null) return;
            giveUp();
            Clear();
            escape = e.Handled = true;
        }, RoutingStrategies.Tunnel);
        // Dialogs close on Esc when the key comes up.
        box.AddHandler(InputElement.KeyUpEvent, (_, e) => { if (e.Key == Key.Escape && escape) { escape = false; e.Handled = true; } }, RoutingStrategies.Tunnel);
    }
}
