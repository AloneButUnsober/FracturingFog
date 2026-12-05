// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2074: a small line plot of sampled values (scaled to the largest), used for the
// Talbot carpet's grating profile: |psi(xi, 0)| over two periods, the truncated
// Fourier sum the carpet actually propagates (TalbotCarpetCalculator), so the plot
// shows the ringing a low mode count leaves at the slit edges.

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Line plot of <see cref="Samples"/>, 0 at the bottom, max at the top (#2074).</summary>
public sealed class ProfilePlot : Control
{
    public static readonly StyledProperty<double[]?> SamplesProperty =
        AvaloniaProperty.Register<ProfilePlot, double[]?>(nameof(Samples));
    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<ProfilePlot, string?>(nameof(Caption));

    public double[]? Samples { get => GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }
    public string? Caption { get => GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }

    static ProfilePlot() => AffectsRender<ProfilePlot>(SamplesProperty, CaptionProperty);

    public ProfilePlot()
    {
        Height = 64;
        MinWidth = 120;
    }

    private static readonly IBrush Face = new SolidColorBrush(Color.Parse("#151515"));
    private static readonly IPen Line = new Pen(new SolidColorBrush(Color.Parse("#9AD69A")), 1.5);
    private static readonly IPen Base = new Pen(new SolidColorBrush(Color.Parse("#333")), 1);
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9A9A9A"));

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        ctx.FillRectangle(Face, new Rect(0, 0, b.Width, b.Height), 3);
        double top = 4, bottom = b.Height - 4;
        ctx.DrawLine(Base, new Point(0, bottom), new Point(b.Width, bottom));
        var s = Samples;
        if (s is { Length: > 1 })
        {
            double max = 0;
            foreach (double v in s) if (double.IsFinite(v)) max = Math.Max(max, v);
            if (max <= 0) max = 1;
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                for (int i = 0; i < s.Length; i++)
                {
                    double v = double.IsFinite(s[i]) ? s[i] / max : 0;
                    var p = new Point(i * b.Width / (s.Length - 1), bottom - v * (bottom - top));
                    if (i == 0) gc.BeginFigure(p, false); else gc.LineTo(p);
                }
                gc.EndFigure(false);
            }
            ctx.DrawGeometry(null, Line, g);
        }
        if (!string.IsNullOrEmpty(Caption))
            ctx.DrawText(new FormattedText(Caption, System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, Typeface.Default, 10, Dim), new Point(4, 2));
    }
}
