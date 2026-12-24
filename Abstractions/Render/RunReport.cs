// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// RunReport.cs (#2235, Dynamical Systems Platform O2)
//
// What a render can say for itself, for the file beside a saved picture (NAME.report.json), the Reliability panel and
// the batch log: how it was integrated, on what, which launches stopped early and why, how far the conserved
// quantities moved, and, when it was asked for, a convergence check. The run manifest (#2236) is meant to carry it, so
// the JSON has a format name and a version. Engine/Imaging/RunReportBuilder.cs fills it.
//
// The convergence check compares three results for each launch it looks at: as drawn, traced again at a tighter
// tolerance, and traced with a second method (Engine/Imaging/ConvergenceCheck.cs). Shares measured on a sample are given
// with Wilson's 95 % interval (E. B. Wilson 1927, J. Amer. Statist. Assoc. 22, 209), which stays inside 0..1 and says
// something useful when nothing was found.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Models;

namespace FracturingFog.Render
{
    /// <summary>#2235 — how the trajectories were integrated.</summary>
    /// <param name="Method">The method's name.</param>
    /// <param name="Tolerance">Relative tolerance per step, or NaN for a fixed step.</param>
    /// <param name="FixedStep">The fixed step, or NaN.</param>
    /// <param name="StepBudget">Most steps a launch may take.</param>
    /// <param name="TimeLimit">Time after which a launch is undecided, or NaN when the limit is not a time.</param>
    public sealed record RunIntegrator(string Method, double Tolerance, double FixedStep, int StepBudget, double TimeLimit);

    /// <summary>#2235 — how far one kept quantity moved between launch and outcome.</summary>
    /// <param name="Of">What it is.</param>
    /// <param name="Launches">Launches it was measured on.</param>
    /// <param name="Median">Median relative drift.</param>
    /// <param name="Max">Largest relative drift.</param>
    /// <param name="Limit">Suspect past this (<see cref="TrustLimits.Drift"/>); NaN when the equations do not promise to keep it.</param>
    public sealed record RunDrift(string Of, long Launches, double Median, double Max, double Limit)
    {
        public bool Suspect => Median > Limit;
    }

    /// <summary>#2235 — see the file header. A null count: the type does not have it.</summary>
    public sealed record RunReport(string Fractal, int Width, int Height, double CenterX, double CenterY, double Zoom)
    {
        public const string Format = "fracturing-fog-run-report";
        public const int Version = 1;

        /// <summary>What the file beside NAME.png is called: NAME.report.json.</summary>
        public const string Suffix = ".report.json";

        public string? Program { get; init; }
        public string? Picture { get; init; }
        /// <summary>log10 of the zoom, for a view past the range of <see cref="Zoom"/>; else NaN.</summary>
        public double ZoomLog10 { get; init; } = double.NaN;
        public RunIntegrator? Integrator { get; init; }
        /// <summary>"GPU" or "CPU".</summary>
        public string Device { get; init; } = "CPU";
        public string? DeviceName { get; init; }
        /// <summary>Why a frame that asked for the GPU ran on the CPU, or which kernel it was.</summary>
        public string? RouteNote { get; init; }
        /// <summary>"fp32", "fp64" or a deep-zoom arithmetic's label; null when the type does not name it.</summary>
        public string? Precision { get; init; }
        public FrameTrust? Trust { get; init; }
        public IReadOnlyList<RunDrift> Drifts { get; init; } = Array.Empty<RunDrift>();
        public ConvergenceReport? Convergence { get; init; }

        /// <summary>What a reader of the picture should know, in plain words; empty when nothing stands out.</summary>
        public IReadOnlyList<string> Warnings()
        {
            var list = new List<string>();
            static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);
            if (Trust is { } t)
            {
                if (t.StepCap > 0) list.Add($"{N(t.StepCap)} launches ran out of steps before the time limit.");
                if (t.StepCollapsed > 0) list.Add($"{N(t.StepCollapsed)} launches stopped early: the step became too small, or could not be solved.");
                if (t.NonFinite > 0) list.Add($"{N(t.NonFinite)} launches ended as something that is not a finite number.");
            }
            foreach (var d in Drifts)
                if (d.Suspect) list.Add($"The {d.Of} should be kept, but half of the launches moved it by {ConvergenceReport.Sci(d.Median)} or more (limit {ConvergenceReport.Sci(d.Limit)}).");
            if (Convergence is { Verdict: ConvergenceVerdict.TooLoose } c) list.Add(c.Headline);
            return list;
        }

        /// <summary>The report in a few lines, for the panel and the batch log.</summary>
        public IReadOnlyList<string> Lines()
        {
            var lines = new List<string>();
            static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);
            string where = Device + (DeviceName is { Length: > 0 } d ? $" ({d})" : "") + (Precision is { Length: > 0 } p ? $", {p}" : "");
            lines.Add(Integrator is { } i ? $"{i.Method}, {(double.IsNaN(i.FixedStep) ? "tolerance " + ConvergenceReport.Sci(i.Tolerance) : "fixed step " + i.FixedStep.ToString("G6", CultureInfo.InvariantCulture))}; {where}" : where);
            if (Trust is { } t)
            {
                if (t.Undecided is { } u)
                {
                    var why = new List<string>();
                    if (t.StepCap > 0) why.Add($"{N(t.StepCap)} out of steps");
                    if (t.StepCollapsed > 0) why.Add($"{N(t.StepCollapsed)} stopped early");
                    if (t.NonFinite > 0) why.Add($"{N(t.NonFinite)} not finite");
                    lines.Add($"{N(t.Pixels)} launches, {N(u)} undecided{(why.Count > 0 ? " (" + string.Join(", ", why) + ")" : "")}");
                }
                else if (t.AtIterationCap is { } a) lines.Add($"{N(t.Pixels)} pixels, {N(a)} used every iteration");
            }
            foreach (var r in Drifts)
                lines.Add($"Drift of the {r.Of}: {ConvergenceReport.Sci(r.Median)} median, {ConvergenceReport.Sci(r.Max)} largest{(r.Suspect ? $" (suspect past {ConvergenceReport.Sci(r.Limit)})" : "")}");
            if (Convergence != null) lines.AddRange(Convergence.Lines());
            return lines;
        }
    }

    /// <summary>#2235 — what the convergence check found.</summary>
    public enum ConvergenceVerdict
    {
        /// <summary>Not measured (<see cref="ConvergenceReport.Why"/>).</summary>
        None,
        /// <summary>No launch it looked at changed.</summary>
        Converged,
        /// <summary>Some changed, nearly all of them next to another outcome.</summary>
        BoundaryOnly,
        /// <summary>Launches inside one outcome's area changed, or many altogether: the settings are too loose.</summary>
        TooLoose,
    }

    /// <summary>#2235 — the launches looked at, three results each. "Changed": both accurate traces agree on an outcome that is
    /// not the one drawn. "Unsettled": the two accurate traces do not agree, so double precision cannot say. "Boundary": the
    /// drawn picture has another outcome in one of the 8 pixels around it.</summary>
    /// <param name="Full">Every launch of the picture was checked, not a sample.</param>
    /// <param name="Checked">Launches checked.</param>
    /// <param name="Boundary">Those next to another outcome.</param>
    /// <param name="TighterDiffers">Drawn differently from the tighter trace.</param>
    /// <param name="SecondDiffers">Drawn differently from the second method's trace.</param>
    /// <param name="Tolerance">The tolerance drawn with; NaN for a fixed step.</param>
    /// <param name="CheckTolerance">The tolerance of the two accurate traces.</param>
    /// <param name="Seconds">What the check took.</param>
    public sealed record ConvergenceReport(bool Full, int Checked, int Boundary, int Changed, int ChangedBoundary,
        int Unsettled, int UnsettledBoundary, int TighterDiffers, int SecondDiffers,
        double Tolerance, double CheckTolerance, string Method, string CheckMethod, string SecondMethod, double Seconds)
    {
        /// <summary>The launches a sample aims at. 2,000 bound a share that is really zero below 0.2 %, at a small part of
        /// a frame's cost.</summary>
        public const int DefaultSample = 2000;

        /// <summary>Changed launches inside an area count as "too loose" past this share of the inside launches (and at least
        /// <see cref="LooseInsideCount"/> of them); FF's own choice.</summary>
        public const double LooseInside = 0.002;
        public const int LooseInsideCount = 3;

        /// <summary>So does a changed share that is above this for certain (the interval's lower end); FF's own choice.</summary>
        public const double LooseShare = 0.01;

        /// <summary>Why nothing was measured, or null.</summary>
        public string? Why { get; init; }

        /// <summary>Drawn on ("GPU fp32"), when the outcomes compared were not a CPU trace in double.</summary>
        public string? DrawnOn { get; init; }

        public static ConvergenceReport None(string why)
            => new(false, 0, 0, 0, 0, 0, 0, 0, 0, double.NaN, double.NaN, "", "", "", 0) { Why = why };

        /// <summary>The views it applies to: one trajectory per pixel, integrated step by step. (A discrete map, which has no
        /// steps to converge, is told so when asked.)</summary>
        public static bool Has(FractalType t, FractalParameters p)
            => t is FractalType.BlackHoleShadow || (LyapunovReport.Has(t, p) && BasinFieldFamilies.Has(t, p));

        public int Inside => Checked - Boundary;
        public int ChangedInside => Changed - ChangedBoundary;
        public double ChangedShare => Checked == 0 ? double.NaN : (double)Changed / Checked;

        /// <summary>The 95 % interval of the changed share over the whole picture (the share itself when every launch was checked).</summary>
        public (double Low, double High) ChangedInterval => Full ? (ChangedShare, ChangedShare) : Wilson(Changed, Checked);

        public ConvergenceVerdict Verdict
            => Why != null || Checked == 0 ? ConvergenceVerdict.None
             : (ChangedInside >= LooseInsideCount && ChangedInside > LooseInside * Inside) || ChangedInterval.Low > LooseShare ? ConvergenceVerdict.TooLoose
             : Changed + Unsettled > 0 ? ConvergenceVerdict.BoundaryOnly : ConvergenceVerdict.Converged;

        /// <summary>One sentence.</summary>
        public string Headline => Verdict switch
        {
            ConvergenceVerdict.None => Why ?? "There were no launches to check.",
            ConvergenceVerdict.Converged => "Converged: no launch it checked changes its outcome when traced more accurately.",
            ConvergenceVerdict.BoundaryOnly => Changed == 0
                ? "Converged: no launch is drawn wrongly, though the most sensitive ones cannot be settled."
                : ChangedInside == 0 ? "Converged away from the boundaries: only launches next to another outcome change when traced more accurately."
                : "Converged for nearly all launches: few change away from the boundaries when traced more accurately.",
            _ => $"Not converged: {Percent(ChangedShare)} of the launches change their outcome when traced more accurately. "
                 + (double.IsNaN(Tolerance) ? "Take a shorter step." : "Lower the tolerance."),
        };

        /// <summary>The figures in a few lines.</summary>
        public IReadOnlyList<string> Lines()
        {
            if (Verdict == ConvergenceVerdict.None) return new[] { "Convergence: " + Headline };
            static string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);
            var (lo, hi) = ChangedInterval;
            var lines = new List<string>
            {
                Headline,
                $"Checked {(Full ? "all" : "a sample of")} {N(Checked)} launches, {N(Boundary)} of them next to another outcome{(DrawnOn is { Length: > 0 } on ? $"; drawn on the {on}" : "")}",
                $"Changed: {N(Changed)} ({Percent(ChangedShare)}{(Full ? "" : $"; {Percent(lo)} to {Percent(hi)} of the picture, 95 %")}), {N(ChangedInside)} away from a boundary",
            };
            if (Unsettled > 0) lines.Add($"Unsettled: {N(Unsettled)} ({Percent((double)Unsettled / Checked)}), {N(Unsettled - UnsettledBoundary)} away from a boundary: two accurate methods disagree on them");
            lines.Add($"Compared with {CheckMethod} and {SecondMethod}, both at tolerance {Sci(CheckTolerance)} ({Seconds.ToString("0.0", CultureInfo.InvariantCulture)} s)");
            return lines;
        }

        /// <summary>Wilson's 95 % interval for a share of <paramref name="k"/> in <paramref name="n"/>:
        /// (p + z²/2n ± z/2n · √(4n p(1 − p) + z²)) / (1 + z²/n).</summary>
        public static (double Low, double High) Wilson(int k, int n)
        {
            if (n <= 0) return (0, 1);
            const double z = 1.959963984540054;
            double p = (double)k / n, zz = z * z, half = z / (2.0 * n) * Math.Sqrt(4.0 * n * p * (1.0 - p) + zz), mid = p + zz / (2.0 * n), by = 1.0 + zz / n;
            return (k == 0 ? 0.0 : (mid - half) / by, k == n ? 1.0 : (mid + half) / by);
        }

        /// <summary>A share as a percentage with about two digits.</summary>
        public static string Percent(double share)
            => double.IsNaN(share) ? "n/a" : share == 0 ? "0 %"
             : (100.0 * share).ToString(share >= 0.1 ? "0" : share >= 0.01 ? "0.0" : share >= 0.001 ? "0.00" : "0.000", CultureInfo.InvariantCulture) + " %";

        internal static string Sci(double v) => double.IsNaN(v) ? "n/a" : v == 0 ? "0" : v.ToString("0.0e+0", CultureInfo.InvariantCulture);
    }

    /// <summary>#2235 — what the Reliability panel asks the host for. The host sets these at startup; without one they are null.</summary>
    public static class RunDiagnostics
    {
        /// <summary>The report of the frame on screen, or null before there is one.</summary>
        public static Func<RunReport?>? Current { get; set; }

        /// <summary>The report of the frame just shown (null: it has none). Raised on the frame's thread.</summary>
        public static event Action<RunReport?>? Published;

        public static void Publish(RunReport? report) => Published?.Invoke(report);

        /// <summary>Check the view on screen, off the UI thread.</summary>
        public static Func<IProgress<string>, CancellationToken, Task<ConvergenceReport>>? Check { get; set; }
    }
}
