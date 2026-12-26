// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserHamiltonianCalculator.cs (#1997, General User Hamiltonian)
//
// Basins of a user-written Hamiltonian H(q, p) (Scattering/UserHamiltonian.cs): each pixel is a
// launch built from the declarative launch spec (two pixel axes, fixed values, one variable solved
// from H = h0), traced with the shared scattering integrator (#1923) until it leaves through an
// exit sector or meets the user's "exit if" rule. Colouring, AA and errors as the User Potential
// calculator (#1994): gate per colour, darker for late exits; a text that does not parse paints the
// frame yellow and the status bar shows why.

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Scattering;

namespace FracturingFog;

public sealed class UserHamiltonianCalculator : IFractalCalculator, IPhysicalFieldSource, FracturingFog.Render.IFrameReadoutSource, ITrustSource, FracturingFog.Rendering.ISubRectRender, IHeightFieldSource,
    FracturingFog.Rendering.ILowResPreviewCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, ISolidBlockSource
{
    /// <summary>#2049 — pixels the last frame filled from a traced ring (solid blocks), 0 when it traced all.</summary>
    public long LastSolidFilled { get; private set; }
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    public bool MaskExact => !SolidBlocks.Active(FractalType.UserHamiltonianBasins, FractalParameters, ColorMap)   // #2049
        && !TwoChannelFrame.NeedsWholeFrame(ColorMap) && !BasinFieldPass.Active(FractalParameters);   // #2266, #2285

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    /// <inheritdoc/>
    public FracturingFog.Rendering.Lighting.PhysicalField? PhysicalFieldOf(PhysicalHeightField field)   // #2282
        => field == PhysicalHeightField.Time && ReliefPhysicalFields.Describe(FractalType.UserHamiltonianBasins, FractalParameters, field) != null
            ? FracturingFog.Rendering.Lighting.PhysicalField.FromTime(SmoothBuffer, Width * Height, logTime: true) : null;

    /// <summary>Per-pixel gate: exit sector / exit-if gate, -1 undecided, <see cref="ForbiddenGate"/>
    /// where the point is not an allowed launch.</summary>
    public sbyte[] GateBuffer { get; private set; } = Array.Empty<sbyte>();
    public const sbyte ForbiddenGate = -2;

    public double CenterX { get; set; } = 0.0;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = 0.7;
    public int MaxIterations { get; set; } = 256;
    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();
    public bool SupportsZoomPan => true;
    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>#2199 — cluster sub-rect tile: where this buffer sits in the frame.</summary>
    public FracturingFog.Rendering.SubRectFrame Frame { get; set; }
    /// <summary>#2199 — null when a sub-rect tile equals the same pixels of the whole frame.</summary>
    public string? SubRectRefusal => SolidBlocks.Active(FractalType.UserHamiltonianBasins, FractalParameters, ColorMap) ? SolidBlocks.SubRectRefusal : null;
    public bool LowResPreview { get; set; }
    public double? LowResPreviewScaleOverride { get; set; }
    private UserHamiltonianCalculator? _preview;

    /// <summary>The parse error of the last render, or null.</summary>
    public string? LastError { get; private set; }
    /// <summary>Status-bar text: the error, if any.</summary>
    public string? LastPrecisionLabel => LastError;
    string? FracturingFog.Render.IFrameReadoutSource.LastReadout => LastPrecisionLabel;   // #2272
    bool FracturingFog.Render.IFrameReadoutSource.LastReadoutIsProblem => LastError != null;

    public const uint ForbiddenColor = HenonHeilesCalculator.ForbiddenColor;
    /// <summary>Errors are yellow, not red (colour-blind-safe convention).</summary>
    public const uint ErrorColor = 0xFFFFCC00;
    public const int MaxTurnsShade = HenonHeilesCalculator.MaxTurnsShade;

    /// <inheritdoc/>
    public TrustField? Trust { get; private set; }   // #2272
    private TrustField? _trust;

    public UserHamiltonianCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        SmoothBuffer = new float[width * height];
        GateBuffer = new sbyte[width * height];
    }

    public static (double A, double B) PlaneAt(double x, double y, double width, double height,
                                               double centerX, double centerY, double zoom)
        => HenonHeilesCalculator.PlaneAt(x, y, width, height, centerX, centerY, zoom);

    public void Calculate(CancellationToken ct = default)
    {
        if (LowResPreview && RenderPreview(ct)) return;
        CalculateFrame(ct);
        BasinFieldPass.Apply(FractalParameters, GateBuffer, Width, Height, ColorBuffer, ct);   // #2285
    }

    private void CalculateFrame(CancellationToken ct)
    {
        var scene = UserHamiltonianScene.Build(FractalParameters);
        LastError = scene.Model.Error;
        if (LastError != null)
        {
            Trust = null;   // #2272
            Array.Fill(ColorBuffer, ErrorColor);
            Array.Fill(SmoothBuffer, 0f);
            Array.Fill(GateBuffer, ForbiddenGate);
            return;
        }
        var colouring = OutcomeColouring.From(FractalParameters, lagrangian: true);
        var paint = new OutcomePainter(ColorMap, MaxIterations, colouring,
                                       CategoryColours.From(FractalType.UserHamiltonianBasins, FractalParameters), pixels: Width * Height);
        int stateCount = 2 * scene.Model.N;
        double logCap = Math.Log(1.0 + scene.TimeCap);
        int gateCount = Math.Max(scene.Sectors, scene.Model.Exit != null ? 4 : 1);

        int width = Width, height = Height;
        var (frameW, frameH, offX, offY) = Frame.Resolve(width, height);   // #2199
        double cx = CenterX, cy = CenterY, zoom = Zoom;
        var mask = PixelMask is { } m && m.Length >= width * height ? m : null;
        var trust = Trust = _trust = TrustField.Begin(_trust, width * height, scene.Settings.MaxSteps, scene.TimeCap, scene.Settings.RelTol, "energy", masked: mask != null);   // #2272
        var solid = SolidBlocks.For(FractalType.UserHamiltonianBasins, FractalParameters, ColorMap, mask, GateBuffer, SmoothBuffer, ColorBuffer, trust: trust);   // #2049
        LastSolidFilled = 0;

        void Pixel(int idx)
        {
            Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];   // up to 2N = 8
            var (a, b) = PlaneAt(idx % width + offX + 0.5, idx / width + offY + 0.5, frameW, frameH, cx, cy, zoom);
            var chaos = paint.Chaos();   // #2149
            var o = scene.Trace(a, b, s, chaos);
            if (!o.Valid)
            {
                GateBuffer[idx] = ForbiddenGate;
                SmoothBuffer[idx] = 0f;
                ColorBuffer[idx] = ForbiddenColor;
                trust.Skip(idx);
                return;
            }
            GateBuffer[idx] = (sbyte)o.Gate;
            trust.Set(idx, o.Gate, o.Steps, o.Time, s[..stateCount], scene.EnergyDrift(a, b, s));
            double logT = Math.Log(1.0 + o.Time);
            SmoothBuffer[idx] = (float)logT;
            float pl = (float)Math.Clamp(logT / Math.Max(1e-9, logCap), 0.0, 1.0);
            ColorBuffer[idx] = paint.Paint(OutcomePainter.Sample(o.Gate, gateCount, o.Time, pl, o.Steps, s[..stateCount], chaos?.Values),
                                           OutcomePainter.Band(logT, colouring.Scale), OutcomePainter.MaxBands, pl, 1f - 0.75f * pl,
                                           colouring.AngleState < stateCount ? s[colouring.AngleState] : double.NaN, idx: idx);
        }

        if (solid != null)
        {
            solid.Run(width, height, Pixel, ct);
            LastSolidFilled = solid.Filled;
            return;   // flat colours: nothing to equalise afterwards
        }

        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            if (ct.IsCancellationRequested) return;
            int row = y * width;
            for (int x = 0; x < width; x++)
                if (mask == null || mask[row + x] != 0) Pixel(row + x);
        });
        if (!ct.IsCancellationRequested) paint.Finish(ColorBuffer);   // #2266
    }

    private bool RenderPreview(CancellationToken ct)
    {
        double sc = FracturingFog.Rendering.LowResPreview.EffectiveScale(true, LowResPreviewScaleOverride,
                                                                          FractalParameters.LowResPreviewScale);
        if (sc >= 1.0) return false;
        var dims = FracturingFog.Rendering.LowResPreview.ComputeDims(Width, Height, sc);
        if (_preview == null || _preview.Width != dims.Width || _preview.Height != dims.Height)
            _preview = new UserHamiltonianCalculator(dims.Width, dims.Height);
        _preview.FractalParameters = FractalParameters;
        _preview.CenterX = CenterX; _preview.CenterY = CenterY; _preview.Zoom = Zoom;
        _preview.MaxIterations = MaxIterations; _preview.ColorMap = ColorMap; _preview.Quality = Quality;
        _preview.Calculate(ct);
        Trust = _preview.Trust;   // #2272
        LastError = _preview.LastError;
        FracturingFog.Rendering.LowResPreview.UpscaleNearest(_preview.ColorBuffer, dims.Width, dims.Height, ColorBuffer, Width, Height);
        return true;
    }
}
