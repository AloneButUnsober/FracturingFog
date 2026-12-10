// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2073: complex-parameter picker (UI redesign board 19, "pick, don't type").
// A small Mandelbrot map (plain escape-time z -> z^2 + c, rendered once and
// cached for every picker) with a draggable marker two-way bound to a complex
// value's real and imaginary parts. Click or drag to place the marker; the arrow
// keys nudge it (Shift = ten times finer). With ShowJuliaPreview the corner shows
// the filled Julia set of the c under the pointer while hovering. Used for the
// Params forms' Julia c, Glynn c and Phoenix p, and meant for the Julibrot
// c-seeds and the Animation Editor / Math Plane pickers too.
//
// Not new: choosing a Julia c on a map of the Mandelbrot set is long-standing
// practice in fractal programs, resting on M being the set of c whose Julia set is
// connected (Douady & Hubbard; Peitgen & Richter, The Beauty of Fractals, 1986 -
// both in Docs/Resources-Bibliography.md).

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Mandelbrot-map picker for a complex parameter (#2073).</summary>
public sealed class ComplexPlanePicker : Control
{
    public static readonly StyledProperty<double> ReProperty =
        AvaloniaProperty.Register<ComplexPlanePicker, double>(nameof(Re), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> ImProperty =
        AvaloniaProperty.Register<ComplexPlanePicker, double>(nameof(Im), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> ShowJuliaPreviewProperty =
        AvaloniaProperty.Register<ComplexPlanePicker, bool>(nameof(ShowJuliaPreview));

    public static readonly StyledProperty<string> CaptionProperty =
        AvaloniaProperty.Register<ComplexPlanePicker, string>(nameof(Caption), "Mandelbrot map · drag to pick c");

    /// <summary>#2080 — a motion path to draw on the map (c-plane points), e.g. an
    /// animated Julia c's circle or cardioid walk. Null = none.</summary>
    public static readonly StyledProperty<System.Collections.Generic.IReadOnlyList<(double Re, double Im)>?> PathProperty =
        AvaloniaProperty.Register<ComplexPlanePicker, System.Collections.Generic.IReadOnlyList<(double Re, double Im)>?>(nameof(Path));

    /// <summary>#2080 — where the animated value is now (drawn on the path). Null = none.</summary>
    public static readonly StyledProperty<(double Re, double Im)?> PathHeadProperty =
        AvaloniaProperty.Register<ComplexPlanePicker, (double Re, double Im)?>(nameof(PathHead));

    /// <summary>#2080 — draw the picked value's marker (off when the value has no
    /// meaning for the path shown, e.g. a cardioid walk has no centre).</summary>
    public static readonly StyledProperty<bool> ShowMarkerProperty =
        AvaloniaProperty.Register<ComplexPlanePicker, bool>(nameof(ShowMarker), true);

    public System.Collections.Generic.IReadOnlyList<(double Re, double Im)>? Path { get => GetValue(PathProperty); set => SetValue(PathProperty, value); }
    public (double Re, double Im)? PathHead { get => GetValue(PathHeadProperty); set => SetValue(PathHeadProperty, value); }
    public bool ShowMarker { get => GetValue(ShowMarkerProperty); set => SetValue(ShowMarkerProperty, value); }

    /// <summary>Real part of the picked value.</summary>
    public double Re { get => GetValue(ReProperty); set => SetValue(ReProperty, value); }

    /// <summary>Imaginary part of the picked value.</summary>
    public double Im { get => GetValue(ImProperty); set => SetValue(ImProperty, value); }

    /// <summary>Show the Julia set of the hovered c in the top-right corner.</summary>
    public bool ShowJuliaPreview { get => GetValue(ShowJuliaPreviewProperty); set => SetValue(ShowJuliaPreviewProperty, value); }

    /// <summary>Text along the bottom edge.</summary>
    public string Caption { get => GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }

    // The map's window onto the c-plane: a square, imaginary axis up.
    public const double MinRe = -2.25, MaxRe = 0.75, MinIm = -1.5, MaxIm = 1.5;

    /// <summary>Arrow-key step; Shift divides it by ten.</summary>
    public const double NudgeStep = 0.01;

    private const int MapPx = 256, JuliaPx = 96;
    private static WriteableBitmap? s_map;
    private WriteableBitmap? _julia;
    private (double Re, double Im)? _hover;
    private bool _drag;

    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IPen YellowPen = new Pen(Yellow, 2);
    private static readonly IPen AxisPen = new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), 1);
    private static readonly IPen FramePen = new Pen(new SolidColorBrush(Color.Parse("#3A3A3A")), 1);
    private static readonly IBrush CaptionBrush = new SolidColorBrush(Color.Parse("#B4B4B4"));
    private static readonly IBrush CaptionBack = new SolidColorBrush(Color.FromArgb(0xA0, 0x10, 0x10, 0x10));

    static ComplexPlanePicker()
    {
        AffectsRender<ComplexPlanePicker>(ReProperty, ImProperty, ShowJuliaPreviewProperty, CaptionProperty,
            PathProperty, PathHeadProperty, ShowMarkerProperty);
        FocusableProperty.OverrideDefaultValue<ComplexPlanePicker>(true);
    }

    public ComplexPlanePicker()
    {
        Cursor = new Cursor(StandardCursorType.Cross);
        Width = 200;
        Height = 200;
    }

    // ── Pure mapping (tested) ──────────────────────────────────────────────

    // Orientation follows FF's 2D render, where +Im points DOWN the screen (a row below
    // the centre adds +Im; see Abstractions/ViewState/KfrLocation.cs). A maths-style
    // Im-up map drew the Julia preview mirrored against the render window (#2073).

    /// <summary>The c-plane point under (x, y) in a map of the given size (+Im down).</summary>
    public static (double Re, double Im) PlaneAt(double x, double y, double width, double height)
    {
        double u = width <= 0 ? 0 : x / width, v = height <= 0 ? 0 : y / height;
        return (MinRe + u * (MaxRe - MinRe), MinIm + v * (MaxIm - MinIm));
    }

    /// <summary>Where c sits in a map of the given size (may lie outside it).</summary>
    public static Point PointOf(double re, double im, double width, double height)
        => new((re - MinRe) / (MaxRe - MinRe) * width, (im - MinIm) / (MaxIm - MinIm) * height);

    /// <summary>The value after an arrow key: Left/Right move the real part,
    /// Up/Down the imaginary part, by <see cref="NudgeStep"/> (Shift: a tenth). The
    /// marker moves the way the arrow points, so Up lowers Im (+Im is down).
    /// Null for any other key.</summary>
    public static (double Re, double Im)? Nudge(double re, double im, Key key, bool fine)
    {
        double s = fine ? NudgeStep / 10 : NudgeStep;
        return key switch
        {
            Key.Left => (re - s, im),
            Key.Right => (re + s, im),
            Key.Up => (re, im - s),
            Key.Down => (re, im + s),
            _ => null,
        };
    }

    /// <summary>Escape count of z -> z^2 + c from z0 (0 = never escaped within max).</summary>
    public static int EscapeCount(double zr, double zi, double cr, double ci, int max)
    {
        for (int n = 1; n <= max; n++)
        {
            double r2 = zr * zr, i2 = zi * zi;
            if (r2 + i2 > 4) return n;
            zi = 2 * zr * zi + ci;
            zr = r2 - i2 + cr;
        }
        return 0;
    }

    // ── Bitmaps ────────────────────────────────────────────────────────────

    private static WriteableBitmap Map() => s_map ??= Render(MapPx, (x, y) =>
    {
        var (cr, ci) = PlaneAt(x + 0.5, y + 0.5, MapPx, MapPx);
        return EscapeCount(0, 0, cr, ci, 96);
    }, 96);

    private static WriteableBitmap JuliaOf(double cr, double ci) => Render(JuliaPx, (x, y) =>
    {
        double zr = -1.6 + (x + 0.5) * 3.2 / JuliaPx, zi = -1.6 + (y + 0.5) * 3.2 / JuliaPx;   // +Im down, as the render
        return EscapeCount(zr, zi, cr, ci, 64);
    }, 64);

    // Blue glow outside (brighter near the set), black inside.
    private static WriteableBitmap Render(int size, Func<int, int, int> count, int max)
    {
        var bytes = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int n = count(x, y), o = (y * size + x) * 4;
                double t = n == 0 ? 0 : Math.Sqrt((double)n / max);
                bytes[o] = (byte)(n == 0 ? 0 : 40 + 215 * t);      // B
                bytes[o + 1] = (byte)(n == 0 ? 0 : 20 + 140 * t);  // G
                bytes[o + 2] = (byte)(n == 0 ? 0 : 10 + 60 * t);   // R
                bytes[o + 3] = 255;
            }
        var bmp = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bmp.Lock())
            for (int y = 0; y < size; y++)
                System.Runtime.InteropServices.Marshal.Copy(bytes, y * size * 4, fb.Address + y * fb.RowBytes, size * 4);
        return bmp;
    }

    // ── Render ─────────────────────────────────────────────────────────────

    public override void Render(DrawingContext ctx)
    {
        var rect = new Rect(Bounds.Size);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        var map = Map();
        ctx.DrawImage(map, new Rect(0, 0, MapPx, MapPx), rect);

        // Axes through 0.
        var o = PointOf(0, 0, rect.Width, rect.Height);
        ctx.DrawLine(AxisPen, new Point(o.X, 0), new Point(o.X, rect.Height));
        ctx.DrawLine(AxisPen, new Point(0, o.Y), new Point(rect.Width, o.Y));
        ctx.DrawRectangle(null, FramePen, rect);

        // #2080 — the motion path and where the value is on it.
        if (Path is { Count: > 1 } path)
        {
            using (ctx.PushClip(rect))
            {
                var prev = PointOf(path[0].Re, path[0].Im, rect.Width, rect.Height);
                for (int i = 1; i < path.Count; i++)
                {
                    var cur = PointOf(path[i].Re, path[i].Im, rect.Width, rect.Height);
                    ctx.DrawLine(YellowPen, prev, cur);
                    prev = cur;
                }
                if (PathHead is { } h)
                    ctx.DrawEllipse(Yellow, null, PointOf(h.Re, h.Im, rect.Width, rect.Height), 4.5, 4.5);
            }
        }

        // Marker (clamped to the edge, hollow when the value lies off the map).
        var p = PointOf(Re, Im, rect.Width, rect.Height);
        bool inside = rect.Contains(p);
        var q = new Point(Math.Clamp(p.X, 0, rect.Width), Math.Clamp(p.Y, 0, rect.Height));
        if (ShowMarker)
        {
            ctx.DrawEllipse(null, YellowPen, q, 7, 7);
            if (inside) ctx.DrawEllipse(Yellow, null, q, 2, 2);
        }
        if (IsFocused) ctx.DrawRectangle(null, new Pen(Yellow, 1), rect.Deflate(1));

        if (ShowJuliaPreview && _hover != null && _julia != null)
        {
            double s = Math.Min(JuliaPx, rect.Width * 0.45);
            var jr = new Rect(rect.Width - s - 4, 4, s, s);
            ctx.DrawImage(_julia, new Rect(0, 0, JuliaPx, JuliaPx), jr);
            ctx.DrawRectangle(null, new Pen(Yellow, 1), jr);
        }

        var ft = new FormattedText(Caption ?? "", System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Typeface.Default, 10, CaptionBrush);
        ctx.FillRectangle(CaptionBack, new Rect(0, rect.Height - ft.Height - 4, rect.Width, ft.Height + 4));
        ctx.DrawText(ft, new Point(6, rect.Height - ft.Height - 2));
    }

    // ── Input ──────────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        _drag = true;
        e.Pointer.Capture(this);
        PickAt(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        if (_drag) PickAt(pos);
        if (ShowJuliaPreview)
        {
            var c = PlaneAt(pos.X, pos.Y, Bounds.Width, Bounds.Height);
            _hover = c;
            _julia = JuliaOf(c.Re, c.Im);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var n = Nudge(Re, Im, e.Key, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        if (n == null) return;
        if (n.Value.Re != Re) Re = n.Value.Re;
        if (n.Value.Im != Im) Im = n.Value.Im;
        e.Handled = true;
    }

    private void PickAt(Point pos)
    {
        double w = Bounds.Width, h = Bounds.Height;
        var (re, im) = PlaneAt(Math.Clamp(pos.X, 0, w), Math.Clamp(pos.Y, 0, h), w, h);
        // Four decimals is finer than a map pixel; the number boxes take more.
        re = Math.Round(re, 4);
        im = Math.Round(im, 4);
        if (re != Re) Re = re;
        if (im != Im) Im = im;
    }
}
