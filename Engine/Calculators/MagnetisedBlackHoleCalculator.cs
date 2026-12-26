// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// MagnetisedBlackHoleCalculator.cs (#1944, gravitational-scattering set §2.6)
//
// Charged test particles round a Schwarzschild black hole in Wald's asymptotically uniform
// magnetic field (Wald, Phys. Rev. D 10, 1680, 1974; physics in Scattering/MagnetisedBlackHole.cs),
// traced with the shared scattering integrator (#1923) until captured or escaped up / down the
// field. The exit basins of this system are prior art: Bautista & Vega (Class. Quantum Grav. 38,
// 155016, 2021) mapped capture / upstream / downstream basins for particles kicked vertically
// from circular orbits and found them Wada. The Kick view is their launch over their axes
// (orbit radius ρ0, energy ℰ); the Meridional view launches from every point of the (R, z) plane
// at fixed ℰ and ℓ. Kopáček, Karas, Kovář & Stuchlík (ApJ 722, 1240, 2010) studied the onset of
// chaos in the trapped motion of the same kind of system.
//
// View: the standard 2D pan / zoom (ViewCamera.PixelPitch), vertical axis up. Kick: x = ρ0,
// y = ℰ. Meridional: x = R (mirrored about the axis, |x| used), y = z. Units of r_g = 2M.
//
// Colouring: categorical. Gate 0 = captured, 1 = escaped upstream (+z), 2 = escaped downstream
// (−z), −1 = undecided at the time limit. A billiard theme (IBilliardColorMap) colours the gates
// directly; otherwise Okabe-Ito per gate, shaded by log proper time. SmoothBuffer = log(1 + σ).
// Adaptive AA: every pixel is computed from its own coordinate, so the mask is exact.
//
// #2163 — GPU: the particles run on the GPU ODE template (Scattering/MagnetisedBhGpu.cs, fp64 through the
// software double library) via the shared OdeGpuFrame, as the #2049 families do; FF_GPU_ODE forces GPU /
// CPU, the live view follows GPU compute (Ctrl+G) and live frames may run in fp32 then settle (#2197).

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class MagnetisedBlackHoleCalculator : IFractalCalculator, IPhysicalFieldSource, ITrustSource, FracturingFog.Rendering.ISubRectRender, IHeightFieldSource,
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
    public bool LastFrameApproximate { get; private set; }
    public bool? GpuComputeAllowed { get; set; }

    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    /// <summary>Always true: no pass reads neighbouring pixels.</summary>
    public bool MaskExact => !SolidBlocks.Active(FractalType.MagnetisedBlackHole, FractalParameters, ColorMap)   // #2049
        && !TwoChannelFrame.NeedsWholeFrame(ColorMap) && !BasinFieldPass.Active(FractalParameters);   // #2266, #2285

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    /// <inheritdoc/>
    public FracturingFog.Rendering.Lighting.PhysicalField? PhysicalFieldOf(PhysicalHeightField field)   // #2282
    {
        int width = Width, n = width * Height;
        if (ReliefPhysicalFields.Describe(FractalType.MagnetisedBlackHole, FractalParameters, field) == null) return null;
        if (field == PhysicalHeightField.Time) return FracturingFog.Rendering.Lighting.PhysicalField.FromTime(SmoothBuffer, n, logTime: true);
        var scene = MagnetisedBhScene.Build(FractalParameters);
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, Height);
        double cx = CenterX, cy = CenterY, zoom = Zoom, l = scene.AngularMomentum, b = scene.Field;
        return new FracturingFog.Rendering.Lighting.PhysicalField
        {
            Values = FracturingFog.Rendering.Lighting.PhysicalField.Fill(n, idx =>
            {
                var (a, c) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
                double r = Math.Max(1e-9, Math.Abs(a)), rho = Math.Sqrt(r * r + c * c);
                return rho > 1.0 ? MagnetisedBhSystem.EffectivePotential(l, b, rho, Math.Atan2(r, c)) : double.NaN;   // inside the horizon: ground
            }),
            // U is 0 at the horizon and 1 far away without a field; a launch reaches U up to the energy squared.
            Min = 0.0, Max = Math.Max(2.0, 1.5 * scene.Energy * scene.Energy), Reference = 0.0, Unit = 0.5,
        };
    }

    /// <summary>Per-pixel gate (see file header), or <see cref="InvalidGate"/> where no launch exists.</summary>
    public sbyte[] GateBuffer { get; private set; } = Array.Empty<sbyte>();
    public const sbyte InvalidGate = -2;
    /// <summary>Inside the hole (the capture radius): Kick ρ0 &lt; 1.01, Meridional ρ &lt; 1.01.</summary>
    public const sbyte HoleGate = -3;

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
    public string? SubRectRefusal => SolidBlocks.Active(FractalType.MagnetisedBlackHole, FractalParameters, ColorMap) ? SolidBlocks.SubRectRefusal : null;
    public bool LowResPreview { get; set; }
    public double? LowResPreviewScaleOverride { get; set; }
    private MagnetisedBlackHoleCalculator? _preview;

    /// <summary>Default framing (Kick view): ρ0 from about 0.7 to 5.7, ℰ from about 0.1 to 2.9.</summary>
    public const double DefaultCenterX = 3.2, DefaultCenterY = -1.5, DefaultZoom = 0.7;

    /// <summary>No launch here (no circular orbit, ℰ below the potential, inside the capture radius).</summary>
    public const uint InvalidColor = 0xFF3A3A3A;
    /// <summary>The hole itself (inside the capture radius), darker than <see cref="InvalidColor"/>.</summary>
    public const uint HoleColor = 0xFF161616;

    public const int ShadeCap = 64;

    /// <inheritdoc/>
    public TrustField? Trust { get; private set; }   // #2272
    private TrustField? _trust;

    public MagnetisedBlackHoleCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        SmoothBuffer = new float[width * height];
        GateBuffer = new sbyte[width * height];
    }

    /// <summary>View point of pixel position (x, y) (pixel centres at +0.5), vertical axis up.</summary>
    public static (double A, double C) PlaneAt(double x, double y, double width, double height,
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
        var scene = MagnetisedBhScene.Build(FractalParameters);
        var paint = new OutcomePainter(ColorMap, MaxIterations, OutcomeColouring.From(FractalParameters),
                                       CategoryColours.From(FractalType.MagnetisedBlackHole, FractalParameters), pixels: Width * Height);
        const int stateCount = 4;   // rho, theta and their momenta (the kernel's last two are constants)
        double shadeRef = Math.Log(1.0 + scene.TimeCap);

        int width = Width, height = Height;
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, height);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom;
        var mask = PixelMask is { } m && m.Length >= width * height ? m : null;
        var trust = Trust = _trust = TrustField.Begin(_trust, width * height, scene.Settings.MaxSteps, scene.TimeCap, scene.Settings.RelTol, "Hamiltonian", masked: mask != null);   // #2272
        var solid = SolidBlocks.For(FractalType.MagnetisedBlackHole, FractalParameters, ColorMap, mask, GateBuffer, SmoothBuffer, ColorBuffer, trust: trust);   // #2049
        LastSolidFilled = 0;

        void Store(int idx, in MagnetisedBhOutcome o, ReadOnlySpan<double> fin, ChaosValues? chaos)
        {
            if (!o.Valid)
            {
                GateBuffer[idx] = o.InsideHole ? HoleGate : InvalidGate;
                SmoothBuffer[idx] = 0f;
                ColorBuffer[idx] = o.InsideHole ? HoleColor : InvalidColor;
                trust.Skip(idx);
                return;
            }
            GateBuffer[idx] = (sbyte)o.Gate;
            var (pa, pc) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
            trust.Set(idx, o.Gate, o.Steps, o.Time, fin, scene.HamiltonianDrift(pa, pc, fin));
            double v = Math.Log(1.0 + o.Time);
            SmoothBuffer[idx] = (float)v;
            double t = Math.Clamp(v / Math.Max(1e-9, shadeRef), 0.0, 1.0);
            ColorBuffer[idx] = paint.Paint(OutcomePainter.Sample(o.Gate, MagnetisedBhSystem.GateCount, o.Time, t, o.Steps, fin, chaos),
                                           (int)Math.Round(t * ShadeCap), ShadeCap, (float)t, (float)(1.0 - 0.75 * t), fin[1], idx: idx);   // theta
        }
        void Pixel(int idx, Span<double> s)
        {
            var (a, c) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
            var chaos = paint.Chaos();   // #2149
            var o = scene.Trace(a, c, s, chaos);
            Store(idx, o, s[..stateCount], chaos?.Values);
        }
        void CpuPixel(int idx) { Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize]; Pixel(idx, s); }

        // #2163 — the GPU route; pixels with no launch (the hole, no orbit, ℰ below the potential) stay on the CPU.
        var gpu = FracturingFog.Calculators.Gpu.OdeGpuFrame.TryRun(this, FractalParameters.Lighting,
            FracturingFog.Calculators.Gpu.OdeGpuRoute.Shared, "FF_GPU_ODE",
            MagnetisedBhGpu.Job(scene, FractalParameters.MagBhGpuPrecision == BlackHoleGpuPrecision.Single, paint.NeedsChaos),
            width, height, mask,
            (idx, st) =>
            {
                var (a, c) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
                return MagnetisedBhGpu.Launch(scene, a, c, st);
            },
            (idx, res, i) => Store(idx, MagnetisedBhGpu.OutcomeOf(res, i), res.Final.AsSpan(i * MagnetisedBhGpu.StateSize, stateCount), res.ChaosOf(i)),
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
            Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize];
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
            _preview = new MagnetisedBlackHoleCalculator(dims.Width, dims.Height);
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
