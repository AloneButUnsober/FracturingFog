// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// RunReportBuilder.cs (#2235): fills a RunReport (Abstractions/Render/RunReport.cs) from the calculator that just drew a
// frame, and writes it as JSON. A picture's report is the file NAME.report.json beside it.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using FracturingFog.Calculators;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Scattering;

namespace FracturingFog.Imaging;

public static class RunReportBuilder
{
    /// <summary>A picture of this view gets a report without being asked: it integrates trajectories.</summary>
    public static bool ByDefault(FractalType type, FractalParameters? p) => p != null && ConvergenceReport.Has(type, p);

    /// <summary>The report's file for a picture.</summary>
    public static string PathFor(string picture) => Path.ChangeExtension(picture, null) + RunReport.Suffix;

    private static readonly string s_program = "Fracturing Fog "
        + (typeof(RunReportBuilder).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Trim();

    /// <summary>The report of the frame <paramref name="calc"/> last drew.</summary>
    public static RunReport Of(object calc, PosterRequest req, int w, int h)
        => Of(calc, req.FractalType, req.FractalParameters ?? new FractalParameters(), w, h, req.CenterX, req.CenterY, req.Zoom, req.ZoomLog10);

    /// <inheritdoc cref="Of(object, PosterRequest, int, int)"/>
    public static RunReport Of(object calc, FractalType type, FractalParameters p, int w, int h, double cx, double cy, double zoom, double zoomLog10 = double.NaN, FrameTrust? counted = null)
    {
        var route = (calc as IGpuRouteSource)?.LastGpuRoute ?? GpuRoute.NotRequested;
        bool gpu = route.State == GpuRouteState.Gpu, single = TrustLimits.IsFp32(route);
        var field = (calc as ITrustSource)?.Trust;
        var trust = counted ?? FracturingFog.Rendering.FractalRenderHost.TrustOf(calc, type, p);
        var how = type == FractalType.BlackHoleShadow ? ShadowIntegrator(p, w, h, zoom) : field == null ? null : IntegratorOf(type, p, field);
        return new RunReport(type.ToString(), w, h, cx, cy, zoom)
        {
            Program = s_program.Trim(),
            ZoomLog10 = zoomLog10,
            Integrator = how,
            Device = gpu ? "GPU" : "CPU",
            DeviceName = gpu ? route.Reason : null,
            RouteNote = gpu ? route.Detail : route.State == GpuRouteState.CpuFallback ? route.Detail ?? route.Reason : null,
            Precision = how != null || field != null ? (single ? "fp32" : "fp64") : (calc as IPrecisionLabelSource)?.LastPrecisionLabel ?? (gpu ? route.Mode : null),
            Trust = trust,
            Drifts = DriftsOf(calc, trust, single),
        };
    }

    private static RunIntegrator? IntegratorOf(FractalType type, FractalParameters p, TrustField f)
    {
        if (type == FractalType.ThreeBodyBasins && p.ThreeBodyView == ThreeBodyView.LagrangeBasins) return null;   // Newton's method, not an orbit
        if (type != FractalType.UserSystemBasins)
            return new RunIntegrator(new ScatterSettings().MethodName, f.Tolerance, double.NaN, f.MaxSteps, f.TimeLimit);
        var scene = UserSystemScene.Build(p);
        if (scene.Model.IsMap || scene.Model.Error != null) return null;
        var s = scene.Settings;
        return new RunIntegrator(s.MethodName, s.StatedTolerance, s.IsFixedStep ? s.FixedStep : double.NaN, s.MaxSteps, scene.TimeCap);
    }

    // The rays of a shadow keep no trust figures of their own.
    private static RunIntegrator ShadowIntegrator(FractalParameters p, int w, int h, double zoom)
    {
        var s = BlackHoleShadowCalculator.Scene.Build(p, zoom, BlackHoleShadowCalculator.PixelPitch(w, h, zoom)).Settings;
        return new RunIntegrator(s.MethodName, s.StatedTolerance, double.NaN, s.MaxSteps, double.NaN);
    }

    private static IReadOnlyList<RunDrift> DriftsOf(object calc, FrameTrust? t, bool single)
    {
        var list = new List<RunDrift>();
        double limit = t == null ? double.NaN : TrustLimits.Drift(t.Tolerance, single);
        if (t is { DriftOf: { } what, DriftCount: > 0 }) list.Add(new RunDrift(what, t.DriftCount, t.DriftMedian, t.DriftMax, limit));
        if (calc is UserSystemCalculator { InvariantBuffer: { Length: > 0 } kept })
        {
            var (n, median, max) = TrustField.Spread(kept);
            if (n > 0) list.Add(new RunDrift("worst of the declared invariants", n, median, max, limit));
        }
        return list;
    }

    /// <summary>The report as JSON (a figure that could not be measured is null).</summary>
    public static string Json(RunReport r)
    {
        static JsonNode? N(double v) => double.IsFinite(v) ? JsonValue.Create(v) : null;
        static JsonNode Share(int k, int n) => new JsonObject { ["count"] = k, ["share"] = n > 0 ? N((double)k / n) : null };
        var o = new JsonObject
        {
            ["format"] = RunReport.Format, ["version"] = RunReport.Version, ["program"] = r.Program, ["picture"] = r.Picture,
            ["fractal"] = r.Fractal, ["width"] = r.Width, ["height"] = r.Height,
            ["view"] = new JsonObject { ["x"] = N(r.CenterX), ["y"] = N(r.CenterY), ["zoom"] = N(r.Zoom), ["zoomLog10"] = N(r.ZoomLog10) },
            ["integrator"] = r.Integrator is not { } i ? null : new JsonObject
            {
                ["method"] = i.Method, ["tolerance"] = N(i.Tolerance), ["fixedStep"] = N(i.FixedStep), ["stepBudget"] = i.StepBudget, ["timeLimit"] = N(i.TimeLimit),
            },
            ["route"] = new JsonObject { ["device"] = r.Device, ["name"] = r.DeviceName, ["note"] = r.RouteNote, ["precision"] = r.Precision },
        };
        if (r.Trust is { } t)
        {
            o[t.Undecided != null ? "launches" : "pixels"] = t.Pixels;
            if (t.Undecided is { } u)
            {
                o["undecided"] = u; o["outOfSteps"] = t.StepCap; o["stoppedEarly"] = t.StepCollapsed; o["notFinite"] = t.NonFinite;
            }
            if (t.AtIterationCap is { } a) o["atIterationCap"] = a;
        }
        o["drift"] = new JsonArray(r.Drifts.Select(d => (JsonNode)new JsonObject
        {
            ["of"] = d.Of, ["launches"] = d.Launches, ["median"] = N(d.Median), ["max"] = N(d.Max), ["limit"] = N(d.Limit), ["suspect"] = d.Suspect,
        }).ToArray());
        if (r.Convergence is { } c)
        {
            var (lo, hi) = c.ChangedInterval;
            o["convergence"] = c.Verdict == ConvergenceVerdict.None ? new JsonObject { ["verdict"] = "none", ["why"] = c.Headline } : new JsonObject
            {
                ["verdict"] = JsonNamingPolicy.CamelCase.ConvertName(c.Verdict.ToString()), ["summary"] = c.Headline,
                ["everyLaunch"] = c.Full, ["checked"] = c.Checked, ["nextToAnotherOutcome"] = c.Boundary, ["drawnOn"] = c.DrawnOn,
                ["changed"] = Share(c.Changed, c.Checked), ["changedInterval95"] = new JsonArray(N(lo), N(hi)), ["changedAwayFromBoundary"] = Share(c.ChangedInside, c.Inside),
                ["unsettled"] = Share(c.Unsettled, c.Checked), ["unsettledAwayFromBoundary"] = Share(c.Unsettled - c.UnsettledBoundary, c.Inside),
                ["differsFromTighter"] = Share(c.TighterDiffers, c.Checked), ["differsFromSecondMethod"] = Share(c.SecondDiffers, c.Checked),
                ["tolerance"] = N(c.Tolerance), ["checkTolerance"] = N(c.CheckTolerance), ["checkMethod"] = c.CheckMethod, ["secondMethod"] = c.SecondMethod, ["seconds"] = N(Math.Round(c.Seconds, 3)),
            };
        }
        o["warnings"] = new JsonArray(r.Warnings().Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Write <paramref name="r"/> to <paramref name="path"/>, naming the picture it belongs to.</summary>
    public static void Save(RunReport r, string path, string? picture)
        => File.WriteAllText(path, Json(picture == null ? r : r with { Picture = Path.GetFileName(picture) }));

    /// <summary>Write the report beside a saved picture that did not ask for one by name, so nothing here may fail the save or
    /// replace a file that is not a run report. Returns its path, or null and why not.</summary>
    public static string? SaveBeside(RunReport r, string picture, out string? why)
    {
        string path = PathFor(picture);
        why = null;
        try
        {
            if (File.Exists(path) && !File.ReadAllText(path).Contains(RunReport.Format, StringComparison.Ordinal)) { why = $"{Path.GetFileName(path)} exists and is not a run report"; return null; }
            Save(r, path, picture);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { why = ex.Message; return null; }
    }
}
