// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SpinningBinaryCalculator.cs (#1945, gravitational-scattering set §2.6)
//
// Spinning compact binaries under post-Newtonian equations of motion (Scattering/SpinningBinary.cs:
// Kidder, Phys. Rev. D 52, 821, 1995, the equations Levin used in Phys. Rev. Lett. 84, 3515, 2000).
// Each pixel is a pair of initial spin polar angles (θ1 across, θ2 up, radians from the initial
// orbital angular momentum); the binary starts at separation r0 with speed v0 and is integrated with
// the shared scattering integrator (#1923) until it merges, separates or completes the orbit cap.
//
// Honesty about the dispute: Levin reported chaos and fractal basin boundaries; comments by Hughes
// and by Cornish (PRL 85, 2000), Schnittman & Rasio (PRL 87, 2001) and Hartl & Buonanno (PRD 71,
// 2005) dispute how far that holds, especially with radiation reaction or realistic spins. FF renders
// the outcome map at the chosen resolution and calls the structure "fractal-looking at finite
// resolution"; radiation reaction is a switch so both cases can be compared.
//
// Colouring: categorical (see SpinningBinaryScene gates) through IBilliardColorMap or Okabe-Ito per
// gate, shaded by orbits completed. SmoothBuffer = orbits. Adaptive AA: each pixel is computed from
// its own coordinate, so the mask is exact.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class SpinningBinaryCalculator : IFractalCalculator, IPhysicalFieldSource, ITrustSource, FracturingFog.Rendering.ISubRectRender, IHeightFieldSource,
    FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator,
    FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.ILiveFrameCalculator, ISolidBlockSource
{
    /// <summary>#2049 — pixels the last frame filled from a traced ring (solid blocks), 0 when it traced all.</summary>
    public long LastSolidFilled { get; private set; }
    // #2049 part 2 — GPU: the binaries run on the GPU ODE template (Scattering/SpinningBinaryGpu.cs)
    // through the shared OdeGpuFrame; FF_GPU_ODE forces GPU / CPU. #2197 — in the live view the route
    // follows GPU compute (Ctrl+G; elsewhere the GPU render switch, OdeGpuRoute.Gate), and live frames
    // may run in fp32 then settle.
    public FracturingFog.Render.GpuRoute LastGpuRoute { get; private set; }
    public string? LastGpuBackend { get; private set; }
    public FracturingFog.Calculators.Gpu.OdeGpuRoute.Measurement? LastGpuMeasurement { get; private set; }
    /// <summary>#2197 — the render host marks live frames (ILiveFrameCalculator); false = final.</summary>
    public bool LiveFrame { get; set; }
    /// <summary>#2197 — how a live frame may trade double for fp32 on the GPU.</summary>
    public LivePrecision LivePrecision { get; set; }
    /// <summary>#2197 — the last frame ran in fp32 where the family's precision is double.</summary>
    public bool LastFrameApproximate { get; private set; }
    /// <summary>#2197 — the live host's GPU compute switch (Ctrl+G); null outside the host (the
    /// region's Lighting &amp; FX "GPU render" switch decides, as before).</summary>
    public bool? GpuComputeAllowed { get; set; }

    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    /// <summary>Always true: no pass reads neighbouring pixels.</summary>
    public bool MaskExact => !SolidBlocks.Active(FractalType.SpinningBinaryBasins, FractalParameters, ColorMap)   // #2049
        && !TwoChannelFrame.NeedsWholeFrame(ColorMap) && !BasinFieldPass.Active(FractalParameters);   // #2266, #2285

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    /// <inheritdoc/>
    public FracturingFog.Rendering.Lighting.PhysicalField? PhysicalFieldOf(PhysicalHeightField field)   // #2282
        => field == PhysicalHeightField.Time && ReliefPhysicalFields.Describe(FractalType.SpinningBinaryBasins, FractalParameters, field) != null
            ? FracturingFog.Rendering.Lighting.PhysicalField.FromTime(SmoothBuffer, Width * Height, logTime: false) : null;
    /// <summary>Per-pixel gate (see <see cref="SpinningBinaryScene.GateCount"/>), −1 none.</summary>
    public sbyte[] GateBuffer { get; private set; } = Array.Empty<sbyte>();

    public double CenterX { get; set; } = 0.0;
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
    public string? SubRectRefusal => SolidBlocks.Active(FractalType.SpinningBinaryBasins, FractalParameters, ColorMap) ? SolidBlocks.SubRectRefusal : null;
    public bool LowResPreview { get; set; }
    public double? LowResPreviewScaleOverride { get; set; }
    private SpinningBinaryCalculator? _preview;

    /// <summary>θ1 from −π to π across a landscape frame.</summary>
    public const double DefaultZoom = 0.557;
    public const int ShadeCap = 64;

    /// <inheritdoc/>
    public TrustField? Trust { get; private set; }   // #2272
    private TrustField? _trust;

    public SpinningBinaryCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        SmoothBuffer = new float[width * height];
        GateBuffer = new sbyte[width * height];
    }

    /// <summary>(θ1, θ2) in radians of pixel position (x, y) (pixel centres at +0.5), θ2 up.</summary>
    public static (double Theta1, double Theta2) PlaneAt(double x, double y, double width, double height,
                                                         double centerX, double centerY, double zoom)
    {
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(width, height, zoom);
        return (centerX + (x - width * 0.5) * pitch, -(centerY + (y - height * 0.5) * pitch));
    }

    public void Calculate(CancellationToken ct = default)
    {
        if (LowResPreview && RenderPreview(ct)) return;
        CalculateFrame(ct);
        BasinFieldPass.Apply(FractalParameters, GateBuffer, Width, Height, ColorBuffer, ct);   // #2285
    }

    private void CalculateFrame(CancellationToken ct)
    {
        var scene = SpinningBinaryScene.Build(FractalParameters);
        var paint = new OutcomePainter(ColorMap, MaxIterations, OutcomeColouring.From(FractalParameters),
                                       CategoryColours.From(FractalType.SpinningBinaryBasins, FractalParameters), pixels: Width * Height);
        double maxOrbits = scene.MaxOrbits;

        int width = Width, height = Height;
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, height);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom;
        var mask = PixelMask is { } m && m.Length >= width * height ? m : null;
        var trust = Trust = _trust = TrustField.Begin(_trust, width * height, scene.Settings.MaxSteps, double.NaN, scene.Settings.RelTol, null, masked: mask != null);   // #2272
        var solid = SolidBlocks.For(FractalType.SpinningBinaryBasins, FractalParameters, ColorMap, mask, GateBuffer, SmoothBuffer, ColorBuffer, trust: trust);   // #2049
        LastSolidFilled = 0;

        void Store(int idx, in SpinningBinaryOutcome o, ReadOnlySpan<double> fin, ChaosValues? chaos)
        {
            GateBuffer[idx] = (sbyte)o.Gate;
            trust.Set(idx, o.Gate, o.Steps, o.Time, fin);
            SmoothBuffer[idx] = (float)o.Orbits;
            double t = Math.Clamp(o.Orbits / Math.Max(1.0, maxOrbits), 0.0, 1.0);
            ColorBuffer[idx] = paint.Paint(OutcomePainter.Sample(o.Gate, SpinningBinaryScene.GateCount, o.Time, t, o.Steps, fin, chaos),
                                           (int)Math.Round(t * ShadeCap), ShadeCap, (float)t, (float)(1.0 - 0.6 * t),
                                           fin[SpinningBinarySystem.StateSize - 1], idx: idx);   // the orbital phase
        }
        void Pixel(int idx, Span<double> s)
        {
            var (t1, t2) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
            var chaos = paint.Chaos();   // #2149
            var o = scene.Trace(t1, t2, s, chaos);
            Store(idx, o, s, chaos?.Values);
        }
        void CpuPixel(int idx) { Span<double> s = stackalloc double[SpinningBinarySystem.StateSize]; Pixel(idx, s); }

        // #2049 part 2 — the GPU route (shared ODE frame).
        var gpu = FracturingFog.Calculators.Gpu.OdeGpuFrame.TryRun(this, FractalParameters.Lighting,
            FracturingFog.Calculators.Gpu.OdeGpuRoute.Shared, "FF_GPU_ODE",
            SpinningBinaryGpu.Job(scene, FractalParameters.SpinBinGpuPrecision == BlackHoleGpuPrecision.Single, paint.NeedsChaos),
            width, height, mask,
            (idx, st) =>
            {
                var (t1, t2) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
                scene.LaunchState(t1, t2, st);
                return true;
            },
            (idx, res, i) => Store(idx, SpinningBinaryGpu.OutcomeOf(scene, res, i), res.Final.AsSpan(i * SpinningBinarySystem.StateSize, SpinningBinarySystem.StateSize), res.ChaosOf(i)),
            CpuPixel, ct, solid, paint.Wants.CpuOnly);
        if (gpu.Cancelled) return;   // #2214: a cancelled frame keeps the last route
        LastGpuRoute = gpu.Route; LastGpuBackend = gpu.Backend; LastGpuMeasurement = gpu.Measurement;
        LastFrameApproximate = gpu.Approximate;
        if (gpu.OnGpu) { LastSolidFilled = solid?.Filled ?? 0; paint.Finish(ColorBuffer); }   // #2266
        if (gpu.OnGpu || ct.IsCancellationRequested) return;
        if (solid != null)
        {
            solid.Run(width, height, CpuPixel, ct);
            LastSolidFilled = solid.Filled;
            return;   // flat colours: nothing to equalise afterwards
        }

        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            Span<double> s = stackalloc double[SpinningBinarySystem.StateSize];
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int idx = row + x;
                if (mask != null && mask[idx] == 0) continue;
                if (ct.IsCancellationRequested) return;
                Pixel(idx, s);
            }
        });
        if (!ct.IsCancellationRequested) paint.Finish(ColorBuffer);   // #2266
    }

    // #1373 drag preview: a smaller sibling, upscaled.
    private bool RenderPreview(CancellationToken ct)
    {
        double sc = FracturingFog.Rendering.LowResPreview.EffectiveScale(true, LowResPreviewScaleOverride,
                                                                          FractalParameters.LowResPreviewScale);
        if (sc >= 1.0) return false;
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(Width, Height, sc);
        if (_preview == null || _preview.Width != dims.Width || _preview.Height != dims.Height)
            _preview = new SpinningBinaryCalculator(dims.Width, dims.Height);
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
