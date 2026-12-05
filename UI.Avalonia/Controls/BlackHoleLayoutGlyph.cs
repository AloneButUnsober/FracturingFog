// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2074: a small picture of a Black Hole Shadows layout for the layout chooser:
// the holes as black discs on a dark sky (Binary, Single, Triangle, Square), a
// scatter for Custom and a field symbol for UserLens. Schematic only: the masses
// and separation are set by the rows below the chooser.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Schematic of one <see cref="BlackHoleLayout"/> (#2074).</summary>
public sealed class BlackHoleLayoutGlyph : Control
{
    public static readonly StyledProperty<BlackHoleLayout> LayoutProperty =
        AvaloniaProperty.Register<BlackHoleLayoutGlyph, BlackHoleLayout>(nameof(Layout));

    public BlackHoleLayout Layout { get => GetValue(LayoutProperty); set => SetValue(LayoutProperty, value); }

    static BlackHoleLayoutGlyph() => AffectsRender<BlackHoleLayoutGlyph>(LayoutProperty);

    public BlackHoleLayoutGlyph()
    {
        Width = 44;
        Height = 36;
    }

    private static readonly IBrush Sky = new SolidColorBrush(Color.Parse("#1E2430"));
    private static readonly IBrush Hole = Brushes.Black;
    private static readonly IPen Ring = new Pen(new SolidColorBrush(Color.Parse("#FFCC00")), 1);

    /// <summary>Hole centres in unit coordinates (-1..1) for the fixed layouts.</summary>
    public static (double X, double Y)[] Centres(BlackHoleLayout layout) => layout switch
    {
        BlackHoleLayout.Single => new[] { (0.0, 0.0) },
        BlackHoleLayout.Binary => new[] { (-0.45, 0.0), (0.45, 0.0) },
        BlackHoleLayout.Triangle => new[] { (0.0, -0.5), (-0.5, 0.35), (0.5, 0.35) },
        BlackHoleLayout.Square => new[] { (-0.42, -0.42), (0.42, -0.42), (-0.42, 0.42), (0.42, 0.42) },
        BlackHoleLayout.Custom => new[] { (-0.55, -0.3), (0.1, 0.4), (0.5, -0.35) },
        _ => Array.Empty<(double, double)>(),
    };

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        ctx.FillRectangle(Sky, new Rect(0, 0, b.Width, b.Height), 3);
        var c = new Point(b.Width / 2, b.Height / 2);
        double s = Math.Min(b.Width, b.Height) / 2 - 2;
        if (Layout == BlackHoleLayout.UserLens)
        {
            for (int i = 1; i <= 3; i++) ctx.DrawEllipse(null, Ring, c, s * 0.3 * i, s * 0.22 * i);
            return;
        }
        double r = Layout == BlackHoleLayout.Single ? s * 0.42 : Layout == BlackHoleLayout.Custom ? s * 0.16 : s * 0.24;
        foreach (var (x, y) in Centres(Layout))
        {
            var p = new Point(c.X + x * s, c.Y + y * s);
            ctx.DrawEllipse(Hole, Ring, p, r, r);
        }
    }
}
