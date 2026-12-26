// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// HenonHeilesCalculator.cs (#1942, gravitational-scattering set §2.6)
//
// Exit basins of the Hénon-Heiles potential (Hénon & Heiles 1964): each pixel is a launch
// condition at fixed energy E, traced with the shared scattering integrator
// (Scattering/HenonHeiles.cs on ScatteringIntegrator, #1923) until the particle leaves
// through one of the three channels. Above the escape energy 1/6 the basins are fractal
// and Wada, every boundary point touching all three basins (Aguirre, Vallejo & Sanjuán,
// Phys. Rev. E 64, 066208, 2001). The smooth-potential sibling of the Wada mirror
// spheres (#1439) and the chaotic billiards (#626).
//
// View: the standard 2D pan / zoom (the camera's pitch, ViewCamera.PixelPitch), y up.
// Plane: the pixel is the start position; Section: the pixel is (y, py) on x = 0.
//
// Colouring: categorical, like the chaotic billiard. Gate k = left through channel k
// (0 up, 1 lower left, 2 lower right), -1 = undecided at the time limit. A billiard theme
// (IBilliardColorMap) colours gates directly (turning points as its bounce count, escape
// time as its path length); otherwise each exit gets its Okabe-Ito colour, shaded by
// escape time. The other channels go through the active palette. SmoothBuffer carries
// log(1 + escape time), so relief and every escape-time palette work.
//
// Anti-aliasing: every pixel is traced from its own coordinate alone, so the adaptive AA
// mask (PixelMask) is exact, except with solid blocks (a tile's fill depends on its ring).
//
// #2049 — GPU: the trajectories run on the GPU ODE template (Scattering/HenonHeilesGpu.cs;
// D3D11 or Vulkan, OdeTraceBackends), double precision by default, and the colour pass below reads
// the outcomes, so the frame is coloured by the same code. Auto (FF_GPU_HENON_HEILES unset)
// measures once per kernel and keeps the faster path (OdeGpuRoute). #2197 — in the live view the
// route follows GPU compute (Ctrl+G; elsewhere the Lighting & FX GPU render switch, OdeGpuRoute.Gate),
// and live frames may run in fp32 then settle (OdeGpuFrame).
// #2049 — solid blocks (opt-in): with flat exit colours (no escape-time
// shading, no billiard or outcome theme) a pixel's colour is a function of its exit alone, so the
// shared SolidBlocks fill uniform 16 x 16 tiles from their traced ring, on the CPU and on the GPU.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class HenonHeilesCalculator : IFractalCalculator, IPhysicalFieldSource, ITrustSource, FracturingFog.Rendering.ISubRectRender, IHeightFieldSource,
    FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator,
    FracturingFog.Render.IGpuRouteSource, FracturingFog.Rendering.ILiveFrameCalculator, ISolidBlockSource
{
    /// <summary>Adaptive anti-aliasing: with a mask (Width x Height bytes) only the marked
    /// pixels are traced; the others keep their buffer contents.</summary>
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    /// <summary>True unless solid blocks fill tiles from their ring (#2049).</summary>
    public bool MaskExact => !SolidBlocksActive(FractalParameters, ColorMap) && !TwoChannelFrame.NeedsWholeFrame(ColorMap) && !BasinFieldPass.Active(FractalParameters);   // #2266, #2285

    /// <summary>#2049 — where the last frame ran.</summary>
    public FracturingFog.Render.GpuRoute LastGpuRoute { get; private set; }
    /// <summary>#2049 — the GPU backend of the last frame ("D3D11 (device)"), or null for the CPU.</summary>
    public string? LastGpuBackend { get; private set; }
    /// <summary>#2049 — the Auto measurement behind the last frame's path, or null.</summary>
    public FracturingFog.Calculators.Gpu.OdeGpuRoute.Measurement? LastGpuMeasurement { get; private set; }
    /// <summary>#2049 — pixels the last frame filled from solid blocks instead of tracing.</summary>
    public long LastSolidFilled { get; private set; }
    /// <summary>#2197 — the render host marks live frames (ILiveFrameCalculator); false = final.</summary>
    public bool LiveFrame { get; set; }
    /// <summary>#2197 — how a live frame may trade double for fp32 on the GPU.</summary>
    public LivePrecision LivePrecision { get; set; }
    /// <summary>#2197 — the last frame ran in fp32 where the family's precision is double.</summary>
    public bool LastFrameApproximate { get; private set; }
    /// <summary>#2197 — the live host's GPU compute switch (Ctrl+G); null outside the host (the
    /// region's Lighting &amp; FX "GPU render" switch decides, as before).</summary>
    public bool? GpuComputeAllowed { get; set; }

    /// <summary>#2049 — GPU vs CPU when GPU compute is on (FF_GPU_HENON_HEILES); a set value
    /// overrides for the calling thread only (tests).</summary>
    public static FracturingFog.Calculators.Gpu.OdeGpuRoute.Mode GpuSelection
    {
        get => t_gpuSelection ?? s_gpuEnv ?? FracturingFog.Calculators.Gpu.OdeGpuRoute.Shared;
        set => t_gpuSelection = value;
    }
    // FF_GPU_HENON_HEILES when set, else the shared FF_GPU_ODE (#2049 part 2).
    private static readonly FracturingFog.Calculators.Gpu.OdeGpuRoute.Mode? s_gpuEnv =
        Environment.GetEnvironmentVariable("FF_GPU_HENON_HEILES") is { Length: > 0 } hv ? FracturingFog.Calculators.Gpu.OdeGpuRoute.Parse(hv) : null;
    [ThreadStatic] private static FracturingFog.Calculators.Gpu.OdeGpuRoute.Mode? t_gpuSelection;

    /// <summary>#2049 — solid blocks run: opted in and a pixel's colour is its exit's alone.</summary>
    public static bool SolidBlocksActive(FractalParameters p, IColorMap? map)
        => SolidBlocks.Active(FractalType.HenonHeilesBasins, p, map);

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    /// <inheritdoc/>
    public FracturingFog.Rendering.Lighting.PhysicalField? PhysicalFieldOf(PhysicalHeightField field)   // #2282
    {
        int width = Width, n = width * Height;
        if (field == PhysicalHeightField.Time) return FracturingFog.Rendering.Lighting.PhysicalField.FromTime(SmoothBuffer, n, logTime: true);
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, Height);
        double cx = CenterX, cy = CenterY, zoom = Zoom, energy = FractalParameters.HenonHeilesEnergy;
        bool section = FractalParameters.HenonHeilesView == HenonHeilesView.Section;
        const double pass = 1.0 / 6.0;   // the three saddles; the well's bottom is 0, the walls and channels have no end
        return new FracturingFog.Rendering.Lighting.PhysicalField
        {
            Values = FracturingFog.Rendering.Lighting.PhysicalField.Fill(n, idx =>
            {
                var (a, b) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
                return section ? HenonHeilesSystem.Potential(0.0, a) + 0.5 * b * b : HenonHeilesSystem.Potential(a, b);
            }),
            Min = -pass, Max = Math.Max(2.0 * pass, double.IsFinite(energy) ? 1.5 * energy : 0.0), Reference = 0.0, Unit = 0.5 * pass,
        };
    }

    /// <summary>Per-pixel exit: channel 0..2, -1 undecided, <see cref="ForbiddenGate"/> where
    /// the point is not an allowed launch.</summary>
    public sbyte[] ExitBuffer { get; private set; } = Array.Empty<sbyte>();
    public const sbyte ForbiddenGate = -2;

    public double CenterX { get; set; } = 0.0;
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
    public string? SubRectRefusal => SolidBlocksActive(FractalParameters, ColorMap) ? SolidBlocks.SubRectRefusal : null;
    public bool LowResPreview { get; set; }
    public double? LowResPreviewScaleOverride { get; set; }
    private HenonHeilesCalculator? _preview;

    /// <summary>Default framing: the well and its three saddles (plane y = −physical y).</summary>
    public const double DefaultZoom = 0.85, DefaultCenterY = -0.25;

    /// <summary>Colour of points that are not allowed launches (V &gt; E): the potential wall.</summary>
    public const uint ForbiddenColor = 0xFF0A0A0A;

    /// <summary>Palette units per unit of a channel's raw value (times HenonHeilesChannelScale).</summary>
    public const double ChannelPaletteScale = 24.0;

    /// <summary>Turning-point cap passed to billiard themes as the bounce range.</summary>
    public const int MaxTurnsShade = 64;

    /// <inheritdoc/>
    public TrustField? Trust { get; private set; }   // #2272
    private TrustField? _trust;

    public HenonHeilesCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        SmoothBuffer = new float[width * height];
        ExitBuffer = new sbyte[width * height];
    }

    /// <summary>View point (a, b) of pixel position (x, y) (pixel centres at +0.5): the camera's
    /// screen-to-world mapping, with b up.</summary>
    public static (double A, double B) PlaneAt(double x, double y, double width, double height,
                                               double centerX, double centerY, double zoom)
    {
        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(width, height, zoom);
        return (centerX + (x - width * 0.5) * pitch, -(centerY + (y - height * 0.5) * pitch));
    }

    public void Calculate(CancellationToken ct = default)
    {
        if (LowResPreview && RenderPreview(ct)) return;
        CalculateFrame(ct);
        BasinFieldPass.Apply(FractalParameters, ExitBuffer, Width, Height, ColorBuffer, ct);   // #2285
    }

    private void CalculateFrame(CancellationToken ct)
    {
        var p = FractalParameters;
        var scene = HenonHeilesScene.Build(p);
        var channel = p.HenonHeilesChannel;
        double scale = double.IsFinite(p.HenonHeilesChannelScale) ? Math.Clamp(p.HenonHeilesChannelScale, 0.01, 100.0) : 1.0;
        var billiardMap = ColorMap as IBilliardColorMap;
        ColorMap.MaxIterations = MaxIterations;
        var colorMap = ColorMap;
        uint undecided = colorMap.InSetColor | 0xFF000000u;
        double logCap = Math.Log(1.0 + scene.TimeCap);
        bool shade = p.HenonHeilesShadeExits, shadeFates = p.PhysicsShadeFates && channel != HenonHeilesChannel.Exit;   // #2262
        var cat = CategoryColours.From(FractalType.HenonHeilesBasins, p);   // #2267

        int width = Width, height = Height;
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, height);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom;
        var mask = PixelMask is { } m && m.Length >= width * height ? m : null;
        LastSolidFilled = 0;
        var trust = Trust = _trust = TrustField.Begin(_trust, width * height, scene.Settings.MaxSteps, scene.TimeCap, scene.Settings.RelTol, "energy", masked: mask != null);   // #2272
        var solid = SolidBlocks.For(FractalType.HenonHeilesBasins, p, colorMap, mask, ExitBuffer, SmoothBuffer, ColorBuffer, trust: trust);
        LastGpuBackend = null;
        LastGpuMeasurement = null;
        LastFrameApproximate = false;

        var outcomeMap = colorMap as IOutcomeColorMap;   // #2261: colours every outcome itself
        var two = TwoChannelFrame.For(colorMap, width * height);   // #2266
        var indicator = ChaosColours.Of(channel);   // #2149
        int exponent = ChaosColours.Exponent(p);   // #2234
        var lagrangian = LagrangianColours.Of(channel);   // #2263
        var wants = ChaosWants.For(indicator, exponent, colorMap).AndLagrangian(lagrangian, colorMap, p);
        uint ColourOutcome(int idx, in OutcomeSample s)
        {
            two?.Record(idx, in s);
            return OutcomePainter.Outcome(outcomeMap, in s);
        }
        void Store(int idx, in HenonHeilesOutcome o, ReadOnlySpan<double> fin, ChaosValues? chaos)
        {
            if (!o.Valid)
            {
                ExitBuffer[idx] = ForbiddenGate;
                SmoothBuffer[idx] = 0f;
                ColorBuffer[idx] = ForbiddenColor;
                trust.Skip(idx);
                return;
            }
            ExitBuffer[idx] = (sbyte)o.Exit;
            trust.Set(idx, o.Exit, o.Steps, o.Time, fin, TrustField.Relative(HenonHeilesSystem.Energy(fin), scene.Energy));
            double logT = Math.Log(1.0 + o.Time);
            SmoothBuffer[idx] = (float)logT;
            ColorBuffer[idx] = outcomeMap != null
                ? ColourOutcome(idx, OutcomePainter.WithAngle(OutcomePainter.Sample(o.Exit, HenonHeilesSystem.ExitCount, o.Time,
                    Math.Clamp(logT / Math.Max(1e-9, logCap), 0.0, 1.0), o.Steps, fin, chaos), Math.Atan2(fin[1], fin[0])))
                : indicator != ChaosIndicator.None
                ? ChaosColours.Paint(indicator, chaos ?? default, scale, shadeFates, o.Exit, HenonHeilesSystem.ExitCount,
                    cat.Has(o.Exit) ? null : billiardMap, cat.Base(o.Exit, BilliardColorHelper.GateColor(o.Exit)), undecided, exponent)
                : lagrangian != LagrangianView.None
                ? LagrangianColours.Paint(chaos is { } c ? LagrangianColours.Value(lagrangian, c.LagrangianForward, c.LagrangianBackward) : 0.0,
                    scale, shadeFates, o.Exit, HenonHeilesSystem.ExitCount, cat.Has(o.Exit) ? null : billiardMap, colorMap,
                    cat.Base(o.Exit, BilliardColorHelper.GateColor(o.Exit)), undecided)
                : Colour(channel, o, logT, logCap, scale, billiardMap, colorMap, undecided, shade, shadeFates, Math.Atan2(fin[1], fin[0]), cat);
        }
        void Pixel(int x, int y, Span<double> s)
        {
            var (a, b) = PlaneAt(x + offX + 0.5, y + offY + 0.5, frameW, frameH, cx, cy, zoom);
            var chaos = wants.Trace();
            var o = scene.Trace(a, b, s, chaos);
            Store(y * width + x, o, s, chaos?.Values);
        }
        void CpuPixel(int idx) { Span<double> s = stackalloc double[4]; Pixel(idx % width, idx / width, s); }

        // #2049 — the GPU route (shared ODE frame: route, kernel, Auto, trivial pixels on the CPU).
        var job = HenonHeilesGpu.Job(scene, p.HenonHeilesGpuPrecision == BlackHoleGpuPrecision.Single, wants.Tangent, wants.Lagrangian);
        double exit2 = HenonHeilesSystem.ExitRadius * HenonHeilesSystem.ExitRadius;
        var gpu = FracturingFog.Calculators.Gpu.OdeGpuFrame.TryRun(this, p.Lighting, GpuSelection, "FF_GPU_HENON_HEILES",
            job, width, height, mask,
            (idx, st) =>
            {
                var (a, b) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
                return scene.LaunchState(a, b, st) && st[0] * st[0] + st[1] * st[1] <= exit2;
            },
            (idx, r, i) => Store(idx, HenonHeilesGpu.OutcomeOf(r, i), r.Final.AsSpan(i * 4, 4), r.ChaosOf(i)),
            CpuPixel, ct, solid, wants.CpuOnly);
        if (gpu.Cancelled) return;   // #2214: a cancelled frame keeps the last route
        LastGpuRoute = gpu.Route;
        LastGpuBackend = gpu.Backend;
        LastGpuMeasurement = gpu.Measurement;
        LastFrameApproximate = gpu.Approximate;
        if (gpu.OnGpu) { LastSolidFilled = solid?.Filled ?? 0; two?.Finish(ColorBuffer); return; }
        if (ct.IsCancellationRequested) return;

        if (solid != null)   // flat colours: every outcome (an exit, undecided, the wall) is one colour
        {
            solid.Run(width, height, CpuPixel, ct);
            LastSolidFilled = solid.Filled;
            return;
        }

        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            Span<double> s = stackalloc double[4];
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                if (mask != null && mask[row + x] == 0) continue;
                Pixel(x, y, s);
            }
        });
        if (!ct.IsCancellationRequested) two?.Finish(ColorBuffer);   // #2266
    }

    private static uint Colour(HenonHeilesChannel channel, in HenonHeilesOutcome o, double logT, double logCap,
                               double scale, IBilliardColorMap? billiard, IColorMap map, uint undecided, bool shadeExits,
                               bool shadeFates, double angle, in CategoryColours cat)
    {
        if (cat.Has(o.Exit)) billiard = null;   // #2267: an exit's own colour wins over the theme
        int exitRgb = cat.Base(o.Exit, BilliardColorHelper.GateColor(o.Exit));
        if (channel == HenonHeilesChannel.Exit)
        {
            if (billiard != null)
            {
                float pl = (float)Math.Clamp(logT / Math.Max(1e-9, logCap), 0.0, 1.0);
                return unchecked((uint)billiard.MapBilliard(o.Exit, HenonHeilesSystem.ExitCount,
                    Math.Min(o.Turns, MaxTurnsShade), MaxTurnsShade, pl)) | 0xFF000000u;
            }
            if (o.Exit < 0) return undecided;
            // Okabe-Ito colour per exit; brighter for quick exits, darker near the boundary.
            float shade = shadeExits ? (float)(1.0 - 0.75 * Math.Clamp(logT / Math.Max(1e-9, logCap), 0.0, 1.0)) : 1f;   // #2049 flat option
            return unchecked((uint)BilliardColorHelper.Shade(exitRgb, cat.Shade(shade))) | 0xFF000000u;
        }
        double v = channel switch
        {
            HenonHeilesChannel.EscapeTime => logT,
            HenonHeilesChannel.TurningPoints => o.Turns / 4.0,
            HenonHeilesChannel.FinalAngle => OutcomePainter.Turn(angle),
            _ => Math.Max(0.0, -Math.Log(Math.Max(1e-12, o.MinSaddleDistance))),
        };
        return OutcomePainter.Channel(o.Exit, HenonHeilesSystem.ExitCount, v, scale, channel == HenonHeilesChannel.FinalAngle, shadeFates,
                                      billiard, map, exitRgb, undecided);
    }

    /// <summary>Colour of exit <paramref name="gate"/> as the frame draws it (legends, tests).</summary>
    public static uint GateColor(IColorMap? map, int gate)
    {
        if (map is IBilliardColorMap b)
            return unchecked((uint)b.MapBilliard(gate, HenonHeilesSystem.ExitCount, 0, MaxTurnsShade, 0f)) | 0xFF000000u;
        if (gate < 0) return map != null ? map.InSetColor | 0xFF000000u : 0xFF000000u;
        return unchecked((uint)BilliardColorHelper.GateColor(gate)) | 0xFF000000u;
    }

    // #1373 drag preview: a smaller sibling, upscaled.
    private bool RenderPreview(CancellationToken ct)
    {
        double sc = FracturingFog.Rendering.LowResPreview.EffectiveScale(true, LowResPreviewScaleOverride,
                                                                          FractalParameters.LowResPreviewScale);
        if (sc >= 1.0) return false;
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(Width, Height, sc);
        if (_preview == null || _preview.Width != dims.Width || _preview.Height != dims.Height)
            _preview = new HenonHeilesCalculator(dims.Width, dims.Height);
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
