// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2235 — the convergence check and the run report. Independent references:
//   • a harmonic oscillator whose fate is the sign of q at a fixed time has an exact solution, so the launches a loose
//     tolerance (or a long fixed step) draws wrongly are known without tracing anything: the check must find exactly those;
//   • Wilson's interval is defined by |p - k/n| = z sqrt(p(1 - p)/n) at both ends;
//   • the report's counts are taken again here from the calculator's own buffers.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog;
using FracturingFog.Calculators;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Scattering;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2235ConvergenceTests
{
    private readonly ITestOutputHelper _out;
    public S2235ConvergenceTests(ITestOutputHelper o) => _out = o;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PosterRequest View(FractalType t, FractalParameters p, double x, double y, double zoom, int w, int h)
        => new()
        {
            FractalType = t, Width = w, Height = h, CenterX = x, CenterY = y, Zoom = zoom, MaxIterations = 256,
            ColorMap = new HsvPalette(), FractalParameters = p, Quality = QualityPreset.FromName("Standard"),
        };

    // Fate = the sign of q(T); exactly q(T) = q0 cos T + p0 sin T.
    private const string Oscillator = "state q p\nq' = p\np' = -q\nclassify q > 0 ? 1 : 0";

    private static PosterRequest Oscillation(string method, double tolerance, double time, int w = 60, int h = 44)
        => View(FractalType.UserSystemBasins, new FractalParameters
        {
            UserSysText = Oscillator + method, UserSysMaxTime = time, UserSysTolerance = tolerance, UserSysMaxStep = 10, UserSysStepBudget = 1_000_000,
        }, 0.013, 0.007, 1, w, h);

    private static int[] Exact(PosterRequest r, double time)
    {
        var o = new int[r.Width * r.Height];
        for (int i = 0; i < o.Length; i++)
        {
            var (q, p) = UserSystemCalculator.PlaneAt(i % r.Width + 0.5, i / r.Width + 0.5, r.Width, r.Height, r.CenterX, r.CenterY, r.Zoom);
            o[i] = q * Math.Cos(time) + p * Math.Sin(time) > 0 ? 1 : 0;
        }
        return o;
    }

    private static (int[] Outcomes, RunReport Report) Draw(PosterRequest r)
    {
        var capture = new RunReportCapture();
        PosterRenderer.RenderToPixels(r with { RunCapture = capture }, Ct, out _, out _);
        return (capture.Outcomes!, capture.Report!);
    }

    [Theory]
    [InlineData("", 1e-3, 300)]
    [InlineData("\nmethod verlet step 0.2", 1e-8, 60)]
    [InlineData("\nmethod midpoint step 0.15", 1e-8, 60)]
    public void The_Check_Finds_Exactly_The_Launches_Drawn_Wrongly(string method, double tolerance, double time)
    {
        var r = Oscillation(method, tolerance, time);
        var exact = Exact(r, time);
        var (drawn, _) = Draw(r);
        int wrong = Enumerable.Range(0, exact.Length).Count(i => drawn[i] != exact[i]);
        var c = ConvergenceCheck.Run(r, sample: 0, drawn, ct: Ct);
        _out.WriteLine(string.Join('\n', c.Lines()));
        Assert.True(wrong > 40, $"{wrong} pixels drawn wrongly");
        Assert.True(c.Full);
        Assert.Equal(exact.Length, c.Checked);
        Assert.Equal((wrong, 0), (c.Changed, c.Unsettled));
        Assert.Equal((wrong, wrong), (c.TighterDiffers, c.SecondDiffers));
        // The boundary is one line through the picture's middle: a wedge beside it is wrong, not the line alone.
        Assert.Equal(ConvergenceVerdict.TooLoose, c.Verdict);
        Assert.Contains(method.Length > 0 ? "Take a shorter step." : "Lower the tolerance.", c.Headline);
        Assert.Equal(method.Length > 0, double.IsNaN(c.Tolerance));
        Assert.Equal(exact.Length, c.Boundary + c.Inside);
        // Next to another outcome, counted here.
        int near = 0;
        for (int i = 0; i < drawn.Length; i++)
            near += Enumerable.Range(0, 9).Any(k => i % r.Width + k % 3 - 1 is var x && i / r.Width + k / 3 - 1 is var y
                && x >= 0 && y >= 0 && x < r.Width && y < r.Height && drawn[y * r.Width + x] != drawn[i]) ? 1 : 0;
        Assert.Equal(near, c.Boundary);
    }

    [Fact]
    public void A_Tight_Run_Is_Called_Converged()
    {
        var r = Oscillation("", 1e-9, 40);
        Assert.Equal(Exact(r, 40), Draw(r).Outcomes);
        var c = ConvergenceCheck.Run(r, sample: 0, ct: Ct);
        Assert.Equal((ConvergenceVerdict.Converged, 0, 0), (c.Verdict, c.Changed, c.Unsettled));
        Assert.StartsWith("Converged", c.Headline);
        Assert.Null(c.DrawnOn);
    }

    [Fact]
    public void A_Sample_Estimates_The_Whole_Picture()
    {
        var r = Oscillation("\nmethod verlet step 0.2", 1e-8, 60, 160, 118);   // 0.1 rad late: a wedge of wrong pixels
        var full = ConvergenceCheck.Run(r, sample: 0, ct: Ct);
        var part = ConvergenceCheck.Run(r, sample: 800, ct: Ct);
        Assert.InRange(part.Checked, 760, 850);
        Assert.InRange(full.ChangedShare, 0.01, 0.2);
        Assert.False(part.Full);
        var (lo, hi) = part.ChangedInterval;
        _out.WriteLine($"full {full.ChangedShare:P2}, sample {part.ChangedShare:P2} ({lo:P2} to {hi:P2})");
        Assert.InRange(full.ChangedShare, lo, hi);
        Assert.InRange((double)full.Boundary / full.Checked, ConvergenceReport.Wilson(part.Boundary, part.Checked).Low, ConvergenceReport.Wilson(part.Boundary, part.Checked).High);
        Assert.Equal(part with { Seconds = 0 }, ConvergenceCheck.Run(r, sample: 800, ct: Ct) with { Seconds = 0 });   // the same view, the same answer
    }

    [Theory]
    [InlineData(1920, 1080, 2000)]
    [InlineData(100, 700, 500)]
    [InlineData(7, 5, 30)]
    public void The_Sample_Covers_The_Picture_Evenly(int w, int h, int count)
    {
        var m = ConvergenceCheck.Sample(w, h, count);
        int n = m.Count(b => b != 0);
        Assert.InRange(n, count * 0.9, Math.Min(w * h, count * 1.12 + 3));
        if (count < 100) return;
        for (int q = 0; q < 4; q++)   // each quarter has a quarter of it
        {
            int k = Enumerable.Range(0, w * h).Count(i => m[i] != 0 && (i % w >= w / 2 ? 1 : 0) + (i / w >= h / 2 ? 2 : 0) == q);
            Assert.InRange(k, n * 0.2, n * 0.3);
        }
    }

    [Theory]
    [InlineData(3, 2000)]
    [InlineData(250, 1000)]
    [InlineData(1, 1)]
    [InlineData(0, 2000)]
    [InlineData(40, 40)]
    public void Wilsons_Interval_Is_Where_The_Normal_Test_Just_Passes(int k, int n)
    {
        var (lo, hi) = ConvergenceReport.Wilson(k, n);
        double share = (double)k / n;
        Assert.True(0 <= lo && lo <= share && share <= hi && hi <= 1);
        foreach (double p in new[] { lo, hi })
            if (p > 0 && p < 1) Assert.Equal(1.959963984540054, Math.Abs(p - share) / Math.Sqrt(p * (1 - p) / n), 1e-9);
        if (k == 0) Assert.InRange(hi, 0.0018, 0.002);   // nothing found in 2,000: under 0.2 %
    }

    public static TheoryData<FractalType> Families => new()
    {
        FractalType.ThreeBodyBasins, FractalType.SpinningBinaryBasins, FractalType.MixmasterBasins, FractalType.MagnetisedBlackHole,
        FractalType.BlackHoleRingOrbits, FractalType.UserPotentialBasins, FractalType.UserHamiltonianBasins,
        FractalType.HenonHeilesBasins, FractalType.UserSystemBasins, FractalType.BlackHoleShadow,
    };

    private static PosterRequest Home(FractalType type, int w, int h)
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.First(r => r.FractalType == type && (type != FractalType.ThreeBodyBasins || r.Name.Contains("Fates") || !r.Name.Contains("Lagrange")));
        var p = new FractalParameters();
        region.Params?.ApplyTo(p);
        if (type == FractalType.BlackHoleRingOrbits) { p.BhRingView = BlackHoleRingView.Fates; p.BhRingFateTime = 500; }
        if (type == FractalType.ThreeBodyBasins) p.ThreeBodyView = ThreeBodyView.Fates;
        var l = p.Lighting; l.UseGpuRender = false; p.Lighting = l;
        return View(type, p, region.CenterX, region.CenterY, region.Zoom, w, h);
    }

    /// <summary>Every family: two methods built on nothing in common give the same outcomes away from the boundaries, a sample
    /// traced on its own equals the same launches of the drawn picture, and the report names the run.</summary>
    [Theory]
    [MemberData(nameof(Families))]
    public void Every_Family_Can_Be_Checked(FractalType type)
    {
        var r = Home(type, 36, 24);
        Assert.True(ConvergenceReport.Has(type, r.FractalParameters!));
        var (drawn, report) = Draw(r);
        var given = ConvergenceCheck.Run(r, 150, drawn, ct: Ct);
        var alone = ConvergenceCheck.Run(r, 150, ct: Ct);
        _out.WriteLine($"{type}: {string.Join("\n  ", given.Lines())}\n  {string.Join("\n  ", report.Lines())}");
        Assert.Null(given.Why);
        Assert.True(given.Checked > 30, $"{given.Checked} launches");
        Assert.Equal(given with { Seconds = 0 }, alone with { Seconds = 0 });
        Assert.InRange(given.Unsettled - given.UnsettledBoundary, 0, given.Checked / 50);   // chaotic motion only
        Assert.NotEqual(given.CheckMethod, given.SecondMethod);
        if (type != FractalType.BlackHoleShadow) Assert.Equal(("CPU", "fp64", "Dormand-Prince 5(4)"), (report.Device, report.Precision, report.Integrator!.Method));
        Assert.Equal(drawn.Count(o => o >= -1), report.Trust!.Pixels);
        Assert.Equal(drawn.Count(o => o == -1), report.Trust.Undecided);
        Assert.Equal(IntegrationCheck.None, r.FractalParameters!.IntegrationCheck);   // the view's own settings are untouched
    }

    [Fact]
    public void A_Chaotic_View_At_A_Loose_Tolerance_Is_Flagged()
    {
        var r = Home(FractalType.HenonHeilesBasins, 96, 64);
        r.FractalParameters!.HenonHeilesTolerance = 1e-3;
        var loose = ConvergenceCheck.Run(r, 0, ct: Ct);
        r.FractalParameters.HenonHeilesTolerance = 1e-10;
        var tight = ConvergenceCheck.Run(r, 0, ct: Ct);
        _out.WriteLine(string.Join('\n', loose.Lines().Concat(tight.Lines())));
        Assert.Equal(ConvergenceVerdict.TooLoose, loose.Verdict);
        Assert.NotEqual(ConvergenceVerdict.TooLoose, tight.Verdict);
        Assert.True(loose.Changed > 10 * Math.Max(1, tight.Changed));
        Assert.Contains(loose.Headline, (Draw(r).Report with { Convergence = loose }).Warnings());
    }

    [Fact]
    public void What_Cannot_Be_Checked_Says_So()
    {
        Assert.False(ConvergenceReport.Has(FractalType.Mandelbrot, new FractalParameters()));
        Assert.False(ConvergenceReport.Has(FractalType.Newton, new FractalParameters()));
        Assert.False(ConvergenceReport.Has(FractalType.ThreeBodyBasins, new FractalParameters { ThreeBodyView = ThreeBodyView.LagrangeBasins }));
        Assert.False(ConvergenceReport.Has(FractalType.BlackHoleRingOrbits, new FractalParameters { BhRingView = BlackHoleRingView.Section }));
        var no = ConvergenceCheck.Run(View(FractalType.Mandelbrot, new FractalParameters(), 0, 0, 1, 16, 16), ct: Ct);
        Assert.Equal(ConvergenceVerdict.None, no.Verdict);
        var map = ConvergenceCheck.Run(View(FractalType.UserSystemBasins, new FractalParameters { UserSysText = "state x y\nx -> y\ny -> x\nclassify x > y ? 1 : 0" }, 0, 0, 1, 16, 16), ct: Ct);
        Assert.Contains("a map has no steps", map.Headline);
        Assert.Single(map.Lines());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => ConvergenceCheck.Run(Oscillation("", 1e-6, 300), ct: cts.Token));
    }

    [Fact]
    public void The_Check_Leaves_The_Live_Views_Readouts_Alone()
    {
        int published = 0;
        void Count(UserSystemFrameReport _) => Interlocked.Increment(ref published);
        UserSystemFrameReport.Published += Count;
        try { ConvergenceCheck.Run(Oscillation("", 1e-6, 20), 100, ct: Ct); }
        finally { UserSystemFrameReport.Published -= Count; }
        Assert.Equal(0, published);
        Assert.False(UserSystemRenderProgress.Running);
    }

    // ── The run report ────────────────────────────────────────────────────

    [Fact]
    public void The_Report_Is_The_Frames_Own_Numbers_As_Json()
    {
        var r = Oscillation("\nenergy = (q^2 + p^2)/2", 1e-6, 50);
        var c = (UserSystemCalculator)PosterRenderer.BuildCaptureCalculator(r)!;
        c.Calculate(Ct);
        var report = RunReportBuilder.Of(c, r, r.Width, r.Height) with { Convergence = ConvergenceCheck.Run(r, 0, ct: Ct), Picture = "a.png" };
        using var doc = JsonDocument.Parse(RunReportBuilder.Json(report));
        var j = doc.RootElement;
        Assert.Equal((RunReport.Format, 1), (j.GetProperty("format").GetString(), j.GetProperty("version").GetInt32()));
        Assert.Equal((r.Width, r.Height, "a.png"), (j.GetProperty("width").GetInt32(), j.GetProperty("height").GetInt32(), j.GetProperty("picture").GetString()));
        Assert.Equal((1e-6, 50.0), (j.GetProperty("integrator").GetProperty("tolerance").GetDouble(), j.GetProperty("integrator").GetProperty("timeLimit").GetDouble()));
        Assert.Equal(JsonValueKind.Null, j.GetProperty("integrator").GetProperty("fixedStep").ValueKind);
        Assert.Equal(c.GateBuffer.Count(g => g >= -1), j.GetProperty("launches").GetInt32());
        Assert.Equal(c.GateBuffer.Count(g => g == -1), j.GetProperty("undecided").GetInt32());
        var drift = Assert.Single(j.GetProperty("drift").EnumerateArray());
        Assert.Equal("energy", drift.GetProperty("of").GetString());
        Assert.Equal((double)c.DriftBuffer.Max(), drift.GetProperty("max").GetDouble(), 1e-12);
        Assert.Equal(1e-6 * TrustLimits.DriftFactor, drift.GetProperty("limit").GetDouble(), 1e-12);
        Assert.Equal("fp64", j.GetProperty("route").GetProperty("precision").GetString());
        Assert.Equal(report.Convergence!.Checked, j.GetProperty("convergence").GetProperty("checked").GetInt32());
        Assert.StartsWith("Fracturing Fog", j.GetProperty("program").GetString());
    }

    [Fact]
    public void A_Budget_Too_Small_Is_In_The_Report_And_Its_Warnings()
    {
        var r = Oscillation("", 1e-8, 5000);
        r.FractalParameters!.UserSysStepBudget = 1000;
        var (drawn, report) = Draw(r);
        Assert.Equal(drawn.Length, report.Trust!.StepCap);
        Assert.Contains(report.Warnings(), w => w.Contains("ran out of steps"));
        Assert.Contains(report.Lines(), l => l.Contains("out of steps"));
    }

    [Fact]
    public void A_Fixed_Step_Is_Reported_As_One_With_A_Drift_Limit_Of_Its_Own()
    {
        var (_, fine) = Draw(Oscillation("\nenergy = (q^2 + p^2)/2\nmethod verlet step 0.05", 1e-8, 100));
        Assert.Equal(0.05, fine.Integrator!.FixedStep);
        Assert.True(double.IsNaN(fine.Integrator.Tolerance));
        var d = Assert.Single(fine.Drifts);
        Assert.Equal(TrustLimits.FixedStepDrift, d.Limit);
        // Its energy error is of the order of the step squared (0.05^2 / 4 at most here), far over 1000 x the unused tolerance.
        Assert.InRange(d.Max, 1e-5, 0.05 * 0.05 / 2);
        Assert.Empty(fine.Warnings());
        var (_, coarse) = Draw(Oscillation("\nenergy = (q^2 + p^2)/2\nmethod verlet step 0.9", 1e-8, 101.5));
        Assert.Contains(coarse.Warnings(), w => w.Contains("energy"));
        var (_, map) = Draw(View(FractalType.UserSystemBasins, new FractalParameters { UserSysText = "state x y\nx -> y\ny -> x\nclassify x > y ? 1 : 0" }, 0, 0, 1, 16, 16));
        Assert.Null(map.Integrator);
    }

    [Fact]
    public void The_File_Lies_Beside_The_Picture_And_Other_Types_Have_One_When_Asked()
    {
        Assert.Equal(Path.Combine("a", "b.c.report.json"), RunReportBuilder.PathFor(Path.Combine("a", "b.c.png")));
        Assert.True(RunReportBuilder.ByDefault(FractalType.HenonHeilesBasins, new FractalParameters()));
        Assert.False(RunReportBuilder.ByDefault(FractalType.Mandelbrot, new FractalParameters()));
        var (_, m) = (0, new RunReportCapture());
        PosterRenderer.RenderToPixels(View(FractalType.Mandelbrot, new FractalParameters(), -0.5, 0, 1, 48, 32) with { RunCapture = m }, Ct, out _, out _);
        Assert.Null(m.Report!.Integrator);
        Assert.Null(m.Outcomes);
        using var doc = JsonDocument.Parse(RunReportBuilder.Json(m.Report));
        Assert.Equal(48 * 32, doc.RootElement.GetProperty("pixels").GetInt32());
        Assert.True(doc.RootElement.GetProperty("atIterationCap").GetInt32() > 0);
    }
}
