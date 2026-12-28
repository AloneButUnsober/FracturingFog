// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/StatusLinePanel.cs
//
// #2272 — the status bar's text (first child) and badge strip (second). The badges give way first, by folding
// into their "more" button, until they are down to half of the room; then the text ends in an ellipsis.

using System;

using Avalonia;
using Avalonia.Controls;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2272 — a control that folds when narrow and can say how wide it would like to be.</summary>
public interface IFoldingStrip
{
    double NaturalWidth();
}

public sealed class StatusLinePanel : Panel
{
    public const double Gap = 12;

    /// <summary>The widths of the text and the badges in <paramref name="room"/>.</summary>
    public static (double Text, double Badges) Split(double room, double text, double badges)
    {
        if (badges <= 0) return (Math.Min(text, room), 0);
        double free = Math.Max(0, room - Gap);
        if (text + badges <= free) return (text, badges);
        double b = Math.Min(badges, Math.Max(free - text, free / 2));
        return (Math.Min(text, free - b), b);
    }

    private (double Text, double Badges) _widths;

    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count != 2) return default;
        var (text, strip) = (Children[0], Children[1]);
        text.Measure(new Size(double.PositiveInfinity, available.Height));
        double natural = strip is IFoldingStrip f ? f.NaturalWidth() : 0;
        double room = double.IsInfinity(available.Width) ? text.DesiredSize.Width + natural + Gap : available.Width;
        _widths = Split(room, text.DesiredSize.Width, natural);
        double wanted = text.DesiredSize.Width;
        strip.Measure(new Size(_widths.Badges, available.Height));
        // Whole badges fold, so the strip rarely fills its share: the text gets what is left.
        if (_widths.Badges > 0) _widths = (Math.Clamp(room - Gap - strip.DesiredSize.Width, 0, wanted), strip.DesiredSize.Width);
        // #2443: only a text that does not fit is measured at its share. Avalonia measures a changed text at the
        // width it was last given; at exactly the old text's width a longer one came out no wider, so this panel
        // was not asked again and the text stayed cut with room to spare.
        if (_widths.Text < wanted) text.Measure(new Size(_widths.Text, available.Height));
        return new Size(room, Math.Max(text.DesiredSize.Height, strip.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Children.Count != 2) return final;
        double h = Children[0].DesiredSize.Height;
        Children[0].Arrange(new Rect(0, Math.Max(0, (final.Height - h) / 2), _widths.Text, h));
        Children[1].Arrange(new Rect(Math.Max(0, final.Width - _widths.Badges), 0, _widths.Badges, final.Height));
        return final;
    }
}
