// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Controls/Help.cs
//
// #2093 (help uplift H4, epic #2089) — the Help.Topic attached property and
// its friends. Any control, section (Expander, rail item) or form root may
// carry a topic key; the docs say which keys open them in their front matter
// (contexts:), and HelpContextMap (Abstractions/Help/HelpContext.cs) maps one
// to the other. F1, Shift+F1, right-click "Help on …", the "?" buttons, the
// help drawer and the Help Centre's Follow focus all read these values
// (Services/ContextHelpService.cs).
//
//   <Slider ctl:Help.Topic="form.relief-3d#shadows" ctl:Help.Flag="--relief-shadow" />
//   <UserControl ctl:Help.Topic="form.params" ctl:Help.TypeSpecific="True">
//
// A control's tooltip gains "F1 · More help" when it has a topic.
//
// In C#, write Controls.Help (the FracturingFog.Help namespace is also
// called Help).

using System;

using Avalonia;
using Avalonia.Controls;

namespace FracturingFog.UI.Avalonia.Controls;

public static class Help
{
    /// <summary>Text added to the tooltip of a control that has a topic.</summary>
    public const string TooltipSuffix = "F1 · More help";

    /// <summary>The help key (<c>form.relief-3d</c>, <c>cc.look</c>, <c>form.relief-3d#shadows</c>).</summary>
    public static readonly AttachedProperty<string?> TopicProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Topic", typeof(Help), inherits: false);

    /// <summary>Name shown for the control ("Help on '…'", the drawer's facts);
    /// defaults to its label, header or content text.</summary>
    public static readonly AttachedProperty<string?> LabelProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Label", typeof(Help));

    /// <summary>The batch flag that sets the same value (<c>--relief-shadow</c>, <c>--param Key=V</c>).</summary>
    public static readonly AttachedProperty<string?> FlagProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Flag", typeof(Help));

    /// <summary>Keyboard shortcut, when the control has no HotKey of its own.</summary>
    public static readonly AttachedProperty<string?> ShortcutProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Shortcut", typeof(Help));

    /// <summary>Default value, when the control can't say.</summary>
    public static readonly AttachedProperty<string?> DefaultProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Default", typeof(Help));

    /// <summary>On a form root: the form is about the active fractal type, so F1
    /// falls back to that type's library page before Help home.</summary>
    public static readonly AttachedProperty<bool> TypeSpecificProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("TypeSpecific", typeof(Help));

    static Help()
    {
        TopicProperty.Changed.AddClassHandler<Control>((c, _) => AppendTooltipSuffix(c));
        ToolTip.TipProperty.Changed.AddClassHandler<Control>((c, _) => AppendTooltipSuffix(c));
    }

    public static string? GetTopic(Control c) => c.GetValue(TopicProperty);
    public static void SetTopic(Control c, string? v) => c.SetValue(TopicProperty, v);
    public static string? GetLabel(Control c) => c.GetValue(LabelProperty);
    public static void SetLabel(Control c, string? v) => c.SetValue(LabelProperty, v);
    public static string? GetFlag(Control c) => c.GetValue(FlagProperty);
    public static void SetFlag(Control c, string? v) => c.SetValue(FlagProperty, v);
    public static string? GetShortcut(Control c) => c.GetValue(ShortcutProperty);
    public static void SetShortcut(Control c, string? v) => c.SetValue(ShortcutProperty, v);
    public static string? GetDefault(Control c) => c.GetValue(DefaultProperty);
    public static void SetDefault(Control c, string? v) => c.SetValue(DefaultProperty, v);
    public static bool GetTypeSpecific(Control c) => c.GetValue(TypeSpecificProperty);
    public static void SetTypeSpecific(Control c, bool v) => c.SetValue(TypeSpecificProperty, v);

    // A text tooltip on a control with a topic ends with "F1 · More help".
    // Only text tips change (a templated tip is left alone), and only once.
    private static void AppendTooltipSuffix(Control c)
    {
        if (string.IsNullOrWhiteSpace(GetTopic(c))) return;
        if (ToolTip.GetTip(c) is not string tip || tip.Length == 0) return;
        if (tip.EndsWith(TooltipSuffix, StringComparison.Ordinal)) return;
        ToolTip.SetTip(c, tip.TrimEnd() + "\n" + TooltipSuffix);
    }
}
