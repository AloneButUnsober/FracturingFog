// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ConvergenceCheck.cs (#2235, Dynamical Systems Platform O2)
//
// Would the picture be the same if it had been integrated more accurately? For a sample of the launches (or all of them)
// three outcomes are compared:
//   drawn    what the picture shows: its own method, tolerance, precision and device;
//   tighter  the adaptive 5(4) pair in double at a thousandth of the tolerance or less (ScatterSettings.Checked);
//   second   Gragg-Bulirsch-Stoer extrapolation at that tolerance (ExtrapolationIntegrator, with its sources): another
//            family of methods, whose errors have nothing in common with the first one's.
// Where the two accurate ones agree on another outcome than the one drawn, the pixel is wrong. Where they disagree, the
// launch is so sensitive that double precision cannot settle it, and no tolerance will. Both are counted apart for
// launches next to another outcome, as --odegpuprobe does for a GPU against the CPU (#2049).
//
// The families' own calculators do the tracing, through their pixel mask, so a checked launch is exactly the pixel's.
// The sample is one pixel at a random place in each cell of a grid over the picture (fixed seed: the same view gives the
// same answer), so it covers the picture evenly; the grid is as fine as the launches asked for need.

using System;
using System.Diagnostics;
using System.Threading;

using FracturingFog.Calculators;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;

namespace FracturingFog.Imaging;

public static class ConvergenceCheck
{
    private const int Seed = 2235;

    /// <summary>Check the view of <paramref name="req"/> at its size. <paramref name="sample"/>: launches to look at, 0 = every one.
    /// <paramref name="drawn"/>: the outcomes the picture shows (row by row, from the view's own render); null traces the
    /// sample and the pixels around it once more, as the picture would.</summary>
    public static ConvergenceReport Run(PosterRequest req, int sample = ConvergenceReport.DefaultSample, int[]? drawn = null, string? drawnOn = null,
                                        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        var p = req.FractalParameters;
        if (p == null || !ConvergenceReport.Has(req.FractalType, p)) return ConvergenceReport.None("This view does not integrate one trajectory per pixel, so there is nothing to check.");
        if (SettingsOf(req) is not { } settings) return ConvergenceReport.None("This system cannot be integrated: a map has no steps, or its text has an error.");
        int w = req.Width, h = req.Height, n = w * h;
        if (n <= 0) return ConvergenceReport.None("The view has no pixels.");
        var clock = Stopwatch.StartNew();
        var picks = sample <= 0 || sample >= n ? null : Sample(w, h, sample);

        bool own = drawn == null || drawn.Length < n;
        var first = own ? Calculator(req, IntegrationCheck.None) : null;
        void AsDrawn()
        {
            if (first == null) return;
            progress?.Report("Tracing the sample as drawn (1 of 3)…");
            (drawn, var route) = Trace(first, req, picks == null ? null : Around(picks, w, h), ct);
            drawnOn = NameOf(route);
        }
        AsDrawn();
        // A picture is seldom launches all over: take as many more pixels as it needs to hold the launches asked for.
        if (picks != null && LaunchShare(drawn!, picks) is var share && share is > 0 and < 0.9)
        {
            picks = sample / share >= n ? null : Sample(w, h, (int)(sample / share));
            AsDrawn();
        }

        var one = Calculator(req, IntegrationCheck.Tighter);   // one set of buffers for both
        progress?.Report("Tracing it at a tighter tolerance (2 of 3)…");
        var tighter = (int[])Trace(one, req, picks, ct).Outcomes.Clone();
        progress?.Report("Tracing it with a second method (3 of 3)…");
        SetCheck(one, IntegrationCheck.SecondMethod);
        var second = Trace(one, req, picks, ct).Outcomes;

        int seen = 0, boundary = 0, changed = 0, changedB = 0, open = 0, openB = 0, offT = 0, offM = 0;
        for (int i = 0; i < n; i++)
        {
            if ((picks != null && picks[i] == 0) || drawn![i] < -1) continue;
            seen++;
            bool edge = NextToAnother(drawn, i, w, h);
            if (edge) boundary++;
            if (drawn[i] != tighter[i]) offT++;
            if (drawn[i] != second[i]) offM++;
            if (tighter[i] != second[i]) { open++; if (edge) openB++; }
            else if (drawn[i] != tighter[i]) { changed++; if (edge) changedB++; }
        }
        var tight = settings.Checked(IntegrationCheck.Tighter);
        return new ConvergenceReport(picks == null, seen, boundary, changed, changedB, open, openB, offT, offM,
            settings.StatedTolerance, tight.RelTol, settings.MethodName, tight.MethodName, settings.Checked(IntegrationCheck.SecondMethod).MethodName,
            clock.Elapsed.TotalSeconds) { DrawnOn = drawnOn };
    }

    /// <summary>"GPU fp32", "GPU fp64" or null for the CPU.</summary>
    public static string? NameOf(GpuRoute route)
        => route.State != GpuRouteState.Gpu ? null : TrustLimits.IsFp32(route) ? "GPU in fp32" : "GPU in fp64";

    // The settings the view is drawn with, or null when nothing is integrated.
    private static ScatterSettings? SettingsOf(PosterRequest req)
    {
        var p = req.FractalParameters!;
        return req.FractalType switch
        {
            FractalType.HenonHeilesBasins => HenonHeilesScene.Build(p).Settings,
            FractalType.ThreeBodyBasins => ThreeBodyScene.Build(p).Settings,
            FractalType.SpinningBinaryBasins => SpinningBinaryScene.Build(p).Settings,
            FractalType.MagnetisedBlackHole => MagnetisedBhScene.Build(p).Settings,
            FractalType.MixmasterBasins => MixmasterScene.Build(p).Settings,
            FractalType.BlackHoleRingOrbits => BhRingScene.Build(p).Settings,
            FractalType.UserPotentialBasins => UserPotentialScene.Build(p).Settings,
            FractalType.UserHamiltonianBasins => UserHamiltonianScene.Build(p).Settings,
            FractalType.UserSystemBasins => UserSystemScene.Build(p) is { Model: { Error: null, IsMap: false } } s ? s.Settings : null,
            FractalType.BlackHoleShadow => BlackHoleShadowCalculator.Scene.Build(p, req.Zoom, BlackHoleShadowCalculator.PixelPitch(req.Width, req.Height, req.Zoom)).Settings,
            _ => null,
        };
    }

    // The family's calculator with everything off that is not the outcome: colourings that follow a second trajectory, blocks
    // filled without tracing, passes over neighbouring pixels.
    private static IFractalCalculator Calculator(PosterRequest req, IntegrationCheck check)
    {
        var p = req.FractalParameters!.Clone();
        p.IntegrationCheck = check;
        p.PhysicsColourBy = PhysicsColourBy.Fate;
        p.UserSysColourBy = UserSystemColourBy.Fate;
        p.HenonHeilesChannel = HenonHeilesChannel.Exit;
        p.PhysicsSolidBlocks = p.HenonHeilesSolidBlocks = p.BlackHoleSolidBlocks = false;
        p.BlackHoleChannel = BlackHoleChannel.Fate;
        p.BlackHoleSky = BlackHoleSky.Off;
        p.BasinField = default;
        p.BasinEdge = p.BasinShade = 0;
        p.BasinWada = false;
        p.Relief2DEnabled = false;
        if (check != IntegrationCheck.None) p.BlackHoleDdEdges = false;   // the fix-up is part of the picture, not of the check
        var r = req with
        {
            FractalParameters = p, ColorMap = new HsvPalette(), TrustOverlay = null, TrustCapture = null, RunCapture = null,
            LiveFrame = false, GpuComputeAllowed = check == IntegrationCheck.None ? req.GpuComputeAllowed : false,   // the check itself: the CPU, in double
        };
        var calc = PosterRenderer.BuildCaptureCalculator(r, req.Width, req.Height) ?? throw new InvalidOperationException($"{req.FractalType} has no calculator to check with");
        if (calc is UserSystemCalculator u) u.Quiet = true;
        return calc;
    }

    private static void SetCheck(IFractalCalculator calc, IntegrationCheck check) => ParametersOf(calc).IntegrationCheck = check;

    private static FractalParameters ParametersOf(IFractalCalculator calc) => calc switch
    {
        HenonHeilesCalculator c => c.FractalParameters, ThreeBodyCalculator c => c.FractalParameters, SpinningBinaryCalculator c => c.FractalParameters,
        MagnetisedBlackHoleCalculator c => c.FractalParameters, MixmasterCalculator c => c.FractalParameters, BlackHoleRingCalculator c => c.FractalParameters,
        UserPotentialCalculator c => c.FractalParameters, UserHamiltonianCalculator c => c.FractalParameters, UserSystemCalculator c => c.FractalParameters,
        BlackHoleShadowCalculator c => c.FractalParameters,
        _ => throw new InvalidOperationException($"{calc.GetType().Name} is not a trajectory family"),
    };

    private static (int[] Outcomes, GpuRoute Route) Trace(IFractalCalculator calc, PosterRequest req, byte[]? mask, CancellationToken ct)
    {
        if (calc is IAdaptiveAaCalculator a) a.PixelMask = mask;
        else if (calc is BlackHoleRingCalculator b) b.PixelMask = mask;
        calc.Calculate(ct);
        ct.ThrowIfCancellationRequested();
        var o = BasinFieldPass.OutcomesOf(calc, req.FractalType, ParametersOf(calc)) ?? throw new InvalidOperationException($"{req.FractalType} kept no outcomes");
        return (o.Outcomes, (calc as IGpuRouteSource)?.LastGpuRoute ?? GpuRoute.NotRequested);
    }

    /// <summary>One pixel at a random place in each cell of a grid of about <paramref name="count"/> cells.</summary>
    public static byte[] Sample(int w, int h, int count)
    {
        var mask = new byte[w * h];
        int gx = Math.Clamp((int)Math.Round(Math.Sqrt((double)count * w / h)), 1, w), gy = Math.Clamp((count + gx - 1) / gx, 1, h);
        var rng = new Random(Seed);
        for (int j = 0; j < gy; j++)
            for (int i = 0; i < gx; i++)
            {
                int x0 = (int)((long)i * w / gx), x1 = (int)((i + 1L) * w / gx), y0 = (int)((long)j * h / gy), y1 = (int)((j + 1L) * h / gy);
                mask[rng.Next(y0, y1) * w + rng.Next(x0, x1)] = 1;
            }
        return mask;
    }

    private static double LaunchShare(int[] drawn, byte[] picks)
    {
        int all = 0, launches = 0;
        for (int i = 0; i < picks.Length; i++)
            if (picks[i] != 0) { all++; if (drawn[i] >= -1) launches++; }
        return all == 0 ? 0 : (double)launches / all;
    }

    // The marked pixels and the 8 around each.
    private static byte[] Around(byte[] picks, int w, int h)
    {
        var m = new byte[picks.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (picks[y * w + x] != 0)
                    for (int v = Math.Max(0, y - 1); v <= Math.Min(h - 1, y + 1); v++)
                        for (int u = Math.Max(0, x - 1); u <= Math.Min(w - 1, x + 1); u++) m[v * w + u] = 1;
        return m;
    }

    // Another outcome in one of the 8 pixels around pixel i (a pixel that is no launch counts: the boundary of the picture's
    // area is where a launch is just possible).
    private static bool NextToAnother(int[] o, int i, int w, int h)
    {
        int x = i % w, y = i / w;
        for (int v = Math.Max(0, y - 1); v <= Math.Min(h - 1, y + 1); v++)
            for (int u = Math.Max(0, x - 1); u <= Math.Min(w - 1, x + 1); u++)
                if (o[v * w + u] != o[i]) return true;
        return false;
    }
}
