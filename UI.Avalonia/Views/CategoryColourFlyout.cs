// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The colour picker of one category (#2257 fates, #2267 every other family): the safe palette, a #RRGGBB
// box and Default.

using System;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;

using FracturingFog.Models;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2267 — the colour picker shared by the category legend and the Outcomes section.</summary>
internal static class CategoryColourFlyout
{
    /// <summary>The colours offered: the default fate palette, then the no-fate grey.</summary>
    internal static readonly string[] SafePalette =
        UserSystemFatePalette.Default.Append(UserSystemFatePalette.NoFate).Select(UserSystemFatePalette.Hex).ToArray();

    internal static Flyout Create(string name, string current, Action<string?> set)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        var stack = new StackPanel { Spacing = 6, Width = 250 };
        stack.Children.Add(new TextBlock { Text = "Colour · " + name, FontWeight = FontWeight.SemiBold });
        var wrap = new WrapPanel();
        foreach (string hex in SafePalette)
        {
            var b = new Button
            {
                Width = 24, Height = 24, Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(0),
                Background = new SolidColorBrush(Color.Parse(hex)),
                BorderBrush = new SolidColorBrush(Color.Parse("#2E2E2E")), BorderThickness = new Thickness(1),
            };
            ToolTip.SetTip(b, hex);
            b.Click += (_, _) => { set(hex); flyout.Hide(); };
            wrap.Children.Add(b);
        }
        stack.Children.Add(wrap);
        var hexBox = new TextBox { Text = current, FontFamily = new FontFamily("Consolas,Menlo,monospace"), PlaceholderText = "#RRGGBB" };
        var bad = new TextBlock
        {
            Text = "Not a colour: use #RRGGBB.", Foreground = new SolidColorBrush(Color.Parse("#FFCC00")), FontSize = 11, IsVisible = false,
        };
        hexBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (UserSystemFatePalette.ParseColour(hexBox.Text) == null) { bad.IsVisible = true; return; }
            set(hexBox.Text);
            flyout.Hide();
        };
        stack.Children.Add(hexBox);
        stack.Children.Add(bad);
        var def = new Button { Content = "Default", FontSize = 11 };
        def.Click += (_, _) => { set(null); flyout.Hide(); };
        stack.Children.Add(new DockPanel
        {
            Children =
            {
                def,
                new TextBlock
                {
                    Text = "safe palette · #hex + Enter", Foreground = new SolidColorBrush(Color.Parse("#9B9B9B")),
                    FontSize = 11, TextWrapping = TextWrapping.Wrap,
                },
            },
        });
        flyout.Content = stack;
        return flyout;
    }
}
