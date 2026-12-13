// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Controls/HelpButton.cs
//
// #2093 — the "?" in a form's header. It has no topic of its own: a click
// opens help for the nearest Help.Topic above it (its section, else the
// form), the same place F1 on the form's background would open — in the
// drawer beside the form. Yellow, like the other help affordances.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed class HelpButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>Help for this control instead of the button's own place —
    /// for a content host (the Control Center's section), the content in it.</summary>
    public static readonly StyledProperty<Control?> ForProperty =
        AvaloniaProperty.Register<HelpButton, Control?>(nameof(For));

    public Control? For
    {
        get => GetValue(ForProperty);
        set => SetValue(ForProperty, value);
    }

    public HelpButton()
    {
        Content = "?";
        FontWeight = FontWeight.Bold;
        Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00));
        MinWidth = 26;
        ToolTip.SetTip(this, "Help on this form (F1 for the control you are on; Shift+F1: What's this?)");
    }

    protected override void OnClick()
    {
        base.OnClick();
        var target = For is ContentControl { Content: Control inner } ? inner : For ?? this;
        ContextHelpService.OpenFor(target);
    }
}
