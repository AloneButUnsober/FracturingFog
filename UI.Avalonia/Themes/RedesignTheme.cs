// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Linq;

using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.VisualTree;

namespace FracturingFog.UI.Avalonia.Themes;

/// <summary>
/// UI redesign 2026-11: gives a form the look of the design boards — the
/// <c>ffr</c> class (scoped styles in RedesignStyles.axaml) and the accent /
/// input resources in Redesign.axaml merged into its own resources, so only
/// redesigned forms change.
/// </summary>
public static class RedesignTheme
{
    private static readonly Uri Source = new("avares://FracturingFog.UI.Avalonia/Themes/Redesign.axaml");

    /// <summary>Apply the redesign look to <paramref name="root"/> and its subtree.</summary>
    public static void Apply(Control root)
    {
        if (!root.Classes.Contains("ffr")) root.Classes.Add("ffr");
        foreach (var d in root.Resources.MergedDictionaries)
            if (d is ResourceInclude ri && ri.Source == Source) return;
        root.Resources.MergedDictionaries.Add(new ResourceInclude(Source) { Source = Source });
    }

    /// <summary>
    /// The boards draw card headers in capitals ("NOW SHOWING"). Avalonia's
    /// TextBlock has no text-transform, so upper-case the literal text of every
    /// <c>TextBlock.section</c> under <paramref name="root"/> (bound headers are
    /// left alone).
    /// </summary>
    public static void CapsSectionHeaders(Control root)
    {
        foreach (var tb in root.GetVisualDescendants().OfType<TextBlock>())
        {
            if (!tb.Classes.Contains("section") || string.IsNullOrEmpty(tb.Text)) continue;
            if (tb.IsSet(TextBlock.TextProperty) && !HasBinding(tb)) tb.Text = tb.Text.ToUpperInvariant();
        }
    }

    private static bool HasBinding(TextBlock tb)
        => BindingOperations.GetBindingExpressionBase(tb, TextBlock.TextProperty) != null;
}
