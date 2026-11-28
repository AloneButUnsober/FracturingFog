// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/ToolbarOverflowPanel.cs
//
// #2056 — horizontal toolbar row that, when the window is too narrow, pushes
// its lowest-priority clusters out of the row so the pickers keep their room.
// The host shows them again from a "…" button (the child flagged
// IsOverflowButton), whose menu it builds from OverflowedChildren.

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Horizontal panel with priority-based overflow (#2056).</summary>
public sealed class ToolbarOverflowPanel : Panel
{
    /// <summary>Higher = stays in the row longer. Children without a priority
    /// never overflow.</summary>
    public static readonly AttachedProperty<int> PriorityProperty =
        AvaloniaProperty.RegisterAttached<ToolbarOverflowPanel, Control, int>("Priority", int.MaxValue);

    /// <summary>Marks the "…" button: shown only while something overflows.</summary>
    public static readonly AttachedProperty<bool> IsOverflowButtonProperty =
        AvaloniaProperty.RegisterAttached<ToolbarOverflowPanel, Control, bool>("IsOverflowButton");

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ToolbarOverflowPanel, double>(nameof(Spacing), 6);

    public static int GetPriority(Control c) => c.GetValue(PriorityProperty);
    public static void SetPriority(Control c, int v) => c.SetValue(PriorityProperty, v);
    public static bool GetIsOverflowButton(Control c) => c.GetValue(IsOverflowButtonProperty);
    public static void SetIsOverflowButton(Control c, bool v) => c.SetValue(IsOverflowButtonProperty, v);

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    static ToolbarOverflowPanel()
    {
        AffectsMeasure<ToolbarOverflowPanel>(SpacingProperty);
        ClipToBoundsProperty.OverrideDefaultValue<ToolbarOverflowPanel>(true);
    }

    private readonly HashSet<Control> _overflowed = new();

    /// <summary>Children currently pushed out of the row, in row order.</summary>
    public IReadOnlyList<Control> OverflowedChildren => Children.Where(c => _overflowed.Contains(c)).ToList();

    /// <summary>Raised when the overflowed set changes.</summary>
    public event EventHandler? OverflowChanged;

    protected override Size MeasureOverride(Size availableSize)
    {
        double spacing = Spacing;
        double height = 0;
        Control? overflowButton = null;
        var items = new List<Control>();
        foreach (var c in Children)
        {
            c.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            if (!c.IsVisible) continue;
            height = Math.Max(height, c.DesiredSize.Height);
            if (GetIsOverflowButton(c)) overflowButton = c;
            else items.Add(c);
        }

        static double Width(IEnumerable<Control> cs, double sp)
        {
            double w = 0; int n = 0;
            foreach (var c in cs) { w += c.DesiredSize.Width; n++; }
            return n > 0 ? w + sp * (n - 1) : 0;
        }

        var shown = new List<Control>(items);
        var hidden = new HashSet<Control>();
        double avail = availableSize.Width;
        if (!double.IsInfinity(avail) && Width(shown, spacing) > avail)
        {
            double buttonW = overflowButton != null ? overflowButton.DesiredSize.Width + spacing : 0;
            // Drop lowest priority first; among equals, the right-most first.
            var candidates = shown
                .Select((c, i) => (c, i))
                .Where(t => GetPriority(t.c) != int.MaxValue)
                .OrderBy(t => GetPriority(t.c)).ThenByDescending(t => t.i)
                .Select(t => t.c)
                .ToList();
            foreach (var c in candidates)
            {
                if (Width(shown, spacing) + buttonW <= avail) break;
                shown.Remove(c);
                hidden.Add(c);
            }
        }

        if (!hidden.SetEquals(_overflowed))
        {
            _overflowed.Clear();
            foreach (var c in hidden) _overflowed.Add(c);
            // Raise after layout settles: handlers may touch the visual tree.
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => OverflowChanged?.Invoke(this, EventArgs.Empty));
        }

        double width = Width(shown, spacing);
        if (_overflowed.Count > 0 && overflowButton != null) width += spacing + overflowButton.DesiredSize.Width;
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        double spacing = Spacing;
        Control? overflowButton = null;
        foreach (var c in Children)
        {
            if (GetIsOverflowButton(c)) { overflowButton = c; continue; }
            if (!c.IsVisible || _overflowed.Contains(c))
            {
                // Parked outside the clip: not drawn, not hit.
                c.Arrange(new Rect(-100000, 0, c.DesiredSize.Width, c.DesiredSize.Height));
                continue;
            }
            double h = c.DesiredSize.Height;
            double y = c.VerticalAlignment == VerticalAlignment.Stretch ? 0 : (finalSize.Height - h) / 2;
            c.Arrange(new Rect(x, Math.Max(0, y), c.DesiredSize.Width, c.VerticalAlignment == VerticalAlignment.Stretch ? finalSize.Height : h));
            x += c.DesiredSize.Width + spacing;
        }
        if (overflowButton != null)
        {
            if (_overflowed.Count > 0 && overflowButton.IsVisible)
            {
                double h = overflowButton.DesiredSize.Height;
                overflowButton.Arrange(new Rect(x, Math.Max(0, (finalSize.Height - h) / 2), overflowButton.DesiredSize.Width, h));
            }
            else overflowButton.Arrange(new Rect(-100000, 0, overflowButton.DesiredSize.Width, overflowButton.DesiredSize.Height));
        }
        return finalSize;
    }
}
