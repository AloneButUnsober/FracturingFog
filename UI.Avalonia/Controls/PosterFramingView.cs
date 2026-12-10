// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2085 — the Poster form's preview pane and its mode thumbnails: the paper,
// the rendered preview inside it, and the on-screen view's frame drawn from
// PosterFraming (the export's own maths). Where the frame runs past the paper
// the view is cut (darkened bands); where it sits inside, the paper shows more
// fractal (Show more) or bars (Fit with bars). The overlay is cheap and
// redraws on every edit; the picture only changes on "Render preview".

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FracturingFog.Imaging;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed class PosterFramingView : Control
{
    public static readonly StyledProperty<double> PaperAspectProperty =
        AvaloniaProperty.Register<PosterFramingView, double>(nameof(PaperAspect), 2.0 / 3.0);
    public static readonly StyledProperty<double> FrameWProperty =
        AvaloniaProperty.Register<PosterFramingView, double>(nameof(FrameW), 1.0);
    public static readonly StyledProperty<double> FrameHProperty =
        AvaloniaProperty.Register<PosterFramingView, double>(nameof(FrameH), 1.0);
    public static readonly StyledProperty<PosterAspectMode> ModeProperty =
        AvaloniaProperty.Register<PosterFramingView, PosterAspectMode>(nameof(Mode));
    public static readonly StyledProperty<bool> ShowFrameProperty =
        AvaloniaProperty.Register<PosterFramingView, bool>(nameof(ShowFrame), true);
    public static readonly StyledProperty<IImage?> ImageProperty =
        AvaloniaProperty.Register<PosterFramingView, IImage?>(nameof(Image));
    public static readonly StyledProperty<string?> FrameLabelProperty =
        AvaloniaProperty.Register<PosterFramingView, string?>(nameof(FrameLabel));
    /// <summary>Paper width in device pixels for 1:1 display; 0 = fit to the bounds.</summary>
    public static readonly StyledProperty<double> PaperPixelWidthProperty =
        AvaloniaProperty.Register<PosterFramingView, double>(nameof(PaperPixelWidth));
    /// <summary>Thumbnail look: no label, thinner lines, a stand-in for the picture.</summary>
    public static readonly StyledProperty<bool> IsThumbnailProperty =
        AvaloniaProperty.Register<PosterFramingView, bool>(nameof(IsThumbnail));

    public double PaperAspect { get => GetValue(PaperAspectProperty); set => SetValue(PaperAspectProperty, value); }
    public double FrameW { get => GetValue(FrameWProperty); set => SetValue(FrameWProperty, value); }
    public double FrameH { get => GetValue(FrameHProperty); set => SetValue(FrameHProperty, value); }
    public PosterAspectMode Mode { get => GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
    public bool ShowFrame { get => GetValue(ShowFrameProperty); set => SetValue(ShowFrameProperty, value); }
    public IImage? Image { get => GetValue(ImageProperty); set => SetValue(ImageProperty, value); }
    public string? FrameLabel { get => GetValue(FrameLabelProperty); set => SetValue(FrameLabelProperty, value); }
    public double PaperPixelWidth { get => GetValue(PaperPixelWidthProperty); set => SetValue(PaperPixelWidthProperty, value); }
    public bool IsThumbnail { get => GetValue(IsThumbnailProperty); set => SetValue(IsThumbnailProperty, value); }

    static PosterFramingView()
    {
        AffectsRender<PosterFramingView>(PaperAspectProperty, FrameWProperty, FrameHProperty, ModeProperty,
            ShowFrameProperty, ImageProperty, FrameLabelProperty, IsThumbnailProperty);
        AffectsMeasure<PosterFramingView>(PaperPixelWidthProperty, PaperAspectProperty, FrameWProperty, FrameHProperty);
    }

    private const double PaperMargin = 12;
    private static readonly IBrush PaperFill = new SolidColorBrush(Color.Parse("#2E3A52"));
    private static readonly IBrush ThumbFill = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#1C2C4C"), 0), new GradientStop(Color.Parse("#6F8FC8"), 0.55), new GradientStop(Color.Parse("#14182A"), 1) },
    };
    private static readonly IBrush CutBand = new SolidColorBrush(Color.FromArgb(0xB0, 0x30, 0x30, 0x30));
    private static readonly IBrush Bars = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0));
    private static readonly IPen PaperPen = new Pen(new SolidColorBrush(Color.Parse("#E6E6E6")), 1);
    private static readonly IPen FramePen = new Pen(new SolidColorBrush(Color.Parse("#FFCC00")), 1, new DashStyle(new double[] { 4, 3 }, 0));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#C8C8C8"));

    /// <summary>The extent the drawing needs, in paper-height units.</summary>
    private (double W, double H) Extent()
    {
        double a = PaperAspect > 0 ? PaperAspect : 1;
        double fw = ShowFrame ? Math.Max(1, FrameW) : 1, fh = ShowFrame ? Math.Max(1, FrameH) : 1;
        return (a * fw, fh);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (PaperPixelWidth > 0 && PaperAspect > 0)
        {
            double u = PaperPixelWidth / PaperAspect;   // paper height in px
            var (ew, eh) = Extent();
            return new Size(ew * u + 2 * PaperMargin, eh * u + 2 * PaperMargin);
        }
        // Fit: take the space offered (the pane disables scrolling in this mode).
        double w = double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width;
        double h = double.IsInfinity(availableSize.Height) ? 400 : availableSize.Height;
        return new Size(w, h);
    }

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        double m = IsThumbnail ? 3 : PaperMargin;
        double a = PaperAspect > 0 ? PaperAspect : 1;
        var (ew, eh) = Extent();
        double u = PaperPixelWidth > 0 && !IsThumbnail
            ? PaperPixelWidth / a
            : Math.Max(1, Math.Min((b.Width - 2 * m) / ew, (b.Height - 2 * m) / eh));
        var c = new Point(b.Width / 2, b.Height / 2);
        var paper = new Rect(c.X - a * u / 2, c.Y - u / 2, a * u, u);
        var frame = new Rect(c.X - FrameW * a * u / 2, c.Y - FrameH * u / 2, FrameW * a * u, FrameH * u);

        // 1. The parts of the view that fall off the paper (cut).
        if (ShowFrame && (FrameW > 1.0005 || FrameH > 1.0005))
            ctx.FillRectangle(CutBand, frame);

        // 2. The paper: the rendered preview, or a stand-in.
        if (Image != null && !IsThumbnail)
            ctx.DrawImage(Image, new Rect(Image.Size), paper);
        else
            ctx.FillRectangle(IsThumbnail ? ThumbFill : PaperFill, paper);

        // 3. Bars (no preview yet, or a thumbnail): the paper outside the view.
        if (ShowFrame && Mode == PosterAspectMode.Letterbox && (Image == null || IsThumbnail))
        {
            var inner = frame.Intersect(paper);
            if (inner.Width > 0 && inner.Height > 0)
            {
                if (inner.Left > paper.Left + 0.5) ctx.FillRectangle(Bars, new Rect(paper.Left, paper.Top, inner.Left - paper.Left, paper.Height));
                if (inner.Right < paper.Right - 0.5) ctx.FillRectangle(Bars, new Rect(inner.Right, paper.Top, paper.Right - inner.Right, paper.Height));
                if (inner.Top > paper.Top + 0.5) ctx.FillRectangle(Bars, new Rect(paper.Left, paper.Top, paper.Width, inner.Top - paper.Top));
                if (inner.Bottom < paper.Bottom - 0.5) ctx.FillRectangle(Bars, new Rect(paper.Left, inner.Bottom, paper.Width, paper.Bottom - inner.Bottom));
            }
        }

        // 4. Outlines and the label.
        ctx.DrawRectangle(null, PaperPen, paper);
        if (!ShowFrame) return;
        ctx.DrawRectangle(null, FramePen, frame);
        if (!IsThumbnail && !string.IsNullOrEmpty(FrameLabel))
        {
            var text = new FormattedText(FrameLabel, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Typeface.Default, 11, LabelBrush);
            ctx.DrawText(text, new Point(frame.Left + 4, frame.Top + 3));
        }
    }
}
