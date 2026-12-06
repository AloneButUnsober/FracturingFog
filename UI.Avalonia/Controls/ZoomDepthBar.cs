// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Controls/ZoomDepthBar.cs
//
// #2083 — the Video Zoom form's depth bar: a horizontal log10-zoom axis from
// 10^0 to 10^Max, ticked every power of ten (labelled every 10), with the span
// the video covers filled between Start and End. Unresolved ends draw nothing.

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed class ZoomDepthBar : Control
{
    public static readonly StyledProperty<double> MaxDecadesProperty =
        AvaloniaProperty.Register<ZoomDepthBar, double>(nameof(MaxDecades), 16.0);

    public static readonly StyledProperty<double?> StartDecadeProperty =
        AvaloniaProperty.Register<ZoomDepthBar, double?>(nameof(StartDecade));

    public static readonly StyledProperty<double?> EndDecadeProperty =
        AvaloniaProperty.Register<ZoomDepthBar, double?>(nameof(EndDecade));

    static ZoomDepthBar()
    {
        AffectsRender<ZoomDepthBar>(MaxDecadesProperty, StartDecadeProperty, EndDecadeProperty);
    }

    public ZoomDepthBar()
    {
        Height = 30;
        MinWidth = 120;
    }

    public double MaxDecades { get => GetValue(MaxDecadesProperty); set => SetValue(MaxDecadesProperty, value); }
    public double? StartDecade { get => GetValue(StartDecadeProperty); set => SetValue(StartDecadeProperty, value); }
    public double? EndDecade { get => GetValue(EndDecadeProperty); set => SetValue(EndDecadeProperty, value); }

    private static readonly IBrush Track = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30));
    private static readonly IBrush Fill = new SolidColorBrush(Color.FromRgb(0x4A, 0x8F, 0xD9));
    private static readonly IPen Tick = new Pen(new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), 1);
    private static readonly IPen EndMark = new Pen(Brushes.White, 2);
    private static readonly IBrush Label = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0));

    /// <summary>X position of <paramref name="decade"/> on a bar <paramref name="width"/> wide
    /// (decades below 0 clamp to the left edge; the axis starts at 10^-1 so the classic
    /// view, zoom ~0.13, sits just inside it).</summary>
    public static double XOf(double decade, double max, double width)
    {
        const double min = -1.0;
        double span = Math.Max(1.0, max - min);
        return Math.Clamp((decade - min) / span, 0.0, 1.0) * width;
    }

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width, barTop = 4, barH = 10;
        if (w <= 0) return;
        double max = Math.Max(1.0, MaxDecades);
        g.FillRectangle(Track, new Rect(0, barTop, w, barH), 3);

        if (StartDecade is double a && EndDecade is double b)
        {
            double x0 = XOf(Math.Min(a, b), max, w), x1 = XOf(Math.Max(a, b), max, w);
            g.FillRectangle(Fill, new Rect(x0, barTop, Math.Max(2, x1 - x0), barH), 3);
            double xe = XOf(b, max, w);
            g.DrawLine(EndMark, new Point(xe, barTop - 2), new Point(xe, barTop + barH + 2));
        }

        var tf = new Typeface(FontFamily.Default);
        for (int d = 0; d <= (int)Math.Floor(max); d++)
        {
            double x = XOf(d, max, w);
            bool major = d % 10 == 0;
            g.DrawLine(Tick, new Point(x, barTop + barH), new Point(x, barTop + barH + (major ? 5 : 2)));
            if (!major) continue;
            var ft = new FormattedText("10^" + d.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, tf, 9, Label);
            double lx = Math.Clamp(x - ft.Width / 2, 0, Math.Max(0, w - ft.Width));
            g.DrawText(ft, new Point(lx, barTop + barH + 5));
        }
    }
}
