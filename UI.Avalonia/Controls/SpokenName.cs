// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2516 — words for screen readers. A button that shows only a symbol ("⋯", "↺", a drawn icon) and a
// control with a help topic are announced by what the user can read on or beside them: the text inside,
// the label to the left, or the first sentence of the tooltip. A name set by hand always wins
// (AutomationProperties.Name).

using System;
using System.Linq;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Gives buttons and help targets without a name one for screen readers (#2516).</summary>
public static class SpokenName
{
    // The name given here; anything else in AutomationProperties.Name was set by hand.
    private static readonly AttachedProperty<string?> GivenProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Given", typeof(SpokenName));

    private static bool s_on;

    /// <summary>Once, when the app starts.</summary>
    public static void Install()
    {
        if (s_on) return;
        s_on = true;
        Control.LoadedEvent.AddClassHandler<Control>((c, _) => Give(c));
        // What a button says can change ("Record", "Stop"): look again when it is about to be read out.
        InputElement.GotFocusEvent.AddClassHandler<Control>((c, e) => { if (ReferenceEquals(e.Source, c)) Give(c); });
        // A list uses its rows again for other entries: look when the new one is shown.
        StyledElement.DataContextProperty.Changed.AddClassHandler<Control>((c, _) =>
        {
            if (c.IsLoaded && IsGiven(c)) Dispatcher.UIThread.Post(() => Give(c), DispatcherPriority.Background);
        });
        ToolTip.TipProperty.Changed.AddClassHandler<Control>((c, _) => { if (c.IsLoaded) Give(c); });
    }

    /// <summary>True when the name was found here and not set by hand.</summary>
    public static bool IsGiven(Control c) => c.GetValue(GivenProperty) is { } g && g == AutomationProperties.GetName(c);

    private static void Give(Control c)
    {
        bool button = c is Button, topic = !string.IsNullOrWhiteSpace(Help.GetTopic(c));
        if (!button && !topic) return;
        if (!string.IsNullOrEmpty(AutomationProperties.GetName(c)) && !IsGiven(c)) return;
        // Words of its own are read out anyway.
        if (c is ContentControl { Content: string own } && HasWords(own)) return;
        string? name = button ? OfButton(c) : Help.GetLabel(c) ?? Sentence(ToolTip.GetTip(c)) ?? Inside(c, 1);
        if (name == null) return;
        c.SetValue(GivenProperty, name);
        AutomationProperties.SetName(c, name);
    }

    private static string? OfButton(Control c)
    {
        if (Help.GetLabel(c) is { } label && HasWords(label)) return label;
        // A switch without text of its own belongs to the label beside it.
        if (c is ToggleSwitch or CheckBox or RadioButton)
            return (c is ContentControl { Content: Control } ? Inside(c, 2) : null) ?? Beside(c) ?? Sentence(ToolTip.GetTip(c));
        return Inside(c, 2) ?? Sentence(ToolTip.GetTip(c)) ?? Beside(c);
    }

    private static bool HasWords(string? s) => s != null && s.Any(char.IsLetterOrDigit);

    private static string? Inside(Control c, int most)
    {
        string s = string.Join(", ", c.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsVisible && HasWords(t.Text)).Select(t => Clean(t.Text!)).Take(most));
        return s.Length > 0 ? s : null;
    }

    private static string? Beside(Control c)
    {
        if (c.Parent is not Panel p) return null;
        int at = p.Children.IndexOf(c);
        var labels = p is Grid
            ? p.Children.OfType<TextBlock>().Where(t => Grid.GetRow(t) == Grid.GetRow(c) && Grid.GetColumn(t) < Grid.GetColumn(c)).OrderByDescending(Grid.GetColumn)
            : p.Children.Take(at).Reverse().OfType<TextBlock>();
        return labels.FirstOrDefault(t => HasWords(t.Text)) is { } l ? Clean(l.Text!) : null;
    }

    /// <summary>The first sentence of a tooltip.</summary>
    internal static string? Sentence(object? tip)
    {
        if (tip is not string s) return null;
        s = s.TrimStart().Split('\n')[0];
        int end = s.IndexOf(". ", StringComparison.Ordinal);
        if (end > 0) s = s[..end];
        return HasWords(s) && s != Help.TooltipSuffix ? Clean(s) : null;
    }

    private static string Clean(string s) => s.Trim().TrimEnd('.', ':', '…').Trim();
}
