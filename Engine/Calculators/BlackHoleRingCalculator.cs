// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// BlackHoleRingCalculator.cs (#1947, gravitational-scattering set §2.6)
//
// Free test particles around a Schwarzschild black hole with a Bach-Weyl ring (Scattering/BlackHoleRing.cs,
// after Semerák & Suková, MNRAS 404, 545, 2010). Two views of the equatorial section (r, u^r):
//  • Section (default): their Poincaré section. A row of orbits starts on the section at u^r = 0 across
//    the visible r range (moving up, u^z ≥ 0 from the normalisation), each is followed for a proper time
//    and every equatorial crossing (both directions, as they record) is plotted. Without the ring the
//    motion is integrable and every orbit draws a closed curve; the ring breaks that into islands and a
//    chaotic sea.
//  • Fates: each pixel is a launch from the section point; colour by captured by the black hole, hit the
//    ring, escaped, or still bound at the time limit.
// The vertical axis is u^r times BhRingVelocityScale (r and u^r differ by two orders of magnitude, and
// the 2D camera has one pitch). Grey: outside the accessible region (no u^z ≥ 0 at that (r, u^r)).
//
// #2163 — GPU: the Fates view runs on the GPU ODE template (Scattering/BlackHoleRingGpu.cs, fp64 through
// the software double library) via the shared OdeGpuFrame, as the #2049 families do; FF_GPU_ODE forces
// GPU / CPU and the live view follows GPU compute (Ctrl+G, #2197). Double only: fp32 cannot hold the
// ring's field near the ring (BlackHoleRingGpu's header), so live frames stay fp64 and a GPU without
// doubles leaves the frame on the CPU. The Section view records every crossing of its orbits and stays
// on the CPU.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class BlackHoleRingCalculator : IFractalCalculator, IPhysicalFieldSource, ITrustSource, FracturingFog.Rendering.ISubRectRender, IHeightFieldSource,
    FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator,
    FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.ILiveFrameCalculator, ISolidBlockSource
{
    /// <summary>#2049 — pixels the last frame filled from a traced ring (solid blocks), 0 when it traced all.</summary>
    public long LastSolidFilled { get; private set; }
    // #2163 — the GPU route of the Fates view (shared ODE frame) and the live-frame contract (#2197).
    public FracturingFog.Render.GpuRoute LastGpuRoute { get; private set; }
    public string? LastGpuBackend { get; private set; }
    public FracturingFog.Calculators.Gpu.OdeGpuRoute.Measurement? LastGpuMeasurement { get; private set; }
    public bool LiveFrame { get; set; }
    public LivePrecision LivePrecision { get; set; }
    /// <summary>Always false: the Fates view runs in double only (BlackHoleRingGpu).</summary>
    public bool LastFrameApproximate { get; private set; }
    public bool? GpuComputeAllowed { get; set; }

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    /// <inheritdoc/>
    public FracturingFog.Rendering.Lighting.PhysicalField? PhysicalFieldOf(PhysicalHeightField field)   // #2282
        => field == PhysicalHeightField.Time && ReliefPhysicalFields.Describe(FractalType.BlackHoleRingOrbits, FractalParameters, field) != null
            ? FracturingFog.Rendering.Lighting.PhysicalField.FromTime(SmoothBuffer, Width * Height, logTime: true) : null;
    /// <summary>Section: crossings per pixel. Fates: gate per pixel (see <see cref="BhRingSystem"/>), −1
    /// bound, <see cref="OutsideGate"/> outside the accessible region.</summary>
    public int[] CountBuffer { get; private set; } = Array.Empty<int>();
    public sbyte[] GateBuffer { get; private set; } = Array.Empty<sbyte>();
    public const sbyte OutsideGate = -2;

    public double CenterX { get; set; } = DefaultCenterX;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = DefaultZoom;
    public int MaxIterations { get; set; } = 256;
    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();
    public bool SupportsZoomPan => true;
    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>#2199 — cluster sub-rect tile: where this buffer sits in the frame.</summary>
    public FracturingFog.Rendering.SubRectFrame Frame { get; set; }
    /// <summary>#2199 — null when a sub-rect tile equals the same pixels of the whole frame.</summary>
    public string? SubRectRefusal => FractalParameters.BhRingView != BlackHoleRingView.Fates ? "the section view plots orbits seeded across the whole frame"
        : SolidBlocks.Active(FractalType.BlackHoleRingOrbits, FractalParameters, ColorMap) ? SolidBlocks.SubRectRefusal : null;
    public bool LowResPreview { get; set; }
    public double? LowResPreviewScaleOverride { get; set; }
    private BlackHoleRingCalculator? _preview;

    /// <summary>Default framing: r from about 1.5 to 30 M across, u^r about ±0.14 (scale 60).</summary>
    public const double DefaultCenterX = 16.0, DefaultZoom = 0.12;

    public const uint OutsideColor = 0xFF0A0A0A;
    public const uint InsideColor = 0xFF262626;
    /// <summary>The black hole itself (0 &lt; r below the capture radius) and, darker still, r ≤ 0 (no radius).</summary>
    public const uint HoleColor = 0xFF161616, NoRadiusColor = 0xFF000000;
    public const sbyte HoleGate = -3;

    // Background for a pixel with no launch: the hole, no radius at all, or outside the accessible region.
    private static (uint Colour, sbyte Gate) NoLaunch(double r)
        => r <= 0 ? (NoRadiusColor, OutsideGate) : r < BhRingSystem.CaptureR ? (HoleColor, HoleGate) : (OutsideColor, OutsideGate);

    /// <summary>The section points of the last Section frame (r, u^r), in seed order.</summary>
    public IReadOnlyList<(int Orbit, double R, double Ur)> LastCrossings { get; private set; } = Array.Empty<(int, double, double)>();

    /// <inheritdoc/>
    public TrustField? Trust { get; private set; }   // #2272
    private TrustField? _trust;

    public BlackHoleRingCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        SmoothBuffer = new float[width * height];
        CountBuffer = new int[width * height];
        GateBuffer = new sbyte[width * height];
    }

    /// <summary>(r, u^r) of pixel position (x, y) (pixel centres at +0.5).</summary>
    public static (double R, double Ur) PlaneAt(double x, double y, double width, double height,
                                                double centerX, double centerY, double zoom, double velocityScale)
    {
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(width, height, zoom);
        return (centerX + (x - width * 0.5) * pitch, -(centerY + (y - height * 0.5) * pitch) / velocityScale);
    }

    public void Calculate(CancellationToken ct = default)
    {
        if (LowResPreview && RenderPreview(ct)) return;
        CalculateFrame(ct);
        if (FractalParameters.BhRingView == BlackHoleRingView.Fates)
            BasinFieldPass.Apply(FractalParameters, GateBuffer, Width, Height, ColorBuffer, ct);   // #2285
    }

    private void CalculateFrame(CancellationToken ct)
    {
        var p = FractalParameters;
        var scene = BhRingScene.Build(p);
        int w = Width, h = Height;
        var (frameW, frameH, offX, offY) = Frame.Resolve(w, h);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom, vs = scene.VelocityScale;
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(frameW, frameH, zoom);   // #2199: the frame's

        // λ on the equator per column (launches are on z = 0; λ depends on r only).
        var lamCol = new double[w];
        Parallel.For(0, w, new ParallelOptions { CancellationToken = ct }, x =>
        {
            double r = cx + (x + offX + 0.5 - frameW * 0.5) * pitch;
            lamCol[x] = r > BhRingSystem.CaptureR ? scene.EquatorLambda(r) : double.NaN;
        });
        if (ct.IsCancellationRequested) return;

        LastSolidFilled = 0;
        if (p.BhRingView == BlackHoleRingView.Fates) { Fates(scene, lamCol, ct); return; }
        Trust = null;   // #2272: a section pixel is not a launch
        LastGpuRoute = FracturingFog.Render.GpuRoute.Cpu("Section view", "the Poincare section records every crossing on the CPU");
        LastGpuBackend = null; LastGpuMeasurement = null; LastFrameApproximate = false;
        Section(scene, lamCol, p.BhRingColour, ct);
    }

    /// <summary>#2235 / #1814 — trace only the marked pixels of a Fates view (the convergence check's
    /// sample, adaptive anti-aliasing). The section view plots whole orbits and takes no mask.</summary>
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    /// <summary>Fates: one launch per pixel, unless a pass reads the whole frame (as HenonHeilesCalculator).</summary>
    public bool MaskExact => FractalParameters.BhRingView == BlackHoleRingView.Fates
        && !SolidBlocks.Active(FractalType.BlackHoleRingOrbits, FractalParameters, ColorMap)
        && !TwoChannelFrame.NeedsWholeFrame(ColorMap) && !BasinFieldPass.Active(FractalParameters);

    private void Fates(BhRingScene scene, double[] lamCol, CancellationToken ct)
    {
        int w = Width, h = Height;
        var mask = PixelMask is { } m && m.Length >= w * h ? m : null;
        var (frameW, frameH, offX, offY) = Frame.Resolve(w, h);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom, vs = scene.VelocityScale;
        var paint = new OutcomePainter(ColorMap, MaxIterations, OutcomeColouring.From(FractalParameters),
                                       CategoryColours.From(FractalType.BlackHoleRingOrbits, FractalParameters), pixels: Width * Height);
        double shadeRef = Math.Log(1.0 + scene.FateTime);
        var trust = Trust = _trust = TrustField.Begin(_trust, w * h, scene.Settings.MaxSteps, scene.FateTime, scene.Settings.RelTol, "4-velocity norm", masked: mask != null);   // #2272
        var solid = SolidBlocks.For(FractalType.BlackHoleRingOrbits, FractalParameters, ColorMap, mask, GateBuffer, SmoothBuffer, ColorBuffer, trust: trust);   // #2049
        void Store(int idx, int gate, double time, int steps, ReadOnlySpan<double> fin, ChaosValues? chaos)
        {
            GateBuffer[idx] = (sbyte)gate;
            trust.Set(idx, gate, steps, time, fin, BhRingSystem.NormalisationDrift(scene.Field, scene.E, scene.L, fin));
            double v = Math.Log(1.0 + time);
            SmoothBuffer[idx] = (float)v;
            double t = Math.Clamp(v / shadeRef, 0.0, 1.0);
            ColorBuffer[idx] = paint.Paint(OutcomePainter.Sample(gate, BhRingSystem.GateCount, time, t, steps, fin, chaos),
                                           (int)(t * 64), 64, (float)t, (float)(1.0 - 0.6 * t), Math.Atan2(fin[0], fin[1]), idx: idx);   // from the axis
        }
        bool Launch(int idx, Span<double> s)
        {
            int x = idx % w;
            var (r, ur) = PlaneAt(x + offX + 0.5, idx / w + offY + 0.5, frameW, frameH, cx, cy, zoom, vs);
            return double.IsFinite(lamCol[x]) && scene.LaunchState(r, ur, s, lamCol[x]);
        }
        void Pixel(int idx, Span<double> s)
        {
            var (r, ur) = PlaneAt(idx % w + offX + 0.5, idx / w + offY + 0.5, frameW, frameH, cx, cy, zoom, vs);
            if (!Launch(idx, s))
            {
                var (col, g) = NoLaunch(r);
                GateBuffer[idx] = g; SmoothBuffer[idx] = 0f; ColorBuffer[idx] = col;
                trust.Skip(idx);
                return;
            }
            var sys = scene.System(scene.FateTime);
            var settings = scene.Settings;
            var chaos = paint.Chaos();   // #2149
            chaos?.Begin(scene.Tangent, s);
            chaos?.BeginPlane(scene, r, ur);   // #2234
            var o = ChaosIntegrator.Trace(ref sys, s, in settings, chaos);
            Store(idx, sys.Gate, sys.Time, o.Steps, s, chaos?.Values);
        }
        void CpuPixel(int idx) { Span<double> s = stackalloc double[BlackHoleRingGpu.StateSize]; Pixel(idx, s); }

        // #2163 — the GPU route; pixels outside the accessible region stay on the CPU.
        var gpu = FracturingFog.Calculators.Gpu.OdeGpuFrame.TryRun(this, FractalParameters.Lighting,
            FracturingFog.Calculators.Gpu.OdeGpuRoute.Shared, "FF_GPU_ODE",
            BlackHoleRingGpu.Job(scene, paint.NeedsChaos),
            w, h, mask, Launch,
            (idx, res, i) => { var (gate, time) = BlackHoleRingGpu.OutcomeOf(res, i); Store(idx, gate, time, res.Steps[i], res.Final.AsSpan(i * BlackHoleRingGpu.StateSize, BlackHoleRingGpu.StateSize), res.ChaosOf(i)); },
            CpuPixel, ct, solid, paint.Wants.CpuOnly);
        if (gpu.Cancelled) return;   // #2214: a cancelled frame keeps the last route
        LastGpuRoute = gpu.Route; LastGpuBackend = gpu.Backend; LastGpuMeasurement = gpu.Measurement;
        LastFrameApproximate = gpu.Approximate;
        if (gpu.OnGpu) { LastSolidFilled = solid?.Filled ?? 0; paint.Finish(ColorBuffer); }   // #2266
        if (gpu.OnGpu || ct.IsCancellationRequested) return;
        if (solid != null)
        {
            solid.Run(w, h, CpuPixel, ct);
            LastSolidFilled = solid.Filled;
            return;   // flat colours: nothing to equalise afterwards
        }

        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            Span<double> s = stackalloc double[BlackHoleRingGpu.StateSize];
            for (int x = 0; x < w; x++) if (mask == null || mask[y * w + x] != 0) Pixel(y * w + x, s);
        });
        if (!ct.IsCancellationRequested) paint.Finish(ColorBuffer);   // #2266
    }

    private void Section(BhRingScene scene, double[] lamCol, BlackHoleRingColour mode, CancellationToken ct)
    {
        int w = Width, h = Height;
        var (frameW, frameH, offX, offY) = Frame.Resolve(w, h);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom, vs = scene.VelocityScale;
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(w, h, zoom);

        // Background: the accessible region (some u^z ≥ 0 exists) vs outside.
        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            Span<double> s = stackalloc double[5];
            for (int x = 0; x < w; x++)
            {
                int idx = y * w + x;
                var (r, ur) = PlaneAt(x + offX + 0.5, y + offY + 0.5, frameW, frameH, cx, cy, zoom, vs);
                bool inside = double.IsFinite(lamCol[x]) && scene.LaunchState(r, ur, s, lamCol[x]);
                var (col, g) = inside ? (InsideColor, (sbyte)-1) : NoLaunch(r);
                ColorBuffer[idx] = col;
                GateBuffer[idx] = g;
                CountBuffer[idx] = 0;
                SmoothBuffer[idx] = 0f;
            }
        });
        if (ct.IsCancellationRequested) return;

        // Seeds: u^r = 0 on the section, evenly across the visible r range (the accessible ones).
        int n = scene.Orbits;
        double rLeft = cx - 0.5 * w * pitch, rRight = cx + 0.5 * w * pitch;
        var orbitPoints = new List<(double R, double Ur)>?[n];
        Parallel.For(0, n, new ParallelOptions { CancellationToken = ct }, i =>
        {
            double r = rLeft + (i + 0.5) * (rRight - rLeft) / n;
            if (!(r > BhRingSystem.CaptureR)) return;
            Span<double> s = stackalloc double[5];
            if (!scene.LaunchState(r, 0.0, s)) return;
            var pts = new List<(double R, double Ur)>();
            var sys = scene.System(scene.OrbitTime, pts);
            var settings = scene.Settings;
            ScatteringIntegrator.Trace(ref sys, s, in settings);
            orbitPoints[i] = pts;
        });
        if (ct.IsCancellationRequested) return;

        var all = new List<(int, double, double)>();
        int maxCount = 0;
        for (int i = 0; i < n; i++)
        {
            if (orbitPoints[i] is not { } pts) continue;
            foreach (var (r, ur) in pts)
            {
                all.Add((i, r, ur));
                int x = (int)Math.Floor((r - cx) / pitch + w * 0.5);
                int y = (int)Math.Floor(-ur * vs / pitch - cy / pitch + h * 0.5);
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                int idx = y * w + x;
                int c = ++CountBuffer[idx];
                if (c > maxCount) maxCount = c;
                if (mode == BlackHoleRingColour.ByOrbit)
                    ColorBuffer[idx] = unchecked((uint)BilliardColorHelper.GateColor(i % 7)) | 0xFF000000u;
            }
        }
        LastCrossings = all;
        if (mode == BlackHoleRingColour.Density && maxCount > 0)
        {
            ColorMap.MaxIterations = MaxIterations;
            double norm = Math.Log(1.0 + maxCount);
            for (int idx = 0; idx < w * h; idx++)
            {
                int c = CountBuffer[idx];
                if (c == 0) continue;
                double v = Math.Log(1.0 + c) / norm;
                SmoothBuffer[idx] = (float)v;
                ColorBuffer[idx] = BlackHoleShadowCalculator.PaletteColour(ColorMap, 0.15 * MaxIterations + v * 0.8 * MaxIterations);
            }
        }
        else
        {
            for (int idx = 0; idx < w * h; idx++) SmoothBuffer[idx] = CountBuffer[idx] > 0 ? 1f : 0f;
        }
    }

    // #1373 drag preview: a smaller sibling, upscaled.
    private bool RenderPreview(CancellationToken ct)
    {
        double sc = FracturingFog.Rendering.LowResPreview.EffectiveScale(true, LowResPreviewScaleOverride,
                                                                          FractalParameters.LowResPreviewScale);
        if (sc >= 1.0) return false;
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(Width, Height, sc);
        if (_preview == null || _preview.Width != dims.Width || _preview.Height != dims.Height)
            _preview = new BlackHoleRingCalculator(dims.Width, dims.Height);
        _preview.FractalParameters = FractalParameters;
        _preview.CenterX = CenterX; _preview.CenterY = CenterY; _preview.Zoom = Zoom;
        _preview.MaxIterations = MaxIterations; _preview.ColorMap = ColorMap; _preview.Quality = Quality;
        _preview.LiveFrame = LiveFrame; _preview.LivePrecision = LivePrecision; _preview.GpuComputeAllowed = GpuComputeAllowed;   // #2197
        _preview.Calculate(ct);
        Trust = _preview.Trust;   // #2272
        LastGpuRoute = _preview.LastGpuRoute; LastGpuBackend = _preview.LastGpuBackend;
        LastGpuMeasurement = _preview.LastGpuMeasurement; LastFrameApproximate = _preview.LastFrameApproximate;
        FracturingFog.Rendering.LowResPreview.UpscaleNearest(_preview.ColorBuffer, dims.Width, dims.Height, ColorBuffer, Width, Height);
        return true;
    }
}
