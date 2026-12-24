// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FrameBadges.cs (#2272)
//
// The status bar's badges for every fractal type, built from the finished frame's RenderFrameInfo: how it
// was drawn (Route, Precision, Frame), what was forced (Iterations), how far to trust it (At cap, Undecided,
// Drift: FrameTrust), and the type's own line (Info / Problem). A User System view adds its Model badge and
// the detailed route and drift of #2258 (UserSystemBadgesViewModel). A badge with nothing to say is left out.
// Everything here is static and tested (S2272); FrameBadgesViewModel is the live part, FrameBadgeStrip the view.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

using FracturingFog.Models;
using FracturingFog.Render;

namespace FracturingFog.UI.Avalonia.ViewModels;

public enum FrameBadgeLevel { Normal, Dim, Warning }

/// <summary>#2272 — one badge: what the chip says, and what its flyout explains.</summary>
public sealed record FrameBadge(string Id, string Label, string Reason, string Extra = "",
    FrameBadgeLevel Level = FrameBadgeLevel.Normal, string? HelpTopic = null, string? TitleOverride = null)
{
    public FrameBadgeKind Kind => FrameBadges.KindOf(Id);
    public string Title => TitleOverride ?? Kind.Title;
    public bool IsWarning => Level == FrameBadgeLevel.Warning;
}

/// <summary>#2272 — a kind of badge: its title, what it is for, whether it starts in the bar (else behind the
/// "more" button) and how long it stays there when the window narrows (higher = longer).</summary>
public sealed record FrameBadgeKind(string Id, string Title, string About, bool ShownByDefault, int Priority);

public static class FrameBadges
{
    public const string Route = "route", Precision = "precision", Frame = "frame", Iterations = "iterations",
        AtCap = "at-cap", Undecided = "undecided", Drift = "drift", Model = "model", Info = "info";

    public const string HelpTopic = "status.badges";

    /// <summary>A warning stays in a narrow bar longer than anything else.</summary>
    public const int WarningPriority = 100;

    /// <summary>In the order the bar shows them.</summary>
    public static readonly IReadOnlyList<FrameBadgeKind> Kinds = new FrameBadgeKind[]
    {
        new(Route, "Route", "Where the last frame was calculated: on the GPU, on the CPU and why, or by the render cluster.", true, 70),
        new(Precision, "Precision", "The arithmetic of the last frame.", true, 60),
        new(Frame, "Frame", "How long the last frame took, and its size in pixels.", true, 50),
        new(Iterations, "Iterations", "Shown when the iterations are not the quality preset's own.", true, 40),
        new(AtCap, "At cap", "Pixels that used every iteration without escaping. They are drawn as inside the set; more iterations can show that some are not.", false, 20),
        new(Undecided, "Undecided", "Launches that reached no outcome.", true, 55),
        new(Drift, "Drift", "How far a conserved quantity moved between launch and outcome. The exact motion keeps it, so this is the integrator's error.", true, 45),
        new(Model, "Model", "What kind of model the system text is, worked out from the equations (a guide, not a proof).", true, 30),
        new(Info, "Info", "What the calculator measured or could not do in the last frame.", true, 35),
    };

    public static FrameBadgeKind KindOf(string id) => Kinds.First(k => k.Id == id);

    /// <summary>The median drift is over this many times the tolerance (as #2258: a per-step tolerance adds up).</summary>
    public const double DriftWarnFactor = UserSysDriftReadout.DriftWarnFactor;

    /// <summary>fp32 cannot meet a tolerance below its rounding, 2^-23.</summary>
    public const double SingleRounding = 1.1920929e-7;

    /// <summary>Longest text of the Info chip; the flyout has all of it.</summary>
    public const int InfoLength = 30;

    /// <summary>The badges of a finished frame, in the bar's order. <paramref name="physics"/>: the live User System's own.</summary>
    public static IReadOnlyList<FrameBadge> Of(RenderFrameInfo f, UserSystemBadgesViewModel? physics = null)
    {
        bool basins = f.FractalType == FractalType.UserSystemBasins && physics != null;
        bool system = basins || (f.FractalType == FractalType.UserSystemVolume && physics != null);
        var own = system ? OfUserSystem(physics!) : Array.Empty<FrameBadge>();
        FrameBadge? Own(string id) => own.FirstOrDefault(b => b.Id == id);
        var all = new[]
        {
            basins && !f.FromCluster ? Own(Route)! with { Label = RouteOf(f).Label } : RouteOf(f), PrecisionOf(f), FrameOf(f), IterationsOf(f), AtCapOf(f), UndecidedOf(f),
            basins ? Own(Drift) : DriftOf(f), Own(Model), InfoOf(f),
        };
        return all.Where(b => b != null).Select(b => b!).ToArray();
    }

    /// <summary>#2258 — Route, Model and Drift of the live User System (also in the Physics Lab's header).</summary>
    public static IReadOnlyList<FrameBadge> OfUserSystem(UserSystemBadgesViewModel vm)
    {
        const string topic = "physics.badges";
        var list = new List<FrameBadge> { new(Route, vm.RouteLabel, vm.RouteReasonText, vm.RouteDetail, HelpTopic: topic) };
        list.Add(new(Model, vm.ModelLabel, vm.ModelReason, vm.ProvenanceLabel, HelpTopic: topic));
        var d = vm.Drift;
        if (d.Label.Length > 0)
            list.Add(new(Drift, d.Label.StartsWith("drift ", StringComparison.Ordinal) ? d.Label[6..] : d.Label.Replace("⚠ drift ", ""), d.Detail,
                Level: d.State switch { UserSysDriftState.Warning => FrameBadgeLevel.Warning, UserSysDriftState.NotACheck => FrameBadgeLevel.Dim, _ => FrameBadgeLevel.Normal },
                HelpTopic: topic));
        return list;
    }

    // ── How it was drawn ──

    public static FrameBadge RouteOf(RenderFrameInfo f)
    {
        if (f.FromCluster) return new(Route, "Cluster", "The render cluster drew this frame in tiles.");
        var r = f.GpuRoute;
        if (r.State == GpuRouteState.Gpu)
            return new(Route, r.StatusTag!.Trim('[', ']'),   // names the card, shortened (#2196)
                string.IsNullOrWhiteSpace(r.Reason) ? "Calculated on the GPU." : $"Calculated on the GPU ({r.Reason}).", r.Detail ?? "");
        if (r.State == GpuRouteState.NotRequested)
            return new(Route, "CPU", "Calculated on the CPU. GPU compute is off for this type.", Level: FrameBadgeLevel.Dim);
        // A type without a GPU path is not a frame that fell back: no reason on the chip.
        bool none = r.Reason == "no GPU path";
        return new(Route, none || string.IsNullOrWhiteSpace(r.Reason) ? "CPU" : "CPU: " + r.Reason,
            none ? "Calculated on the CPU: this type has no GPU path." : $"GPU compute is on, but this frame was calculated on the CPU: {r.Reason}.",
            none ? "" : r.Detail ?? "", none ? FrameBadgeLevel.Dim : FrameBadgeLevel.Normal);
    }

    public static FrameBadge? PrecisionOf(RenderFrameInfo f)
    {
        if (f.FromCluster) return null;
        string? label = !string.IsNullOrEmpty(f.PrecisionLabel) ? f.PrecisionLabel : f.HighPrecisionActive ? "DD" : null;
        if (label == null) return null;
        double log = double.IsNaN(f.ZoomLog10) ? Math.Log10(f.Zoom) : f.ZoomLog10;
        // As the perf HUD's warning: the detail goes just before the estimate.
        bool deep = f.MaxUsefulZoomLog10 < double.PositiveInfinity && log > f.MaxUsefulZoomLog10 - 1;
        return deep
            ? new(Precision, label + " · detail limit", $"This centre shows no more detail past a zoom of about 1e{f.MaxUsefulZoomLog10:F0}. Move the centre onto some structure to go deeper.",
                ExplainPrecision(label), FrameBadgeLevel.Warning)
            : new(Precision, label, ExplainPrecision(label));
    }

    /// <summary>A calculator's arithmetic label in words, part by part.</summary>
    public static string ExplainPrecision(string label)
    {
        var said = new List<string>();
        foreach (string part in label.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string? s = part switch
            {
                "SP" => "SP: plain double precision, about 15 digits, every pixel on its own",
                "DD" => "DD: double-double, about 31 digits",
                "QD" => "QD: quad-double, about 62 digits",
                "OD" => "OD: octo-double, about 125 digits",
                "AP" => "AP: arbitrary precision",
                "PT" => "PT: perturbation. One reference orbit is calculated in high precision and each pixel follows its small difference from it",
                "LA" => "LA: linear approximation skips stretches of the orbit",
                "SA" => "SA: a series approximation skips the start of the orbit",
                "FX" => "FX: numbers with an extended exponent",
                "GPU" => "GPU: the generated GPU kernel",
                _ when part.StartsWith("HP", StringComparison.Ordinal) => part + ": every pixel is iterated in high precision",
                _ => null,
            };
            if (s != null) said.Add(s);
        }
        return said.Count == 0 ? label : string.Join(". ", said) + ".";
    }

    public static FrameBadge FrameOf(RenderFrameInfo f)
    {
        string time = f.ElapsedMs < 10_000 ? $"{f.ElapsedMs} ms" : (f.ElapsedMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s";
        return new(Frame, $"{time} · {f.Width}×{f.Height}" + (f.Approximate ? " · live" : ""),
            $"The last frame took {time} and is {f.Width} × {f.Height} pixels.",
            f.Approximate ? "It was drawn in cheaper arithmetic to stay responsive. A final frame follows when the view rests." : "");
    }

    public static FrameBadge? IterationsOf(RenderFrameInfo f)
        => f.IterLocked ? new(Iterations, "locked", $"The iterations are locked at {N(f.Iterations)} and do not follow the zoom. Unlock them in the toolbar.")
         : f.IterationsRaised > 0 ? new(Iterations, "raised to " + N(f.IterationsRaised),
             "The preset's iterations left part of the view solid, so this frame was drawn with more.", Level: FrameBadgeLevel.Dim)
         : null;

    // ── How far to trust it ──

    public static FrameBadge? AtCapOf(RenderFrameInfo f)
    {
        if (f.Trust is not { AtIterationCap: { } at, Pixels: > 0 } t) return null;
        // The rescue's own signs of a short cap (#1426): some of the frame at the cap, and many pixels escaping just before it.
        double late = (double)t.LateEscapes / t.Pixels;
        bool shortCap = at >= 0.002 * t.Pixels && at < t.Pixels && late >= 0.02;
        return new(AtCap, Share(at, t.Pixels), $"{N(at)} of {N(t.Pixels)} pixels used all {N(f.Iterations)} iterations without escaping.",
            shortCap ? $"{Share(t.LateEscapes, t.Pixels)} of the frame escaped only in the last half of the iterations, so more iterations would probably turn some of the inside into detail."
                     : "Inside the set that is expected.",
            shortCap ? FrameBadgeLevel.Warning : FrameBadgeLevel.Normal);
    }

    public static FrameBadge? UndecidedOf(RenderFrameInfo f)
    {
        if (f.Trust is not { Undecided: { } u and > 0, Pixels: > 0 } t) return null;
        long early = t.StepCap + t.StepCollapsed + t.NonFinite;
        var why = new StringBuilder();
        void Add(long n, string what) { if (n > 0) why.Append(why.Length > 0 ? " " : "").Append(N(n)).Append(' ').Append(what); }
        Add(t.StepCap, "ran out of steps before the time limit.");
        Add(t.StepCollapsed, "stopped where the step size collapsed (a singularity, or a tolerance this arithmetic cannot meet).");
        Add(t.NonFinite, "ended as a number that is not finite.");
        if (early == 0) why.Append("Each was followed to the limit. A longer limit can decide more of them; some never leave.");
        return new(Undecided, Share(u, t.Pixels), $"{N(u)} of {N(t.Pixels)} launches reached no outcome.", why.ToString(),
            early > 0 ? FrameBadgeLevel.Warning : FrameBadgeLevel.Normal);
    }

    public static FrameBadge? DriftOf(RenderFrameInfo f)
    {
        if (f.Trust is not { DriftOf: { } what, DriftCount: > 0 } t) return null;
        bool single = f.GpuRoute.Mode?.StartsWith("fp32", StringComparison.Ordinal) == true;
        double limit = DriftWarnFactor * Math.Max(double.IsNaN(t.Tolerance) ? 0 : t.Tolerance, single ? SingleRounding : 1e-15);
        bool warn = t.DriftMedian > limit;
        return new(Drift, $"{UserSysDriftReadout.Sci(t.DriftMedian)} median · {UserSysDriftReadout.Sci(t.DriftMax)} max",
            warn ? $"The {what} should be kept, but its median drift is over {UserSysDriftReadout.Sci(limit)}: lower the tolerance."
                 : $"The {what} is kept to {UserSysDriftReadout.Sci(t.DriftMedian)} for half of the launches or more.",
            $"Relative change of the {what} between launch and outcome, over {N(t.DriftCount)} launches"
            + (double.IsNaN(t.Tolerance) ? "." : $"; tolerance {UserSysDriftReadout.Sci(t.Tolerance)}" + (single ? ", drawn in fp32." : ".")),
            warn ? FrameBadgeLevel.Warning : FrameBadgeLevel.Normal);
    }

    // ── The type's own line ──

    public static FrameBadge? InfoOf(RenderFrameInfo f)
    {
        if (string.IsNullOrWhiteSpace(f.Readout)) return null;
        string line = f.Readout.ReplaceLineEndings(" ").Trim();
        return new(Info, line.Length <= InfoLength ? line : line[..(InfoLength - 1)].TrimEnd() + "…", f.Readout.Trim(),
            Level: f.ReadoutIsProblem ? FrameBadgeLevel.Warning : FrameBadgeLevel.Normal, TitleOverride: f.ReadoutIsProblem ? "Problem" : null);
    }

    // ── The bar ──

    /// <summary>Whether the bar shows <paramref name="b"/> (else it waits behind the "more" button): the user's choice,
    /// else the kind's default; a warning shows unless the user turned that badge off.</summary>
    public static bool InBar(FrameBadge b, StatusBadgePrefs prefs)
        => prefs.Shown.TryGetValue(b.Id, out bool on) ? on : b.Kind.ShownByDefault || b.IsWarning;

    public static int PriorityOf(FrameBadge b) => b.Kind.Priority + (b.IsWarning ? WarningPriority : 0);

    /// <summary>The status line's text: what the badges do not say. The parts that must survive a narrow bar come first.</summary>
    public static string StatusLine(RenderFrameInfo f, string? progress = null)
        => $"[{f.FractalType}]  zoom={FracturingFog.ViewState.ZoomLog.Format(f.Zoom, f.ZoomLog10)}  iter={f.Iterations}  "   // #1836
         + (progress == null ? "" : progress + "  ")
         + $"cx={f.CenterX:G12}  cy={f.CenterY:G12}";

    private static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>A share in percent; a small one never reads as 0, a large one never as 100.</summary>
    public static string Share(long part, long whole)
    {
        double p = 100.0 * part / Math.Max(1, whole);
        return part == 0 ? "0 %" : p < 0.1 ? "<0.1 %" : part < whole && p > 99.9 ? ">99.9 %" : p.ToString("0.#", CultureInfo.InvariantCulture) + " %";
    }
}
