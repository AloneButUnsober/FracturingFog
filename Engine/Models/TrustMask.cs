// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// TrustMask.cs (#2265, foundation F-C)
//
// The pixels a frame cannot vouch for, and the marks drawn on them. Of() reads what the calculators keep (the
// trust flags and drifts of the trajectory families, basin outcomes, escape counts); Paint() draws on a finished
// display buffer. Both run only while the overlay is on, so a frame without it is untouched. The live host and
// PosterRenderer use the same two calls. FF's own bookkeeping; no outside source.

using System;
using System.Threading.Tasks;

using FracturingFog.Calculators;
using FracturingFog.Render;

namespace FracturingFog.Models;

/// <summary>#2265 — the doubts of one frame, per pixel.</summary>
public sealed class TrustMask
{
    /// <summary>Per pixel, row by row; <see cref="TrustDoubt.None"/> = nothing to doubt.</summary>
    public required byte[] Doubts { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required TrustOverlayReport Report { get; init; }

    // Pixels that are not launches: not marked, and not counted. Null = every pixel counts.
    private bool[]? _absent;

    /// <summary>The mask of the <paramref name="w"/>×<paramref name="h"/> frame <paramref name="calc"/> last drew. A frame that has nothing to
    /// mark by comes back with <see cref="TrustOverlayReport.NotDrawn"/>.</summary>
    /// <param name="approximate">A live frame in cheaper arithmetic, which a final one follows.</param>
    public static TrustMask Of(object? calc, int w, int h, FractalType type, FractalParameters p, TrustOverlaySettings s, bool approximate = false)
    {
        if (calc == null) return Nothing(0, 0, "there is no frame yet");
        int n = w * h;
        if (FracturingFog.ViewState.FractalViewState.IsThreeD(type)) return Nothing(w, h, "3D views have no trust data per pixel");

        var d = new byte[n];
        string? whole = approximate ? "a live frame in cheaper arithmetic; a final one follows" : null;
        double limit = double.NaN;
        string? driftOf = null;
        bool[]? absent = null;
        bool known = true;

        if (calc is ITrustSource { Trust: { } t })
        {
            if (t.Flags.Length != n)
                whole = "a quick look at a lower resolution; the full frame follows";
            else
            {
                (absent, limit, driftOf) = Trajectories(t, calc, s, d);
                Keep(d, s.Doubts);
            }
        }
        else if (EscapeCounts(calc) is { Counts: { } it } e)
        {
            if (it.Length < n) return Nothing(w, h, "the frame was resized");
            if ((s.Doubts & TrustDoubt.AtCap) != 0)
                Parallel.For(0, h, y => { for (int i = y * w, end = i + w; i < end; i++) if (it[i] >= e.Cap) d[i] = (byte)TrustDoubt.AtCap; });
            if (calc is MandelbrotCalculator m && TrustLimits.DetailSpent(m.ZoomLog10, m.MaxUsefulZoomLog10))
                whole ??= FormattableString.Invariant($"past this centre's detail limit, a zoom of about 1e{m.MaxUsefulZoomLog10:F0}");
        }
        else if (BasinFieldPass.OutcomesOf(calc, type, p) is { } o && o.Outcomes.Length == n)
        {
            absent = Array.ConvertAll(o.Outcomes, k => k < -1);
            for (int i = 0; i < n; i++)
            {
                if (absent[i]) continue;
                if (o.Outcomes[i] < 0 && (s.Doubts & TrustDoubt.Undecided) != 0) d[i] = (byte)TrustDoubt.Undecided;
            }
        }
        else known = false;

        // The trajectory families trace in double; the escape-time ones say when they did.
        if (calc is ITrustSource || calc is IPrecisionLabelSource { LastPrecisionLabel: "SP" })
        {
            var (cx, cy, zoom) = calc is MandelbrotCalculator mb ? (mb.CenterX, mb.CenterY, mb.Zoom)
                : calc is FracturingFog.Interefaces.IFractalCalculator c ? (c.CenterX, c.CenterY, c.Zoom) : default;
            if (TrustLimits.DoubleSpent(cx, cy, zoom, w, h)) whole ??= TrustLimits.DoubleSpentReason;
        }

        // A formula that does not parse draws nothing to doubt.
        if (absent != null && whole == null && Array.TrueForAll(absent, a => a))
            return Nothing(w, h, calc is IFrameReadoutSource { LastReadoutIsProblem: true, LastReadout: { } problem } ? "nothing was drawn, " + problem : "the view has no launches");
        if ((s.Doubts & TrustDoubt.Frame) == 0) whole = null;
        if (!known && whole == null) return Nothing(w, h, "this fractal type keeps no trust data");

        return new TrustMask { Doubts = d, _absent = absent, Width = w, Height = h, Report = Counted(d, absent, limit, driftOf, whole) };
    }

    private static TrustOverlayReport Counted(byte[] d, bool[]? absent, double limit, string? driftOf, string? whole)
    {
        long marked = 0, undecided = 0, stopped = 0, drift = 0, cap = 0, pixels = d.Length;
        if (absent != null) foreach (bool a in absent) if (a) pixels--;
        foreach (byte b in d)
        {
            if (b == 0) continue;
            marked++;
            if ((b & (byte)TrustDoubt.Undecided) != 0) undecided++;
            if ((b & (byte)TrustDoubt.Stopped) != 0) stopped++;
            if ((b & (byte)TrustDoubt.Drift) != 0) drift++;
            if ((b & (byte)TrustDoubt.AtCap) != 0) cap++;
        }
        return new TrustOverlayReport(pixels, marked, undecided, stopped, drift, cap, limit, driftOf, whole);
    }

    // The trajectory families' own flags and drifts; the caller drops the doubts that are switched off.
    private static (bool[] Absent, double Limit, string? DriftOf) Trajectories(TrustField t, object calc, TrustOverlaySettings s, byte[] d)
    {
        const TrustFlag Early = TrustFlag.StepCap | TrustFlag.StepCollapsed | TrustFlag.NonFinite;
        bool drifts = t.DriftOf != null && t.Drift.Length == d.Length;
        double limit = !drifts ? double.NaN : s.DriftLimit > 0 ? s.DriftLimit
            : TrustLimits.Drift(t.Tolerance, calc is IGpuRouteSource g && TrustLimits.IsFp32(g.LastGpuRoute));
        var absent = new bool[d.Length];
        for (int i = 0; i < d.Length; i++)
        {
            var f = t.Flags[i];
            if (absent[i] = (f & TrustFlag.NotALaunch) != 0) continue;
            var b = (f & Early) != 0 ? TrustDoubt.Stopped : (f & TrustFlag.Undecided) != 0 ? TrustDoubt.Undecided : TrustDoubt.None;
            // NaN = not measured. A filled pixel stands for its ring pixel, as its outcome does.
            if (drifts && Math.Abs(t.Drift[i]) > limit) b |= TrustDoubt.Drift;
            d[i] = (byte)b;
        }
        return (absent, limit, t.DriftOf);
    }

    private static void Keep(byte[] d, TrustDoubt doubts)
    {
        if ((doubts & TrustDoubt.All) == TrustDoubt.All) return;
        for (int i = 0; i < d.Length; i++) d[i] &= (byte)doubts;
    }

    // Escape counts, fetched from the GPU when they stayed there: the overlay was asked for.
    private static (int[]? Counts, int Cap)? EscapeCounts(object calc) => calc switch
    {
        MandelbrotCalculator m => (m.IterationBuffer, m.MaxIterations),
        EscapeTimeCalculator e => (e.IterationBuffer, e.MaxIterations),
        IIterationCountSource g => (g.IterationCounts, g.IterationCap),
        _ => null,
    };

    /// <summary>A mask that marks nothing, and why.</summary>
    public static TrustMask Nothing(int w, int h, string why)
        => new() { Doubts = new byte[Math.Max(0, w * h)], Width = w, Height = h, Report = TrustOverlayReport.None(why) };

    /// <summary>The mask of the <paramref name="w"/>×<paramref name="h"/> frame a square canvas turns into (#2223), by the
    /// nearest canvas pixel, as <see cref="FracturingFog.Imaging.View2DRotation.ResampleInto"/> maps it.</summary>
    public TrustMask Turned(int w, int h, double rotationDeg)
    {
        if (Width != Height || Report.NotDrawn != null) return this;
        var d = new byte[w * h];
        var absent = _absent == null ? null : new bool[w * h];
        double th = rotationDeg * Math.PI / 180.0, c = Math.Cos(th), s = Math.Sin(th), half = Width * 0.5 - 0.5;
        Parallel.For(0, h, y =>
        {
            double vy = y + 0.5 - h * 0.5;
            for (int x = 0; x < w; x++)
            {
                double vx = x + 0.5 - w * 0.5;
                int ux = Math.Clamp((int)Math.Round(c * vx + s * vy + half), 0, Width - 1);
                int uy = Math.Clamp((int)Math.Round(-s * vx + c * vy + half), 0, Height - 1);
                d[y * w + x] = Doubts[uy * Width + ux];
                if (absent != null) absent[y * w + x] = _absent![uy * Width + ux];
            }
        });
        return new TrustMask
        {
            Doubts = d, _absent = absent, Width = w, Height = h,
            Report = Counted(d, absent, Report.DriftLimit, Report.DriftOf, Report.WholeFrame),   // of the picture, not its canvas
        };
    }

    /// <summary>The mask centred in a larger picture, whose border holds nothing to doubt.</summary>
    public TrustMask Padded(int w, int h)
    {
        var d = new byte[w * h];
        int ox = Math.Max(0, (w - Width) / 2), oy = Math.Max(0, (h - Height) / 2), cw = Math.Min(w, Width);
        for (int y = 0; y < Math.Min(h, Height); y++) Array.Copy(Doubts, y * Width, d, (oy + y) * w + ox, cw);
        return new TrustMask { Doubts = d, Width = w, Height = h, Report = Report };
    }

    /// <summary>Hatch period in pixels for a picture whose shorter side is <paramref name="shortSide"/>: the lines keep
    /// about the same share of the picture on a large export.</summary>
    public static int HatchPeriod(int shortSide) => Math.Max(8, (int)Math.Round(shortSide / 120.0));

    /// <summary>Draw the marks on <paramref name="argb"/> (this mask's size). A doubt about the whole frame greys all of it, or
    /// hatches it: a flat colour everywhere would leave no picture.</summary>
    public void Paint(uint[] argb, TrustOverlaySettings s)
    {
        if (!s.On || Report.NotDrawn != null || argb.Length < Doubts.Length) return;
        bool whole = Report.WholeFrame != null;
        if (!whole && Report.Marked == 0) return;
        int period = HatchPeriod(Math.Min(Width, Height)), line = Math.Max(2, period / 4);
        uint rgb = s.Rgb & 0xFFFFFF;
        Parallel.For(0, Height, y =>
        {
            for (int x = 0, i = y * Width; x < Width; x++, i++)
            {
                bool own = Doubts[i] != 0;
                if (!own && !whole) continue;
                uint c = argb[i];
                if (s.Style == TrustOverlayStyle.Desaturate) argb[i] = Grey(c);
                else if ((s.Style == TrustOverlayStyle.Marker && own) || (x + y) % period < line) argb[i] = (c & 0xFF000000u) | rgb;
            }
        });
    }

    // ITU-R BT.709 luminance weights (item 3.2: 0.2126, 0.7152, 0.0722) in 256ths; grey stays itself, so drawing twice changes nothing.
    private static uint Grey(uint c)
    {
        uint v = (54 * ((c >> 16) & 0xFF) + 183 * ((c >> 8) & 0xFF) + 19 * (c & 0xFF) + 128) >> 8;
        return (c & 0xFF000000u) | v << 16 | v << 8 | v;
    }

    /// <summary>The mask as a picture: white where a pixel is marked, black elsewhere. A doubt about the whole frame is all white.</summary>
    public uint[] ToImage()
    {
        bool whole = Report.WholeFrame != null;
        return Array.ConvertAll(Doubts, b => whole || b != 0 ? 0xFFFFFFFFu : 0xFF000000u);
    }
}
