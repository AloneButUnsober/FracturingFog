// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemCalculator.cs (#2161, Physics DSL P1 — epic #2159)
//
// Basins of a user-written dynamical system (Scattering/UserSystem.cs, system text parsed by
// Equations/RealSystem.cs): each pixel sets the two launch state variables, the inits fill the
// rest, and the shared scattering integrator (#1923) traces it until an exit rule fires, or the
// time limit passes (classify, else undecided). Colouring, AA and errors as the User Hamiltonian
// calculator (#1997): one colour per fate, darker for late exits (classify fates at full brightness,
// since they all end at the time limit); a text that does not parse
// paints the frame yellow and the status bar shows why (line and column).
//
// #2162 — GPU: the trajectories run on the GPU ODE template (Scattering/UserSystemGpu.cs, the
// system's equations emitted as HLSL; D3D11 or Vulkan, OdeTraceBackends) through the shared
// OdeGpuFrame; the colours, the launch and the classify rule stay this file's / the scene's code.
// GPU precision Single traces in fp32; Double (the default) in fp64 since #2163 (the software
// double library gives the functions a double build lacks), on a device with doubles; #2197 —
// live frames may still trade it for fp32 (the live precision setting). In the live view
// the route follows GPU compute (Ctrl+G), elsewhere the Lighting & FX "GPU render" switch, and the
// batch's --gpu off keeps the CPU (OdeGpuRoute.Gate). Every refusal names its
// reason in the route ([CPU: ...] in the status bar, the batch's stderr note): precision, a system
// with no GPU form, a compile that failed (remembered per system and backend), no backend, Auto
// measuring the CPU faster. FF_GPU_USER_SYSTEM (else FF_GPU_ODE) forces either path.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class UserSystemCalculator : IFractalCalculator, IPhysicalFieldSource, ITrustSource, FracturingFog.Render.IFrameReadoutSource, FracturingFog.Rendering.ISubRectRender, IHeightFieldSource,
    FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator,
    IGpuRouteSource, FracturingFog.Rendering.ILiveFrameCalculator, ISolidBlockSource
{
    /// <summary>#2049 — pixels the last frame filled from a traced ring (solid blocks), 0 when it traced all.</summary>
    public long LastSolidFilled { get; private set; }
    /// <summary>#2162 — the route of the last frame (GPU fp32, or the CPU and why).</summary>
    public GpuRoute LastGpuRoute { get; private set; }
    /// <summary>#2162 — the GPU backend of the last frame ("D3D11 (device), single"), or null for the CPU.</summary>
    public string? LastGpuBackend { get; private set; }
    /// <summary>#2197 — the render host marks live frames (ILiveFrameCalculator); false = final.</summary>
    public bool LiveFrame { get; set; }
    /// <summary>#2197 — how a live frame may trade double for fp32 on the GPU.</summary>
    public LivePrecision LivePrecision { get; set; }
    /// <summary>#2197 — the last frame ran in fp32 where the system's GPU precision is Double.</summary>
    public bool LastFrameApproximate { get; private set; }
    /// <summary>#2197 — the live host's GPU compute switch (Ctrl+G); null outside the host (the
    /// region's Lighting &amp; FX "GPU render" switch decides, as before).</summary>
    public bool? GpuComputeAllowed { get; set; }

    /// <summary>#2162 — GPU vs CPU when GPU compute is on (FF_GPU_USER_SYSTEM, else FF_GPU_ODE); a
    /// set value overrides for the calling thread only (tests).</summary>
    public static FracturingFog.Calculators.Gpu.OdeGpuRoute.Mode GpuSelection
    {
        get => t_gpuSelection ?? s_gpuEnv ?? FracturingFog.Calculators.Gpu.OdeGpuRoute.Shared;
        set => t_gpuSelection = value;
    }
    private static readonly FracturingFog.Calculators.Gpu.OdeGpuRoute.Mode? s_gpuEnv =
        Environment.GetEnvironmentVariable("FF_GPU_USER_SYSTEM") is { Length: > 0 } ev ? FracturingFog.Calculators.Gpu.OdeGpuRoute.Parse(ev) : null;
    [ThreadStatic] private static FracturingFog.Calculators.Gpu.OdeGpuRoute.Mode? t_gpuSelection;

    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    public bool MaskExact => !SolidBlocks.Active(FractalType.UserSystemBasins, FractalParameters, ColorMap)   // #2049
        && !TwoChannelFrame.NeedsWholeFrame(ColorMap) && !BasinFieldPass.Active(FractalParameters);   // #2266, #2285

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    /// <inheritdoc/>
    public FracturingFog.Rendering.Lighting.PhysicalField? PhysicalFieldOf(PhysicalHeightField field)   // #2282
        => field == PhysicalHeightField.Time && ReliefPhysicalFields.Describe(FractalType.UserSystemBasins, FractalParameters, field) != null
            ? FracturingFog.Rendering.Lighting.PhysicalField.FromTime(SmoothBuffer, Width * Height, logTime: true) : null;

    /// <summary>Per-pixel fate: 0..15, -1 undecided, <see cref="ForbiddenGate"/> where the point is
    /// not a launch.</summary>
    public sbyte[] GateBuffer { get; private set; } = Array.Empty<sbyte>();
    /// <summary>#2258 — per pixel: the launch's relative energy drift (NaN without one) and its steps (-1 = not a launch).</summary>
    public float[] DriftBuffer { get; private set; } = Array.Empty<float>();
    public int[] StepsBuffer { get; private set; } = Array.Empty<int>();
    /// <summary>#2234 — per pixel: the largest drift among the declared invariants (NaN: none declared, or not a
    /// number). Empty when the system declares none.</summary>
    public float[] InvariantBuffer { get; private set; } = Array.Empty<float>();
    /// <summary>#2258 — this calculator's last frame report (also published to <see cref="UserSystemFrameReport.Published"/>).</summary>
    public UserSystemFrameReport? LastReport { get; private set; }
    private string? _noChaos;   // #2149
    /// <summary>#2258 — set on the quick-look twin so its report says so.</summary>
    private bool _quickLookFrame;
    private UserSystemCalculator? _quickLook;
    public const sbyte ForbiddenGate = -2;

    public double CenterX { get; set; } = 0.0;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = 0.557;
    public int MaxIterations { get; set; } = 256;
    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();
    public bool SupportsZoomPan => true;
    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>#2199 — cluster sub-rect tile: where this buffer sits in the frame.</summary>
    public FracturingFog.Rendering.SubRectFrame Frame { get; set; }
    /// <summary>#2199 — null when a sub-rect tile equals the same pixels of the whole frame.</summary>
    public string? SubRectRefusal => SolidBlocks.Active(FractalType.UserSystemBasins, FractalParameters, ColorMap) ? SolidBlocks.SubRectRefusal : null;
    public bool LowResPreview { get; set; }
    public double? LowResPreviewScaleOverride { get; set; }
    private UserSystemCalculator? _preview;

    /// <summary>The parse / compile error of the last render, or null.</summary>
    public string? LastError { get; private set; }
    /// <summary>Status-bar text: the error, else the first warning, else null.</summary>
    public string? LastPrecisionLabel { get; private set; }
    string? FracturingFog.Render.IFrameReadoutSource.LastReadout => LastPrecisionLabel;   // #2272
    bool FracturingFog.Render.IFrameReadoutSource.LastReadoutIsProblem => LastPrecisionLabel != null && LastPrecisionLabel != QuickLookLabel;   // an error or a warning
    private const string QuickLookLabel = "quick look: a quarter of the size";
    /// <inheritdoc/>
    public TrustField? Trust { get; private set; }   // #2272
    private TrustField? _trust;

    public const uint ForbiddenColor = HenonHeilesCalculator.ForbiddenColor;
    /// <summary>Errors are yellow, not red (colour-blind-safe convention).</summary>
    public const uint ErrorColor = 0xFFFFCC00;
    public const int MaxTurnsShade = HenonHeilesCalculator.MaxTurnsShade;

    public UserSystemCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        SmoothBuffer = new float[width * height];
        GateBuffer = new sbyte[width * height];
        DriftBuffer = new float[width * height];
        StepsBuffer = new int[width * height];
        InvariantBuffer = Array.Empty<float>();
    }

    public static (double A, double B) PlaneAt(double x, double y, double width, double height,
                                               double centerX, double centerY, double zoom)
        => HenonHeilesCalculator.PlaneAt(x, y, width, height, centerX, centerY, zoom);

    /// <summary>#2235 — a frame nobody sees (the convergence check): it leaves the badges, the fate shares and the progress alone.</summary>
    internal bool Quiet { get; set; }

    public void Calculate(CancellationToken ct = default)
    {
        if (!_quickLookFrame && !Quiet && UserSystemQuickLook.Take()) { RenderQuickLook(ct); return; }   // #2258
        if (LowResPreview && RenderPreview(ct)) return;
        var p = FractalParameters;
        var scene = UserSystemScene.Build(p);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        LastError = scene.Model.Error;
        // #2149 — the chaos indicators need the system's tangent equations; without them: the fate colours.
        var wants = LastError == null ? ChaosWants.For(ChaosColours.Of(scene.ColourBy), scene.Exponent, ColorMap)
            .AndLagrangian(LagrangianColours.Of(scene.ColourBy), ColorMap, p) : default;   // #2263
        bool chaos = wants.Tangent;
        _noChaos = null;
        if (chaos && scene.Tangent == null)
        {
            chaos = false; wants = wants.WithoutTangent();
            scene.Model.TangentOrNull(out _noChaos);
        }
        if (LastError != null || scene.Model.InvariantCount == 0) InvariantBuffer = Array.Empty<float>();   // #2234
        else if (InvariantBuffer.Length != Width * Height) { InvariantBuffer = new float[Width * Height]; Array.Fill(InvariantBuffer, float.NaN); }
        LastPrecisionLabel = LastError ?? (_noChaos == null ? null : "no chaos indicators: " + _noChaos) ?? (scene.NoStep ? "the step of the method is not a positive number with these parameters" : null)   // #2235
            ?? (scene.Model.Warnings.Count > 0 ? scene.Model.Warnings[0] : null);
        LastGpuBackend = null;
        LastFrameApproximate = false;
        if (LastError != null)
        {
            LastGpuRoute = FracturingFog.Calculators.Gpu.OdeGpuRoute.Gate(GpuComputeAllowed, p.Lighting) is { State: GpuRouteState.NotRequested }
                ? GpuRoute.NotRequested : GpuRoute.Cpu("system text error", LastError);
            Array.Fill(ColorBuffer, ErrorColor);
            Array.Fill(SmoothBuffer, 0f);
            Array.Fill(GateBuffer, ForbiddenGate);
            Array.Fill(DriftBuffer, float.NaN);
            Array.Fill(StepsBuffer, -1);
            Trust = null;
            if (scene.Model.OverBudget)   // #2258: its own route reason, with the breakdown as the detail
                LastGpuRoute = GpuRoute.Cpu("node budget", LastError);
            PublishReport(scene, started, cancelled: false);
            return;
        }
        var colourOf = ColourFn(ColorMap, MaxIterations, scene);
        var two = TwoChannelFrame.For(ColorMap, Width * Height);   // #2266
        double logCap = Math.Log(1.0 + scene.TimeCap);

        int width = Width, height = Height;
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, height);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom;
        var mask = PixelMask is { } m && m.Length >= width * height ? m : null;
        var trust = Trust = _trust = TrustField.Begin(_trust, width * height, scene.Settings.MaxSteps, scene.Model.IsMap ? scene.MapIterations : scene.TimeCap,
            scene.Settings.StatedTolerance, scene.KeepsEnergy ? "energy" : null, masked: mask != null);   // #2272
        // #2049 — a filled pixel was not traced: it has no steps or drift to report.
        var solid = SolidBlocks.For(FractalType.UserSystemBasins, p, ColorMap, mask, GateBuffer, SmoothBuffer, ColorBuffer,
            onFill: idx => { DriftBuffer[idx] = float.NaN; StepsBuffer[idx] = -1; if (InvariantBuffer.Length > 0) InvariantBuffer[idx] = float.NaN; }, trust: trust);
        LastSolidFilled = 0;

        void Store(int idx, in UserSystemOutcome o)
        {
            if (!o.Valid)
            {
                GateBuffer[idx] = ForbiddenGate;
                SmoothBuffer[idx] = 0f;
                ColorBuffer[idx] = ForbiddenColor;
                DriftBuffer[idx] = float.NaN;
                StepsBuffer[idx] = -1;
                if (InvariantBuffer.Length > 0) InvariantBuffer[idx] = float.NaN;
                trust.Skip(idx);
                return;
            }
            var end = o.State;
            trust.Set(idx, o.Gate, scene.Model.IsMap ? 0 : o.Steps, o.Time, end, o.HasDrift ? o.EnergyDrift : double.NaN);   // a map has no step budget
            GateBuffer[idx] = (sbyte)o.Gate;
            DriftBuffer[idx] = o.HasDrift ? (float)o.EnergyDrift : float.NaN;
            StepsBuffer[idx] = o.Steps;
            if (InvariantBuffer.Length > 0) InvariantBuffer[idx] = (float)o.InvariantDrift;
            SmoothBuffer[idx] = (float)Math.Log(1.0 + o.Time);
            ColorBuffer[idx] = colourOf(o);
            two?.Record(idx, SampleOf(o, scene, logCap));
        }
        void Pixel(int idx)
        {
            Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
            var (a, b) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
            Store(idx, scene.Trace(a, b, s, wants.Trace()));
        }

        if (!Quiet) UserSystemRenderProgress.Begin(height);   // #2258 — the slow-render state
        try
        {
            // #2162 / #2197 — the GPU route (fp32): see the file header.
            if (TryGpu(p, scene, wants, width, height, cx, cy, zoom, mask, solid, Store, Pixel, ct))
            {
                LastSolidFilled = solid?.Filled ?? 0;
                two?.Finish(ColorBuffer); BasinFieldPass.Apply(p, GateBuffer, Width, Height, ColorBuffer, ct);
                PublishReport(scene, started, cancelled: false);
                PublishShares(scene);   // after the report: the sections read both then
                return;
            }
            if (ct.IsCancellationRequested) { PublishReport(scene, started, cancelled: true); return; }
            if (!Quiet) UserSystemRenderProgress.SetOnGpu(false);

            if (solid != null)
            {
                solid.Run(width, height, Pixel, ct, Quiet ? null : UserSystemRenderProgress.RowDone);
                LastSolidFilled = solid.Filled;
            }
            else Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
            {
                if (ct.IsCancellationRequested) return;
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int idx = row + x;
                    if (mask != null && mask[idx] == 0) continue;
                    Pixel(idx);
                }
                if (!Quiet) UserSystemRenderProgress.RowDone();
            });
        }
        catch (OperationCanceledException)
        {
            PublishReport(scene, started, cancelled: true);
            throw;
        }
        finally { if (!Quiet) UserSystemRenderProgress.End(); }
        bool cut = ct.IsCancellationRequested;
        if (!cut) { two?.Finish(ColorBuffer); BasinFieldPass.Apply(p, GateBuffer, Width, Height, ColorBuffer, ct); }
        PublishReport(scene, started, cancelled: cut);
        if (!cut) PublishShares(scene);   // after the report: the sections read both then
    }

    /// <summary>#2258 — the frame's route and the Drift readout's statistics, over every launch in the
    /// buffers (an adaptive-AA pass that traced only some pixels still reports the whole frame).</summary>
    private void PublishReport(UserSystemScene scene, long started, bool cancelled)
    {
        long launches = 0, atCap = 0, stepSum = 0;
        int stepMax = 0, budget = scene.Settings.MaxSteps;
        double driftMax = double.NaN, invariantMax = double.NaN;
        var drifts = new System.Collections.Generic.List<double>();
        var kept = new System.Collections.Generic.List<double>();   // #2234
        var gates = GateBuffer;
        for (int i = 0; i < gates.Length; i++)
        {
            int steps = StepsBuffer[i];
            if (gates[i] == ForbiddenGate || steps < 0) continue;
            launches++;
            stepSum += steps;
            if (steps > stepMax) stepMax = steps;
            if (gates[i] < 0 && steps >= budget) atCap++;
            float d = DriftBuffer[i];
            if (!float.IsNaN(d))
            {
                drifts.Add(d);
                if (!(driftMax >= d)) driftMax = d;
            }
            if (InvariantBuffer.Length == gates.Length && InvariantBuffer[i] is var q && !float.IsNaN(q))
            {
                kept.Add(q);
                if (!(invariantMax >= q)) invariantMax = q;
            }
        }
        if (Quiet) return;
        UserSystemFrameReport.Publish(LastReport = new UserSystemFrameReport(
            LastGpuRoute, launches, drifts.Count, UserSystemFrameReport.Median(drifts), driftMax,
            launches == 0 ? 0 : (double)stepSum / launches, stepMax, atCap, budget,
            cancelled, _quickLookFrame, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, LastError, _noChaos,
            UserSystemFrameReport.Median(kept), invariantMax, scene.Settings.StatedTolerance));
    }

    /// <summary>#2258 — one frame at a quarter of the size (<see cref="UserSystemQuickLook"/>), nearest-upscaled.</summary>
    private void RenderQuickLook(CancellationToken ct)
    {
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(Width, Height, UserSystemQuickLook.Scale);
        if (_quickLook == null || _quickLook.Width != dims.Width || _quickLook.Height != dims.Height)
            _quickLook = new UserSystemCalculator(dims.Width, dims.Height) { _quickLookFrame = true };
        _quickLook.FractalParameters = FractalParameters;
        _quickLook.CenterX = CenterX; _quickLook.CenterY = CenterY; _quickLook.Zoom = Zoom;
        _quickLook.MaxIterations = MaxIterations; _quickLook.ColorMap = ColorMap; _quickLook.Quality = Quality;
        _quickLook.LiveFrame = LiveFrame; _quickLook.LivePrecision = LivePrecision; _quickLook.GpuComputeAllowed = GpuComputeAllowed;
        _quickLook.Calculate(ct);
        LastFrameApproximate = true;
        LastError = _quickLook.LastError;
        LastPrecisionLabel = QuickLookLabel;
        Trust = _quickLook.Trust;
        LastGpuRoute = _quickLook.LastGpuRoute;
        LastGpuBackend = _quickLook.LastGpuBackend;
        LastReport = _quickLook.LastReport;
        FracturingFog.Rendering.LowResPreview.UpscaleNearest(_quickLook.ColorBuffer, dims.Width, dims.Height, ColorBuffer, Width, Height);
    }

    /// <summary>#2257 — the frame's fate shares for the Outcomes legend (counted over the whole gate
    /// buffer, so an adaptive-AA pass that traced only some pixels still counts every pixel).</summary>
    private void PublishShares(UserSystemScene scene)
    {
        if (!Quiet) UserSystemFateShares.Publish(GateBuffer, scene.Model.FateCount);
    }

    private delegate void StoreFn(int idx, in UserSystemOutcome o);

    /// <summary>#2167 — the colour of one outcome (shared with the launch volume, so its cells and this
    /// render's pixels agree). #2257: by the scene's colouring (<see cref="UserSystemScene.ColourBy"/>).
    /// Fate: the fate's colour (<c>UserSysFateColors</c>, else the default fate palette of design board 43),
    /// darker for later outcomes by <see cref="UserSystemScene.ShadeByTime"/>; classify fates at full
    /// brightness (they all end at the time limit). Time to fate / Steps / Energy drift: the active palette
    /// on the channel (<see cref="ChannelValue"/>). #2149: MEGNO / FLI / FTLE: the indicator's own scale; the
    /// fate colours for an outcome without one (a launch-volume cell, a system without tangent equations). No fate: <c>UserSysNoFateColor</c> (#2A2A2A); not a
    /// launch: dark grey. A categorical (billiard) colour theme overrides the fate colours; a theme that
    /// reads outcome inputs (#2261) colours every launch itself.</summary>
    public static Func<UserSystemOutcome, uint> ColourFn(IColorMap colorMap, int maxIterations, UserSystemScene scene)
    {
        var billiardMap = colorMap as IBilliardColorMap;
        colorMap.MaxIterations = maxIterations;
        uint noFate = scene.NoFateColour | 0xFF000000u;
        double logCap = Math.Log(1.0 + scene.TimeCap);
        int gateCount = scene.Model.FateCount;
        var by = scene.ColourBy;
        float shade = (float)scene.ShadeByTime;
        var overrides = scene.FateColours;
        double scale = scene.ChannelScale;
        bool shadeFates = scene.ShadeFates;   // #2262
        var indicator = ChaosColours.Of(by);   // #2149
        int exponent = scene.Exponent;   // #2234
        var lagrangian = LagrangianColours.Of(by);   // #2263
        int angleState = scene.AngleState < Math.Min(scene.Model.N, OutcomeVector.Length) ? scene.AngleState : -1;
        // #2261 — a theme that reads the outcome record colours every launch, whatever the colouring is.
        if (colorMap is IOutcomeColorMap outcomeMap)
        {
            return o => o.Valid
                ? unchecked((uint)outcomeMap.MapOutcome(SampleOf(o, scene, logCap))) | 0xFF000000u
                : ForbiddenColor;
        }
        return o =>
        {
            if (!o.Valid) return ForbiddenColor;
            if (indicator != ChaosIndicator.None && o.Chaos is { HasIndicators: true } values)
                return ChaosColours.Paint(indicator, in values, scale, shadeFates, o.Gate, gateCount, billiardMap,
                    o.Gate < 0 ? 0 : unchecked((int)UserSystemFatePalette.ColourFor(o.Gate, overrides)), noFate, exponent);
            if (lagrangian != LagrangianView.None && o.Chaos is { } measured   // #2263; else the fate colours, as above
                && LagrangianColours.Value(lagrangian, measured.LagrangianForward, measured.LagrangianBackward) is var m && !double.IsNaN(m))
                return LagrangianColours.Paint(m, scale, shadeFates, o.Gate, gateCount, billiardMap, colorMap,
                    o.Gate < 0 ? 0 : unchecked((int)UserSystemFatePalette.ColourFor(o.Gate, overrides)), noFate);
            if (by != UserSystemColourBy.Fate && indicator == ChaosIndicator.None && lagrangian == LagrangianView.None)
            {
                bool angle = by == UserSystemColourBy.FinalAngle;
                // An outcome without the state (a launch-volume cell) has no angle.
                double v = !angle ? ChannelValue(by, o)
                    : angleState >= 0 && o.HasState ? OutcomePainter.Turn(o.State[angleState]) : double.NaN;
                // A categorical theme without the shading still draws the no-fate launches (#2257).
                int gate = billiardMap != null && !shadeFates && !angle ? Math.Max(0, o.Gate) : o.Gate;
                return OutcomePainter.Channel(gate, gateCount, v, scale, angle, shadeFates, billiardMap, colorMap,
                    gate < 0 ? 0 : unchecked((int)UserSystemFatePalette.ColourFor(gate, overrides)), noFate);
            }
            double logT = Math.Log(1.0 + o.Time);
            float pl = o.Classified ? 0f : (float)Math.Clamp(logT / Math.Max(1e-9, logCap), 0.0, 1.0);
            // #2262 — the second drive of a categorical theme: bands of the time to fate.
            if (billiardMap != null)
                return unchecked((uint)billiardMap.MapBilliard(o.Gate, gateCount, o.Classified ? 0 : OutcomePainter.Band(logT, scale), OutcomePainter.MaxBands, pl)) | 0xFF000000u;
            if (o.Gate < 0) return noFate;
            int rgb = unchecked((int)UserSystemFatePalette.ColourFor(o.Gate, overrides));
            return unchecked((uint)BilliardColorHelper.Shade(rgb, 1f - shade * pl)) | 0xFF000000u;
        };
    }

    /// <summary>#2261 — one launch's outcome record for a ColorGen theme (<see cref="IOutcomeColorMap"/>).
    /// timeNorm = ln(1 + time) / ln(1 + time limit); an energy drift that is not a number reads 1.</summary>
    internal static OutcomeSample SampleOf(in UserSystemOutcome o, UserSystemScene scene, double logCap)
    {
        var s = SampleOf(in o, scene.Model.FateCount, scene.Model.N, logCap);
        int k = scene.AngleState;   // #2266: the state the Final angle colouring reads
        return o.HasState && k >= 0 && k < Math.Min(scene.Model.N, OutcomeVector.Length)
            ? OutcomePainter.WithAngle(in s, o.State[k]) : s;
    }

    /// <summary>The record without the scene's angle.</summary>
    internal static OutcomeSample SampleOf(in UserSystemOutcome o, int fateCount, int stateCount, double logCap) => OutcomePainter.WithChaos(new()
    {
        Fate = o.Gate, FateCount = fateCount, Classified = o.Classified,
        Time = o.Time, TimeNorm = Math.Clamp(Math.Log(1.0 + o.Time) / Math.Max(1e-9, logCap), 0.0, 1.0),
        Steps = o.Steps, StateCount = stateCount, State = o.State, Monitors = o.Monitors,
        EnergyDrift = !o.HasDrift ? 0.0 : double.IsNaN(o.EnergyDrift) ? 1.0 : o.EnergyDrift, HasEnergy = o.HasDrift,
        InvariantDrift = !o.HasInvariants ? 0.0 : double.IsNaN(o.InvariantDrift) ? 1.0 : o.InvariantDrift,   // #2234
    }, o.Chaos);

    /// <summary>#2257 — the raw channel of a colouring (before the palette scale): ln(1 + t),
    /// ln(1 + steps), or 16 + log10(relative energy drift) clamped at 0 (a drift of 1e-16 or less is 0, a
    /// drift of 1 is 16); NaN for an outcome without a declared energy in the drift colouring. #2234: the
    /// invariants' drift on the same scale.</summary>
    public static double ChannelValue(UserSystemColourBy by, in UserSystemOutcome o) => by switch
    {
        UserSystemColourBy.TimeToFate => Math.Log(1.0 + Math.Max(0.0, o.Time)),
        UserSystemColourBy.Steps => Math.Log(1.0 + Math.Max(0, o.Steps)),
        UserSystemColourBy.EnergyDrift => !o.HasDrift ? double.NaN : Decades(o.EnergyDrift),
        UserSystemColourBy.InvariantDrift => !o.HasInvariants ? double.NaN : Decades(o.InvariantDrift),   // #2234
        _ => 0.0,
    };

    private static double Decades(double drift) => double.IsNaN(drift) ? DriftDecades
        : Math.Clamp(DriftDecades + Math.Log10(Math.Max(drift, 1e-300)), 0.0, DriftDecades);

    /// <summary>#2257 — decades of relative energy drift the Energy drift colouring spans (1e-16 … 1).</summary>
    public const double DriftDecades = 16.0;

    /// <summary>#2162 — run the frame on the GPU when the route allows; sets the route either way.</summary>
    private bool TryGpu(FractalParameters p, UserSystemScene scene, ChaosWants wants, int width, int height, double cx, double cy, double zoom,
        byte[]? mask, SolidBlocks? solid, StoreFn store, Action<int> pixel, CancellationToken ct)
    {
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, height);   // #2199
        var fx = p.Lighting;
        if (FracturingFog.Calculators.Gpu.OdeGpuRoute.Gate(GpuComputeAllowed, in fx) is { } gate) { LastGpuRoute = gate; return false; }
        if (wants.CpuOnly is { } why) { LastGpuRoute = GpuRoute.Cpu("CPU measurement", why); return false; }   // #2234
        bool familySingle = p.UserSysGpuPrecision == BlackHoleGpuPrecision.Single;
        var job = UserSystemGpu.Job(scene, familySingle, out string? refusal, wants.Tangent, wants.Lagrangian);
        if (job == null)
        {
            LastGpuRoute = GpuRoute.Cpu("system not on GPU", refusal);
            return false;
        }
        var choice = FracturingFog.Calculators.Gpu.OdeTraceBackends.Selection;
        if (UserSystemGpu.KnownFailure(job.Family.Key, choice.ToString()) is { } failed)
        {
            LastGpuRoute = GpuRoute.Cpu("GPU compile failed", failed);
            return false;
        }
        if (!Quiet) UserSystemRenderProgress.SetOnGpu(true);   // #2258: no row fraction while the GPU traces
        var gpu = FracturingFog.Calculators.Gpu.OdeGpuFrame.TryRun(this, fx, GpuSelection, "FF_GPU_USER_SYSTEM",
            job, width, height, mask,
            (idx, st) =>
            {
                var (a, b) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
                return scene.NeedsIntegration(a, b, st);
            },
            (idx, r, i) =>
            {
                var (a, b) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
                store(idx, UserSystemGpu.OutcomeOf(scene, r, i, a, b));   // #2257: with the energy drift
            },
            idx => pixel(idx),
            ct, solid);
        if (gpu.Cancelled) return false;   // #2214: a cancelled frame keeps the last route (the caller stops)
        LastGpuBackend = gpu.Backend;
        LastFrameApproximate = gpu.Approximate;
        LastGpuRoute = gpu.Route;
        if (gpu.OnGpu) return true;
        // A shader that does not compile is remembered, so the next frames skip straight to the CPU.
        if (gpu.Route.Detail is { } detail
            && (detail.Contains("compile failed", StringComparison.OrdinalIgnoreCase) || detail.Contains("dxc failed", StringComparison.Ordinal)))
            UserSystemGpu.RememberFailure(job.Family.Key, choice.ToString(), detail);
        return false;
    }

    private bool RenderPreview(CancellationToken ct)
    {
        double sc = FracturingFog.Rendering.LowResPreview.EffectiveScale(true, LowResPreviewScaleOverride,
                                                                          FractalParameters.LowResPreviewScale);
        if (sc >= 1.0) return false;
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(Width, Height, sc);
        if (_preview == null || _preview.Width != dims.Width || _preview.Height != dims.Height)
            _preview = new UserSystemCalculator(dims.Width, dims.Height);
        _preview.FractalParameters = FractalParameters;
        _preview.CenterX = CenterX; _preview.CenterY = CenterY; _preview.Zoom = Zoom;
        _preview.MaxIterations = MaxIterations; _preview.ColorMap = ColorMap; _preview.Quality = Quality;
        _preview.LiveFrame = LiveFrame; _preview.LivePrecision = LivePrecision; _preview.GpuComputeAllowed = GpuComputeAllowed;   // #2197
        _preview.Calculate(ct);
        LastFrameApproximate = _preview.LastFrameApproximate;
        LastError = _preview.LastError;
        LastPrecisionLabel = _preview.LastPrecisionLabel;
        Trust = _preview.Trust;
        LastGpuRoute = _preview.LastGpuRoute;
        LastGpuBackend = _preview.LastGpuBackend;
        FracturingFog.Rendering.LowResPreview.UpscaleNearest(_preview.ColorBuffer, dims.Width, dims.Height, ColorBuffer, Width, Height);
        return true;
    }
}
