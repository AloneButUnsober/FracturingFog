// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// BasinStatsReport.cs (#2285)
//
// --basin-stats: the basin measures of a still, as JSON with everything they depend on (view, size,
// iterations, box, separations). Measured on a pass of its own at the output size: one sample per pixel,
// whatever anti-aliasing, rotation or framing the picture has, so the figures belong to the view.
//
// #2234: with the Lyapunov spectrum of the launch at the centre of the view, for the physics families that trace
// one orbit per pixel.

using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

using FracturingFog.Models;

namespace FracturingFog.Imaging;

public static class BasinStatsReport
{
    /// <summary>Trace the view of <paramref name="req"/> once and measure it; null when it has no outcomes.</summary>
    public static BasinStats? Measure(PosterRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        var p = req.FractalParameters;
        if (p == null || !BasinFieldFamilies.Has(req.FractalType, p)) return null;
        var calc = PosterRenderer.BuildCaptureCalculator(req, req.Width, req.Height);
        if (calc == null) return null;
        calc.Calculate(ct);
        ct.ThrowIfCancellationRequested();
        return BasinFieldPass.StatsOf(calc, req.FractalType, p);
    }

    /// <summary>#2234 — the launch at the centre of the view; null for a view without orbits.</summary>
    public static LyapunovReport? Lyapunov(PosterRequest req)
        => req.FractalParameters is { } p ? FracturingFog.Scattering.LyapunovReadout.AtViewCentre(req.FractalType, p, req.CenterX, req.CenterY) : null;

    /// <summary>The figures as JSON (a value that could not be measured is null).</summary>
    public static string Json(PosterRequest req, BasinStats s, LyapunovReport? launch = null)
    {
        static JsonNode? N(double v) => double.IsFinite(v) ? JsonValue.Create(v) : null;
        var o = new JsonObject
        {
            ["fractal"] = req.FractalType.ToString(),
            ["view"] = new JsonObject { ["x"] = N(req.CenterX), ["y"] = N(req.CenterY), ["zoom"] = N(req.Zoom), ["iterations"] = req.MaxIterations },
            ["width"] = s.Width, ["height"] = s.Height,
            ["outcomes"] = s.Categories, ["undecidedShare"] = N(s.UndecidedShare),
            ["entropy"] = new JsonObject
            {
                ["boxPixels"] = s.Box, ["boxes"] = s.Boxes, ["boundaryBoxes"] = s.BoundaryBoxes, ["unit"] = "nat",
                ["Sb"] = N(s.Entropy), ["Sbb"] = N(s.BoundaryEntropy), ["SbbDecided"] = N(s.DecidedBoundaryEntropy), ["aboveLn2"] = s.PassesLn2,
            },
            ["boundaryFraction"] = N(s.BoundaryFraction),
            ["uncertainty"] = new JsonObject
            {
                ["alpha"] = N(s.Alpha), ["alphaError"] = N(s.AlphaError), ["dimension"] = N(s.Dimension),
                ["levels"] = new JsonArray(s.Levels.Select(l => (JsonNode)new JsonObject { ["pixels"] = l.Pixels, ["fraction"] = N(l.Fraction) }).ToArray()),
            },
            ["boxCountDimension"] = N(s.BoxDimension),
        };
        if (launch is { } c)   // #2234
        {
            var l = new JsonObject { ["x"] = N(c.A), ["y"] = N(c.B), ["note"] = c.Why };
            if (c.Valid)
            {
                l["outcome"] = c.Fate; l["time"] = N(c.Time); l["steps"] = c.Steps; l["unit"] = c.IsMap ? "per iteration" : "per unit of time";
                l["exponents"] = new JsonArray(c.Exponents.Select(N).ToArray());
                l["sum"] = c.Exponents.Count > 0 ? N(c.Sum) : null;
                l["ftleMax"] = N(c.FtleMax); l["megno"] = N(c.Megno); l["fli"] = N(c.Fli);
                var drifts = new JsonObject();
                foreach (var d in c.Drifts) drifts[d.Name] = N(d.Drift);
                l["drift"] = drifts;
            }
            o["centreLaunch"] = l;
        }
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
