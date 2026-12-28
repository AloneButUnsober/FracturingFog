// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2272 — status-bar badges for every fractal type, and the per-pixel trust flags behind them (F-C).
//
// Independent checks:
//  - the drift of a harmonic oscillator is recomputed here from the traced end state and an energy written in
//    the test; loosening the tolerance must raise it;
//  - the trust counts equal counts taken here from the outcome, step and iteration buffers;
//  - solid blocks (filled pixels) give the same undecided flags as tracing every pixel;
//  - every calculator with a status text states whether it is an arithmetic or a readout, so none can be
//    left out of the bar again.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using FracturingFog;
using FracturingFog.Abstractions;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2272TrustFieldTests
{
    private const int W = 32, H = 20;

    private static System.Threading.CancellationToken Ct => TestContext.Current.CancellationToken;

    private static T View<T>(T c, FractalParameters p, double cx, double cy, double zoom) where T : IFractalCalculator
    {
        c.GetType().GetProperty("FractalParameters")?.SetValue(c, p);
        c.CenterX = cx; c.CenterY = cy; c.Zoom = zoom;
        c.ColorMap = new HsvPalette();
        return c;
    }

    private static UserPotentialCalculator Harmonic(double tolerance)
        => View(new UserPotentialCalculator(W, H), new FractalParameters
        {
            UserPotentialSource = "0.5*(x^2+y^2)", UserPotentialExitIf = "", UserPotentialEnergy = 0.5, UserPotentialExitRadius = 1000,
            UserPotentialMaxTime = 50, UserPotentialTolerance = tolerance, UserPotentialMaxStep = 10,
        }, 0, 0, 1.2);

    [Fact]
    public void The_Drift_Is_The_Energy_Error_Of_The_Traced_End_State()
    {
        var c = Harmonic(1e-6);
        c.Calculate(Ct);
        var scene = UserPotentialScene.Build(c.FractalParameters);
        Span<double> s = stackalloc double[4];
        int launches = 0;
        for (int i = 0; i < W * H; i++)
        {
            var (a, b) = UserPotentialCalculator.PlaneAt(i % W + 0.5, i / W + 0.5, W, H, 0, 0, 1.2);
            // Allowed region of V = r^2 / 2 at E = 1/2: the unit disc.
            Assert.Equal(a * a + b * b <= 1, (c.Trust!.Flags[i] & TrustFlag.NotALaunch) == 0);
            if (a * a + b * b > 1) { Assert.True(float.IsNaN(c.Trust.Drift[i])); continue; }
            launches++;
            Assert.True(scene.Trace(a, b, s).Valid);
            double e = 0.5 * (s[0] * s[0] + s[1] * s[1] + s[2] * s[2] + s[3] * s[3]);
            Assert.Equal(Math.Abs(e - 0.5) / 0.5, c.Trust.Drift[i], 1e-9);
            Assert.Equal(TrustFlag.Undecided, c.Trust.Flags[i]);   // a closed well: followed to the time limit
        }
        var t = c.Trust!.Count();
        Assert.Equal(launches, t.Pixels);
        Assert.Equal((long?)launches, t.Undecided);
        Assert.Equal((0L, 0L, 0L), (t.StepCap, t.StepCollapsed, t.NonFinite));
        Assert.Equal("energy", t.DriftOf);
    }

    [Fact]
    public void A_Looser_Tolerance_Raises_The_Drift()
    {
        var medians = new List<double>();
        foreach (double tol in new[] { 1e-10, 1e-7, 1e-4 })
        {
            var c = Harmonic(tol);
            c.Calculate(Ct);
            var t = c.Trust!.Count();
            Assert.Equal(tol, t.Tolerance);
            medians.Add(t.DriftMedian);
        }
        Assert.True(medians[0] * 50 < medians[1] && medians[1] * 50 < medians[2], string.Join(" ", medians));
    }

    public static IEnumerable<object[]> Families() => new[]
    {
        new object[] { "HenonHeiles", FractalType.HenonHeilesBasins, "energy" },
        new object[] { "ThreeBody", FractalType.ThreeBodyBasins, "Jacobi constant" },
        new object[] { "SpinningBinary", FractalType.SpinningBinaryBasins, "" },
        new object[] { "Mixmaster", FractalType.MixmasterBasins, "" },
        new object[] { "MagnetisedBlackHole", FractalType.MagnetisedBlackHole, "Hamiltonian" },
        new object[] { "BlackHoleRing", FractalType.BlackHoleRingOrbits, "4-velocity norm" },
        new object[] { "UserPotential", FractalType.UserPotentialBasins, "energy" },
        new object[] { "UserHamiltonian", FractalType.UserHamiltonianBasins, "energy" },
    };

    private static (IFractalCalculator Calc, FractalParameters P) Family(string name, FractalType type)
    {
        var p = new FractalParameters();
        var r = FractalRegionLibrary.Instance.BuiltIns.First(x => x.FractalType == type
            && Name(x) && (type != FractalType.BlackHoleRingOrbits || Fates(x)));
        r.ApplyFamilyParams(p);
        var c = (IFractalCalculator)Activator.CreateInstance(typeof(HenonHeilesCalculator).Assembly.GetType($"FracturingFog.{name}Calculator")
            ?? typeof(HenonHeilesCalculator).Assembly.GetTypes().Single(t => t.Name == name + "Calculator"), W, H)!;
        return (View(c, p, r.CenterX, r.CenterY, r.Zoom), p);
        static bool Fates(FractalRegion x) { var q = new FractalParameters(); x.ApplyFamilyParams(q); return q.BhRingView == BlackHoleRingView.Fates; }
        static bool Name(FractalRegion x) { var q = new FractalParameters(); x.ApplyFamilyParams(q); return q.ThreeBodyView != ThreeBodyView.LagrangeBasins; }
    }

    [Theory]
    [MemberData(nameof(Families))]
    public void Every_Trajectory_Family_Counts_Its_Undecided_Launches_And_Drift(string name, FractalType type, string conserved)
    {
        var (c, p) = Family(name, type);
        c.Calculate(Ct);
        var t = ((ITrustSource)c).Trust!.Count();
        var o = BasinFieldPass.OutcomesOf(c, type, p)!.Value.Outcomes;
        Assert.Equal(o.LongCount(k => k >= -1), t.Pixels);
        Assert.Equal((long?)o.LongCount(k => k == -1), t.Undecided);
        Assert.True(t.StepCap + t.StepCollapsed + t.NonFinite <= t.Undecided);
        Assert.Equal(conserved.Length == 0 ? null : conserved, t.DriftOf);
        if (conserved.Length == 0) { Assert.Equal(0, t.DriftCount); return; }
        Assert.Equal(t.Pixels, t.DriftCount);
        // The built-in scenes integrate at tight tolerances: half of the launches keep it far better than the warning.
        Assert.InRange(t.DriftMedian, 0, 1000 * t.Tolerance);
        Assert.DoesNotContain(FrameBadges.Of(Info(type) with { Trust = t }), b => b.Id == FrameBadges.Drift && b.IsWarning);
    }

    internal static RenderFrameInfo Info(FractalType type) => new(0.25, -0.5, 2, 500, 38, 640, 360, false, false, type);

    [Fact]
    public void Solid_Blocks_Give_The_Same_Flags_As_Tracing_Every_Pixel()
    {
        TrustFlag[] Flags(bool solid, out long filled)
        {
            var p = new FractalParameters { HenonHeilesSolidBlocks = solid, HenonHeilesEnergy = 0.3 };
            PhysicsColouringCapabilities.MakeOutcomesFlat(FractalType.HenonHeilesBasins, p);
            var c = View(new HenonHeilesCalculator(96, 64), p, 0, 0, 1);
            c.Calculate(Ct);
            filled = c.LastSolidFilled;
            // A filled launch was not traced: no drift.
            long untraced = Enumerable.Range(0, 96 * 64).LongCount(i => c.Trust!.Flags[i] != TrustFlag.NotALaunch && float.IsNegative(c.Trust.Drift[i]));
            if (solid) Assert.InRange(untraced, 1, filled); else Assert.Equal(0, untraced);
            return (TrustFlag[])c.Trust!.Flags.Clone();
        }
        var full = Flags(false, out long none);
        var solid = Flags(true, out long filled);
        Assert.Equal(0, none);
        Assert.True(filled > 0);
        Assert.Equal(full, solid);
    }

    [Fact]
    public void A_User_System_Flags_The_Step_Cap_And_Agrees_With_Its_Report()
    {
        var p = new FractalParameters
        {
            UserSysText = "state x v\nx' = v\nv' = -x\nenergy = 0.5*(x^2+v^2)\nexit if x > 1.5",
            UserSysMaxTime = 100000, UserSysStepBudget = 1000,
        };
        var c = View(new UserSystemCalculator(W, H), p, 0, 0, 0.5);
        c.Calculate(Ct);
        Assert.Null(c.LastError);
        var (t, r) = (c.Trust!.Count(), c.LastReport!);
        long byHand = Enumerable.Range(0, W * H).LongCount(i => c.GateBuffer[i] == -1 && c.StepsBuffer[i] >= 1000);
        Assert.True(byHand > 0);
        Assert.Equal(byHand, t.StepCap);
        Assert.Equal((r.Launches, r.DriftCount), (t.Pixels, t.DriftCount));
        Assert.Equal(r.DriftMax, t.DriftMax);
        Assert.InRange(t.DriftMedian, r.DriftMedian * 0.98, r.DriftMedian * 1.02);
        Assert.True(FrameBadges.UndecidedOf(Info(FractalType.UserSystemBasins) with { Trust = t })!.IsWarning);
    }

    [Fact]
    public void Each_Early_Stop_Has_Its_Own_Flag()
    {
        var f = TrustField.Begin(null, 6, maxSteps: 100, timeCap: 10, tolerance: 1e-8, driftOf: null, masked: false);
        f.Set(0, 2, 50, 3, new double[] { 1 });
        f.Set(1, -1, 50, 10, new double[] { 1 });
        f.Set(2, -1, 100, 3, new double[] { 1 });
        f.Set(3, -1, 50, 3, new double[] { 1 });
        f.Set(4, -1, 100, 3, new[] { double.NaN });
        f.Skip(5);
        Assert.Equal(new[] { TrustFlag.None, TrustFlag.Undecided, TrustFlag.Undecided | TrustFlag.StepCap, TrustFlag.Undecided | TrustFlag.StepCollapsed,
            TrustFlag.Undecided | TrustFlag.NonFinite, TrustFlag.NotALaunch }, f.Flags);
        Assert.Equal(new FrameTrust(5, 4, null, 0, 1, 1, 1, null, 0, double.NaN, double.NaN, 1e-8), f.Count());
        Assert.Same(f, TrustField.Begin(f, 6, 100, 10, 1e-8, null, masked: true));
        Assert.Equal(TrustFlag.NotALaunch, f.Flags[5]);   // a masked pass keeps the rest
        TrustField.Begin(f, 6, 100, 10, 1e-8, null, masked: false);
        Assert.All(f.Flags, x => Assert.Equal(TrustFlag.None, x));
    }

    [Fact]
    public void The_Histogram_Median_Is_The_Sorted_Median()
    {
        var rng = new Random(2272);
        foreach (int n in new[] { 1, 2, 3, 1000, 20001 })
        {
            var v = Enumerable.Range(0, n).Select(_ => (float)Math.Pow(10, -14 + 13 * rng.NextDouble())).ToArray();
            var sorted = v.OrderBy(x => x).ToArray();
            var (count, median, max) = TrustField.Spread(v.Append(float.NaN).ToArray());
            Assert.Equal(n, count);
            Assert.Equal(sorted[^1], max);
            Assert.InRange(median, sorted[(n + 1) / 2 - 1] * 0.99, sorted[(n + 1) / 2 - 1] * 1.01);
        }
        Assert.Equal((2L, 0.0, 0.0), TrustField.Spread(new[] { 0f, 0f }));
        Assert.Equal(0, TrustField.Spread(new[] { float.NaN }).Count);
    }

    [Fact]
    public void Escape_Time_Frames_Count_The_Pixels_At_The_Cap()
    {
        var m = new MandelbrotCalculator(W, H) { CenterX = -0.5, Zoom = 1, MaxIterations = 200, ColorMap = new HsvPalette() };
        m.Calculate(Ct);
        var t = FractalRenderHost.TrustOf(m, FractalType.Mandelbrot, new FractalParameters())!;
        Assert.Equal((long?)m.IterationBuffer.LongCount(i => i >= 200), t.AtIterationCap);
        Assert.Equal(m.IterationBuffer.LongCount(i => i is >= 100 and < 200), t.LateEscapes);
        Assert.InRange(t.AtIterationCap!.Value, 1, W * H - 1);
        Assert.Null(t.Undecided);

        var g = View(new FracturingFog.Calculators.Generated.BurningShipCalculator(W, H), new FractalParameters(), -0.5, -0.5, 1);
        g.MaxIterations = 200;
        g.Calculate(Ct);
        Assert.Equal((long?)g.IterationBuffer.LongCount(i => i >= 200), FractalRenderHost.TrustOf(g, FractalType.BurningShip, new FractalParameters())!.AtIterationCap);

        var n = View(new NewtonCalculator(W, H), new FractalParameters(), 0, 0, 1);
        n.MaxIterations = 4;   // too few to converge everywhere
        n.Calculate(Ct);
        var nt = FractalRenderHost.TrustOf(n, FractalType.Newton, n.FractalParameters)!;
        Assert.Equal((long?)n.BasinBuffer.LongCount(k => k < 0), nt.Undecided);
        Assert.True(nt.Undecided > 0);
    }

    // The status bar used to pick each calculator's text from a list of types, which left some out.
    [Fact]
    public void Every_Calculator_With_A_Status_Text_Says_What_Kind_It_Is()
    {
        var with = typeof(MandelbrotCalculator).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.GetProperty("LastPrecisionLabel", BindingFlags.Public | BindingFlags.Instance) != null).ToList();
        Assert.True(with.Count >= 20, with.Count.ToString());
        foreach (var t in with)
            // #2284: the User Equation has both: an arithmetic label, and in potential mode a readout of its own.
            if (t != typeof(UserEquationCalculator)) Assert.True(typeof(IPrecisionLabelSource).IsAssignableFrom(t) ^ typeof(IFrameReadoutSource).IsAssignableFrom(t), t.Name);
    }

    [Fact]
    public void Texts_That_Never_Reached_The_Bar_Do_Now()
    {
        RenderFrameInfo Frame(IFractalCalculator c, FractalType t) { c.Calculate(Ct); return FractalRenderHost.Describe(Info(t), c, new FractalParameters(), approximate: false); }

        var bad = Frame(View(new UserPotentialCalculator(W, H), new FractalParameters { UserPotentialSource = "x +" }, 0, 0, 1), FractalType.UserPotentialBasins);
        Assert.StartsWith("Potential V(x, y):", bad.Readout);
        Assert.True(bad.ReadoutIsProblem);
        Assert.Null(bad.Trust);
        Assert.Null(bad.PrecisionLabel);
        var badge = FrameBadges.Of(bad).Single(b => b.Id == FrameBadges.Info);
        Assert.Equal(("Problem", true), (badge.Title, badge.IsWarning));

        var lens = Frame(View(new MicrolensingCalculator(W, H), new FractalParameters(), 0, 0, 1), FractalType.MicrolensingMap);
        Assert.Contains("stars", lens.Readout);
        Assert.False(lens.ReadoutIsProblem);

        var newton = Frame(View(new NewtonCalculator(W, H), new FractalParameters(), 0, 0, 1), FractalType.Newton);
        Assert.Equal("SP", newton.PrecisionLabel);
        Assert.Null(newton.Readout);
    }
}

public sealed class S2272FrameBadgesTests
{
    private static RenderFrameInfo Info(FractalType t = FractalType.Mandelbrot) => S2272TrustFieldTests.Info(t);
    private static FrameBadge? Get(RenderFrameInfo f, string id) => FrameBadges.Of(f).SingleOrDefault(b => b.Id == id);

    [Fact]
    public void Nothing_Is_Said_Twice()
    {
        var f = Info() with { PrecisionLabel = "DD-PT LA", GpuRoute = GpuRoute.Cpu("LA stays on the CPU"), IterLocked = true, ElapsedMs = 137 };
        string line = FrameBadges.StatusLine(f);
        Assert.Equal("[Mandelbrot]  zoom=2.0000E+0  iter=500  cx=0.25  cy=-0.5".Replace("2.0000E+0", FracturingFog.ViewState.ZoomLog.Format(2, double.NaN)), line);
        foreach (string s in new[] { "137", "640", "DD-PT", "CPU", "LOCKED" }) Assert.DoesNotContain(s, line);
        string badges = string.Join("|", FrameBadges.Of(f).Select(b => b.Label));
        Assert.Equal("CPU: LA stays on the CPU|DD-PT LA|137 ms · 640×360|locked", badges);
        Assert.Contains("[Refining 3/16]  cx=", FrameBadges.StatusLine(f, "[Refining 3/16]"));
    }

    [Fact]
    public void The_Route_Badge_Names_The_Route()
    {
        FrameBadge R(GpuRoute r) => FrameBadges.RouteOf(Info() with { GpuRoute = r });
        Assert.Equal("GPU: RTX 5080", R(GpuRoute.OnGpu("NVIDIA GeForce RTX 5080")).Label);
        Assert.Equal("GPU", R(GpuRoute.OnGpu("")).Label);
        Assert.Contains("RTX 5080", R(GpuRoute.OnGpu("RTX 5080")).Reason);
        Assert.Equal("GPU fp32 live: RTX 5080", R(GpuRoute.OnGpu("RTX 5080") with { Mode = "fp32 live" }).Label);
        Assert.Equal(("CPU", FrameBadgeLevel.Dim), (R(GpuRoute.NotRequested).Label, R(GpuRoute.NotRequested).Level));
        Assert.Equal(("CPU", FrameBadgeLevel.Dim), (R(GpuRoute.Cpu("no GPU path", "x")).Label, R(GpuRoute.Cpu("no GPU path", "x")).Level));
        Assert.Equal("CPU: CPU faster", R(GpuRoute.Cpu("CPU faster", "12 ms against 40")).Label);
        Assert.Equal("Cluster", FrameBadges.RouteOf(Info() with { FromCluster = true, PrecisionLabel = FractalRenderHost.LiveClusterLabel }).Label);
        Assert.Null(Get(Info() with { FromCluster = true, PrecisionLabel = FractalRenderHost.LiveClusterLabel }, FrameBadges.Precision));
    }

    [Fact]
    public void Precision_Is_Explained_And_Warns_At_The_Detail_Limit()
    {
        var f = Info() with { PrecisionLabel = "QD-PT LA", Zoom = 1e30, MaxUsefulZoomLog10 = 40 };
        var b = Get(f, FrameBadges.Precision)!;
        Assert.False(b.IsWarning);
        foreach (string s in new[] { "quad-double", "perturbation", "linear approximation" }) Assert.Contains(s, b.Reason);
        var deep = Get(f with { Zoom = 1e39, ZoomLog10 = 39.5 }, FrameBadges.Precision)!;
        Assert.True(deep.IsWarning);
        Assert.Contains("1e40", deep.Reason);
        Assert.Null(Get(Info(FractalType.Flame), FrameBadges.Precision));   // a type that does not say: no guess
        foreach (string label in new[] { "SP", "PT", "DD-HP", "DD-HP4", "QD-HP", "PT-SA", "AP-PT", "OD-PT FX", "GPU", "QD", "DD" })
            Assert.NotEqual(label, FrameBadges.ExplainPrecision(label));
    }

    [Fact]
    public void Trust_Badges_Show_Only_When_There_Is_Something_To_Say()
    {
        Assert.Null(Get(Info() with { Trust = new FrameTrust(1000, Undecided: 0) }, FrameBadges.Undecided));
        var u = Get(Info() with { Trust = new FrameTrust(1000, Undecided: 32) }, FrameBadges.Undecided)!;
        Assert.Equal(("3.2 %", false), (u.Label, u.IsWarning));
        var early = Get(Info() with { Trust = new FrameTrust(1000, Undecided: 32, StepCap: 2) }, FrameBadges.Undecided)!;
        Assert.True(early.IsWarning);
        Assert.Contains("2 ran out of steps", early.Extra);

        Assert.False(Get(Info() with { Trust = new FrameTrust(1000, AtIterationCap: 300, LateEscapes: 5) }, FrameBadges.AtCap)!.IsWarning);
        Assert.True(Get(Info() with { Trust = new FrameTrust(1000, AtIterationCap: 300, LateEscapes: 50) }, FrameBadges.AtCap)!.IsWarning);
        Assert.False(Get(Info() with { Trust = new FrameTrust(1000, AtIterationCap: 1000) }, FrameBadges.AtCap)!.IsWarning);

        FrameTrust D(double median, double tol) => new(1000, DriftOf: "energy", DriftCount: 900, DriftMedian: median, DriftMax: 1, Tolerance: tol);
        Assert.False(Get(Info() with { Trust = D(9e-6, 1e-8) }, FrameBadges.Drift)!.IsWarning);
        Assert.True(Get(Info() with { Trust = D(1.1e-5, 1e-8) }, FrameBadges.Drift)!.IsWarning);
        // fp32 cannot meet 1e-8: its own rounding sets the limit.
        Assert.False(Get(Info() with { Trust = D(1.1e-5, 1e-8), GpuRoute = GpuRoute.OnGpu("x") with { Mode = "fp32 live" } }, FrameBadges.Drift)!.IsWarning);
    }

    [Theory]
    [InlineData(0, 1000, "0 %")]
    [InlineData(1, 1000000, "<0.1 %")]
    [InlineData(999999, 1000000, ">99.9 %")]
    [InlineData(1000, 1000, "100 %")]
    [InlineData(125, 1000, "12.5 %")]
    public void A_Share_Never_Rounds_To_None_Or_All(long part, long whole, string expected) => Assert.Equal(expected, FrameBadges.Share(part, whole));

    [Fact]
    public void A_Long_Readout_Is_Cut_On_The_Chip_Only()
    {
        string text = "Potential V(x, y): line 1, column 12: an operator was expected here, but the text ended";
        var b = Get(Info() with { Readout = text, ReadoutIsProblem = true }, FrameBadges.Info)!;
        Assert.True(b.Label.Length <= FrameBadges.InfoLength);
        Assert.EndsWith("…", b.Label);
        Assert.Equal(text, b.Reason);
    }

    [Fact]
    public void Warnings_Outlast_Every_Other_Badge_And_Choices_Win()
    {
        var atCap = Get(Info() with { Trust = new FrameTrust(1000, AtIterationCap: 300) }, FrameBadges.AtCap)!;
        var warn = atCap with { Level = FrameBadgeLevel.Warning };
        Assert.True(FrameBadges.Kinds.Max(k => k.Priority) < FrameBadges.PriorityOf(warn));
        var prefs = new StatusBadgePrefs();
        Assert.False(FrameBadges.InBar(atCap, prefs));   // rarely needed: behind the "more" button
        Assert.True(FrameBadges.InBar(warn, prefs));
        prefs.Shown[FrameBadges.AtCap] = false;
        Assert.False(FrameBadges.InBar(warn, prefs));
        prefs.Shown[FrameBadges.AtCap] = true;
        Assert.True(FrameBadges.InBar(atCap, prefs));
        Assert.Equal(FrameBadges.Kinds.Count, FrameBadges.Kinds.Select(k => k.Id).Distinct().Count());
    }

    [Fact]
    public void The_Line_Shares_The_Room_Out()
    {
        Assert.Equal((400, 300), StatusLinePanel.Split(1000, 400, 300));
        Assert.Equal((400, 0), StatusLinePanel.Split(1000, 400, 0));
        foreach (double room in new[] { 0.0, 100, 228, 420, 700, 853, 1024, 1280 })
        {
            var (t, b) = StatusLinePanel.Split(room, 520, 480);
            Assert.True(t >= 0 && b >= 0 && t + b <= room + 1e-9);
            if (b < 480 && room > StatusLinePanel.Gap) Assert.True(b >= (room - StatusLinePanel.Gap) / 2 - 1e-9);
        }
        Assert.Equal((688 - 344, 344), StatusLinePanel.Split(700, 520, 480));
        Assert.Equal((440, 528), StatusLinePanel.Split(980, 440, 560));   // the text whole, the badges fold
    }

    // #2443: a longer text that arrives after the layout gets its room. Avalonia measures a changed control
    // at the width it was last given, and asks its parent again only when it came out another size.
    [Fact]
    public void A_Longer_Text_Gets_The_Room_There_Is()
    {
        var text = new FakeText { Natural = 100 };
        var line = new StatusLinePanel { Children = { text, new FakeText { Natural = 200 } } };
        var room = new global::Avalonia.Size(1000, 21);
        line.Measure(room);
        Assert.Equal(100, text.DesiredSize.Width);

        text.Natural = 600;
        text.InvalidateMeasure();
        text.Measure(text.Given);
        Assert.False(line.IsMeasureValid);
        line.Measure(room);
        Assert.Equal(600, text.DesiredSize.Width);

        // One that does not fit is still held to its share, and so ends in the ellipsis.
        text.Natural = 5000;
        text.InvalidateMeasure();
        text.Measure(text.Given);
        line.Measure(room);
        Assert.True(text.DesiredSize.Width <= 1000);
    }

    private sealed class FakeText : global::Avalonia.Controls.Control
    {
        public double Natural;
        public global::Avalonia.Size Given;
        protected override global::Avalonia.Size MeasureOverride(global::Avalonia.Size available)
        {
            Given = available;
            return new global::Avalonia.Size(Math.Min(Natural, available.Width), 14);
        }
    }

    [Fact]
    public void The_Strip_Is_In_The_Status_Bar_With_Help()
    {
        string root = ParamFormXaml.RepoRoot();
        string R(params string[] q) => File.ReadAllText(Path.Combine(new[] { root }.Concat(q).ToArray()));
        string bar = R("UI.Avalonia", "Views", "StatusBarView.axaml");
        Assert.Contains("views:FrameBadgeStrip DataContext=\"{Binding StatusBadges}\"", bar);
        Assert.DoesNotContain("PhysicsBadgeStrip", bar);
        Assert.Contains("CharacterEllipsis", bar);
        Assert.Contains(FrameBadges.HelpTopic, R("Docs", "Help", "guide", "toolbar.md"));
        string help = R("Docs", "Help", "guide", "toolbar.md");
        foreach (var k in FrameBadges.Kinds) Assert.Contains("**" + k.Title, help);
    }
}

[Collection(S2255Collection.Name)]
public sealed class S2272BadgeChoiceTests
{
    [Fact]
    public void The_Choice_Of_Badges_Is_Saved()
    {
        string file = Path.Combine(AppDataPaths.Root, "status-badges.json");
        if (File.Exists(file)) File.Delete(file);
        try
        {
            using (var vm = new FrameBadgesViewModel(null))
            {
                Assert.True(vm.IsShown(FrameBadges.KindOf(FrameBadges.Frame)));
                vm.SetShown(FrameBadges.KindOf(FrameBadges.Frame), false);
                vm.SetShown(FrameBadges.KindOf(FrameBadges.AtCap), true);
            }
            using (var again = new FrameBadgesViewModel(null))
            {
                Assert.False(again.IsShown(FrameBadges.KindOf(FrameBadges.Frame)));
                Assert.True(again.IsShown(FrameBadges.KindOf(FrameBadges.AtCap)));
                Assert.True(again.IsShown(FrameBadges.KindOf(FrameBadges.Route)));
                again.Update(S2272TrustFieldTests.Info(FractalType.Mandelbrot));
                Assert.Equal(new[] { FrameBadges.Route }, again.Badges.Where(again.InBar).Select(b => b.Id));
            }
            File.WriteAllText(file, "{ not json");
            using var broken = new FrameBadgesViewModel(null);
            Assert.True(broken.IsShown(FrameBadges.KindOf(FrameBadges.Frame)));
        }
        finally { File.Delete(file); }
    }
}
