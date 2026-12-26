// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MixmasterCalculator.cs (#1946, gravitational-scattering set §2.6)
//
// Outcome basins of the vacuum Bianchi IX ("Mixmaster") cosmology, Cornish & Levin's picture of its
// chaos (Phys. Rev. Lett. 78, 998, 1997; Phys. Rev. D 55, 7489, 1997): each pixel is an initial
// condition, traced with the shared scattering integrator (#1923, physics in Scattering/Mixmaster.cs)
// until it settles in a Kasner epoch with u above u_exit, and coloured by which axis is collapsing
// most quickly then. KasnerUV view: their Fig. 16 launch over (u, v); Anisotropy view: their Fig. 19
// launch over (β+, β−). Motter & Letelier (Phys. Lett. A 285, 127, 2001) criticised the method and
// confirmed the conclusion; the help says so.
//
// View: the standard 2D pan / zoom (ViewCamera.PixelPitch), vertical axis up.
// Colouring: categorical (0 a, 1 b, 2 c collapsing) through IBilliardColorMap or Okabe-Ito per axis,
// shaded by log τ to exit. SmoothBuffer = log(1 + τ). Adaptive AA: each pixel is computed from its own
// coordinate, so the mask is exact.
//
// #2163 — GPU: the universes run on the GPU ODE template (Scattering/MixmasterGpu.cs, fp64 through the
// software double library, with the template's segment restarts for the constraint projection) via the
// shared OdeGpuFrame, as the #2049 families do; FF_GPU_ODE forces GPU / CPU and the live view follows GPU
// compute (Ctrl+G, #2197). Double only: the velocities leave the float range, so live frames stay fp64
// and a GPU without doubles leaves the frame on the CPU.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class MixmasterCalculator : IFractalCalculator, IPhysicalFieldSource, ITrustSource, FracturingFog.Rendering.ISubRectRender, IHeightFieldSource,
    FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator,
    FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.ILiveFrameCalculator, ISolidBlockSource
{
    /// <summary>#2049 — pixels the last frame filled from a traced ring (solid blocks), 0 when it traced all.</summary>
    public long LastSolidFilled { get; private set; }
    // #2163 — the GPU route (shared ODE frame) and the live-frame contract (#2197), as SpinningBinaryCalculator.
    public FracturingFog.Render.GpuRoute LastGpuRoute { get; private set; }
    public string? LastGpuBackend { get; private set; }
    public FracturingFog.Calculators.Gpu.OdeGpuRoute.Measurement? LastGpuMeasurement { get; private set; }
    public bool LiveFrame { get; set; }
    public LivePrecision LivePrecision { get; set; }
    /// <summary>Always false: the family runs in double only (MixmasterGpu).</summary>
    public bool LastFrameApproximate { get; private set; }
    public bool? GpuComputeAllowed { get; set; }

    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    /// <summary>Always true: no pass reads neighbouring pixels.</summary>
    public bool MaskExact => !SolidBlocks.Active(FractalType.MixmasterBasins, FractalParameters, ColorMap)   // #2049
        && !TwoChannelFrame.NeedsWholeFrame(ColorMap) && !BasinFieldPass.Active(FractalParameters);   // #2266, #2285

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    /// <inheritdoc/>
    public FracturingFog.Rendering.Lighting.PhysicalField? PhysicalFieldOf(PhysicalHeightField field)   // #2282
        => field == PhysicalHeightField.Time && ReliefPhysicalFields.Describe(FractalType.MixmasterBasins, FractalParameters, field) != null
            ? FracturingFog.Rendering.Lighting.PhysicalField.FromTime(SmoothBuffer, Width * Height, logTime: true) : null;
    /// <summary>Per-pixel collapsing axis (0 a, 1 b, 2 c), −1 none by the limit, <see cref="InvalidGate"/>.</summary>
    public sbyte[] GateBuffer { get; private set; } = Array.Empty<sbyte>();
    public const sbyte InvalidGate = -2;

    public double CenterX { get; set; } = DefaultCenterX;
    public double CenterY { get; set; } = DefaultCenterY;
    public double Zoom { get; set; } = DefaultZoom;
    public int MaxIterations { get; set; } = 256;
    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();
    public bool SupportsZoomPan => true;
    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>#2199 — cluster sub-rect tile: where this buffer sits in the frame.</summary>
    public FracturingFog.Rendering.SubRectFrame Frame { get; set; }
    /// <summary>#2199 — null when a sub-rect tile equals the same pixels of the whole frame.</summary>
    public string? SubRectRefusal => SolidBlocks.Active(FractalType.MixmasterBasins, FractalParameters, ColorMap) ? SolidBlocks.SubRectRefusal : null;
    public bool LowResPreview { get; set; }
    public double? LowResPreviewScaleOverride { get; set; }
    private MixmasterCalculator? _preview;

    /// <summary>Default framing (KasnerUV): u from 1 to 2 across a landscape frame, v about 0.2-0.8.</summary>
    public const double DefaultCenterX = 1.5, DefaultCenterY = -0.5, DefaultZoom = 3.5;

    /// <summary>No launch here (u &lt; 1 or v ≤ 0 in the KasnerUV view).</summary>
    public const uint InvalidColor = 0xFF3A3A3A;
    public const int ShadeCap = 64;

    /// <inheritdoc/>
    public TrustField? Trust { get; private set; }   // #2272
    private TrustField? _trust;

    public MixmasterCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        SmoothBuffer = new float[width * height];
        GateBuffer = new sbyte[width * height];
    }

    /// <summary>View point of pixel position (x, y) (pixel centres at +0.5), vertical axis up.</summary>
    public static (double X, double Y) PlaneAt(double x, double y, double width, double height,
                                               double centerX, double centerY, double zoom)
    {
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(width, height, zoom);
        return (centerX + (x - width * 0.5) * pitch, -(centerY + (y - height * 0.5) * pitch));
    }

    /// <summary>#2262 — the final angle: the direction of (β+, β−), with β+ = ⅓ ln(bc/a²) and
    /// β− = ln(b/c)/√3 as in the Anisotropy view (Cornish &amp; Levin, PRD eqs. 70-72; see MixmasterScene).</summary>
    public static double AnisotropyAngle(ReadOnlySpan<double> s)
        => Math.Atan2((s[1] - s[2]) / Math.Sqrt(3.0), (s[1] + s[2] - 2.0 * s[0]) / 3.0);

    public void Calculate(CancellationToken ct = default)
    {
        if (LowResPreview && RenderPreview(ct)) return;
        CalculateFrame(ct);
        BasinFieldPass.Apply(FractalParameters, GateBuffer, Width, Height, ColorBuffer, ct);   // #2285
    }

    private void CalculateFrame(CancellationToken ct)
    {
        var scene = MixmasterScene.Build(FractalParameters);
        var paint = new OutcomePainter(ColorMap, MaxIterations, OutcomeColouring.From(FractalParameters),
                                       CategoryColours.From(FractalType.MixmasterBasins, FractalParameters), pixels: Width * Height);
        double shadeRef = Math.Log(1.0 + scene.TimeCap);

        int width = Width, height = Height;
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, height);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom;
        var mask = PixelMask is { } m && m.Length >= width * height ? m : null;
        var trust = Trust = _trust = TrustField.Begin(_trust, width * height, scene.Settings.MaxSteps, scene.TimeCap, scene.Settings.RelTol, null, masked: mask != null);   // #2272
        var solid = SolidBlocks.For(FractalType.MixmasterBasins, FractalParameters, ColorMap, mask, GateBuffer, SmoothBuffer, ColorBuffer, trust: trust);   // #2049
        LastSolidFilled = 0;

        void Store(int idx, in MixmasterOutcome o, ReadOnlySpan<double> fin, ChaosValues? chaos)
        {
            if (!o.Valid)
            {
                GateBuffer[idx] = InvalidGate;
                SmoothBuffer[idx] = 0f;
                ColorBuffer[idx] = InvalidColor;
                trust.Skip(idx);
                return;
            }
            GateBuffer[idx] = (sbyte)o.Gate;
            trust.Set(idx, o.Gate, o.Steps, o.Time, fin);
            double v = Math.Log(1.0 + o.Time);
            SmoothBuffer[idx] = (float)v;
            double t = Math.Clamp(v / Math.Max(1e-9, shadeRef), 0.0, 1.0);
            ColorBuffer[idx] = paint.Paint(OutcomePainter.Sample(o.Gate, MixmasterSystem.GateCount, o.Time, t, o.Steps, fin, chaos),
                                           (int)Math.Round(t * ShadeCap), ShadeCap, (float)t, (float)(1.0 - 0.6 * t), AnisotropyAngle(fin), idx: idx);
        }
        void Pixel(int idx, Span<double> s)
        {
            var (px, py) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
            var chaos = paint.Chaos();   // #2149
            var o = scene.Trace(px, py, s, chaos);
            Store(idx, o, s, chaos?.Values);
        }
        void CpuPixel(int idx) { Span<double> s = stackalloc double[MixmasterGpu.StateSize]; Pixel(idx, s); }

        // #2163 — the GPU route (double only); pixels with no launch stay on the CPU.
        var gpu = FracturingFog.Calculators.Gpu.OdeGpuFrame.TryRun(this, FractalParameters.Lighting,
            FracturingFog.Calculators.Gpu.OdeGpuRoute.Shared, "FF_GPU_ODE", MixmasterGpu.Job(scene, paint.NeedsChaos),
            width, height, mask,
            (idx, st) =>
            {
                var (px, py) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
                return scene.LaunchState(px, py, st);
            },
            (idx, res, i) => Store(idx, MixmasterGpu.OutcomeOf(res, i), res.Final.AsSpan(i * MixmasterGpu.StateSize, MixmasterGpu.StateSize), res.ChaosOf(i)),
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
            Span<double> s = stackalloc double[MixmasterGpu.StateSize];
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
            _preview = new MixmasterCalculator(dims.Width, dims.Height);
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
