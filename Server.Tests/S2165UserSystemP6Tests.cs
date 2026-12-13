// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2165 (Physics DSL P6, epic #2159) — attractor settle detection, stroboscopic sections and discrete
// maps on the User System family. Independent checks (the issue's done-when), none of which use the
// system-text parser or the Dormand–Prince integrator for the reference:
//   • the Hénon map (Hénon 1976, a = 1.4, b = 0.3) written as a map gives the escaping / bounded launch
//     region of a plain direct-iteration loop, every difference on a boundary of that reference;
//   • a damped double-well Duffing oscillator's two attractor basins match a fixed-step RK4 integration
//     of the same launches, classified by the well it ends in;
//   • the section samples of the driven pendulum lie at multiples of the period (read from the
//     integrated t, not the section counter), and their states equal a fixed-step RK4 reference there;
//   • the driven Duffing preset's attractor points are fixed points of an RK4 stroboscopic map, and
//     a launch on each one settles on it after one period;
//   • settle times follow the definition (x' = -x enters r = 0.1 at ln 10, settles 5 later); a pass
//     through a ball shorter than the settle time is no fate; exit and attractor rules share fate
//     numbers in statement order; a map's t is its iteration number;
//   • parse errors name the line; the GPU route refuses the three features with a reason; the new
//     presets render the same live, from the command line and as a poster; help names everything.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog;
using FracturingFog.Help;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2165UserSystemP6Tests
{
    private static readonly string[] Presets =
    {
        "User System - Henon Map", "User System - Duffing Wells", "User System - Driven Duffing Sections",
    };

    private static UserSystemCalculator Render(FractalParameters p, double cx, double cy, double zoom, int w, int h)
    {
        var c = new UserSystemCalculator(w, h) { ColorMap = new HsvPalette() };
        c.FractalParameters = p;
        c.CenterX = cx; c.CenterY = cy; c.Zoom = zoom;
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    private static FractalParameters WithText(string text, Action<RegionFractalParams>? settings = null)
    {
        var r = new RegionFractalParams { UserSysText = text };
        settings?.Invoke(r);
        var p = new FractalParameters();
        r.ApplyTo(p);
        return p;
    }

    private static (FractalRegion Region, FractalParameters P) Preset(string name)
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        Assert.Equal(FractalType.UserSystemBasins, region.FractalType);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return (region, p);
    }

    /// <summary>Pixels whose fate differs, and how many of those are NOT on a boundary of the
    /// reference map (no 3x3 neighbour with another fate there).</summary>
    private static (int Differ, int OffBoundary) Compare(sbyte[] mine, sbyte[] reference, int w, int h)
    {
        int differ = 0, off = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (mine[i] == reference[i]) continue;
                differ++;
                bool boundary = false;
                for (int dy = -1; dy <= 1 && !boundary; dy++)
                    for (int dx = -1; dx <= 1 && !boundary; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                        if (reference[yy * w + xx] != reference[i]) boundary = true;
                    }
                if (!boundary) off++;
            }
        return (differ, off);
    }

    // ── Independent references (plain loops, no parser, no adaptive integrator) ──────────────────

    private static void Rk4(Func<double, double, double, (double, double)> f, ref double x, ref double v, double t0, double t1, int steps)
    {
        double h = (t1 - t0) / steps, t = t0;
        for (int i = 0; i < steps; i++)
        {
            var (a1, b1) = f(t, x, v);
            var (a2, b2) = f(t + h / 2, x + h / 2 * a1, v + h / 2 * b1);
            var (a3, b3) = f(t + h / 2, x + h / 2 * a2, v + h / 2 * b2);
            var (a4, b4) = f(t + h, x + h * a3, v + h * b3);
            x += h / 6 * (a1 + 2 * a2 + 2 * a3 + a4);
            v += h / 6 * (b1 + 2 * b2 + 2 * b3 + b4);
            t += h;
        }
    }

    [Fact]
    public void Henon_Map_Escape_Region_Matches_Direct_Iteration()
    {
        var (region, p) = Preset("User System - Henon Map");
        const int w = 160, h = 90;
        var c = Render(p, region.CenterX, region.CenterY, region.Zoom, w, h);
        Assert.Null(c.LastError);

        // Direct iteration: the classic map, escape test before the first and after every iteration.
        const double a = 1.4, b = 0.3;
        int cap = (int)p.UserSysMaxTime;
        var reference = new sbyte[w * h];
        for (int i = 0; i < w * h; i++)
        {
            var (x0, y0) = UserSystemCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
            double x = x0, y = y0;
            sbyte gate = x * x + y * y > 1e6 ? (sbyte)0 : (sbyte)-1;
            for (int n = 0; n < cap && gate < 0; n++)
            {
                double xn = 1 - a * x * x + y, yn = b * x;
                x = xn; y = yn;
                if (x * x + y * y > 1e6) gate = 0;
            }
            reference[i] = gate;
        }
        Assert.Contains(reference, g => g < 0);   // the bounded basin is in frame
        Assert.Contains(reference, g => g == 0);
        var (differ, off) = Compare(c.GateBuffer, reference, w, h);
        Assert.True(differ <= w * h / 200, $"{differ} of {w * h} pixels differ from direct iteration");
        Assert.Equal(0, off);
    }

    [Fact]
    public void Duffing_Well_Basins_Match_A_Brute_Force_Integration()
    {
        var (region, p) = Preset("User System - Duffing Wells");
        const int w = 96, h = 54;
        var c = Render(p, region.CenterX, region.CenterY, region.Zoom, w, h);
        Assert.Null(c.LastError);

        const double delta = 0.15;
        var reference = new sbyte[w * h];
        for (int i = 0; i < w * h; i++)
        {
            var (x, v) = UserSystemCalculator.PlaneAt(i % w + 0.5, i / w + 0.5, w, h, region.CenterX, region.CenterY, region.Zoom);
            Rk4((t, xx, vv) => (vv, -delta * vv + xx - xx * xx * xx), ref x, ref v, 0, p.UserSysMaxTime, 40000);
            reference[i] = x < 0 ? (sbyte)0 : (sbyte)1;   // attractor left = fate 0, right = fate 1
        }
        Assert.Contains(reference, g => g == 0);
        Assert.Contains(reference, g => g == 1);
        var (differ, off) = Compare(c.GateBuffer, reference, w, h);
        Assert.True(differ <= w * h / 50, $"{differ} of {w * h} pixels differ from the RK4 reference");
        Assert.Equal(0, off);
    }

    [Fact]
    public void Driven_Pendulum_Section_Points_Lie_At_Multiples_Of_The_Period()
    {
        var p = WithText(FractalParameters.UserSysDefaultText + "\nsection every 2*pi/w");
        var scene = UserSystemScene.Build(p);
        Assert.Null(scene.Model.Error);
        Assert.True(scene.Model.CarriesTime);   // cos(w*t): t is integrated, so row[0] is independent of the counter
        double gamma = p.UserSysP0, F = p.UserSysP1, wd = p.UserSysP2, T = 2 * Math.PI / wd;

        var rows = scene.SectionTrace(0.3, 0.1, 25, out var outcome);
        Assert.True(outcome.Valid);
        Assert.True(rows.Count >= 3, $"only {rows.Count} section samples");
        for (int k = 0; k < rows.Count; k++)
            Assert.True(Math.Abs(rows[k][0] - k * T) <= 1e-9 * (k + 1), $"sample {k} at t = {rows[k][0]}, expected {k * T}");

        // The states there equal a fixed-step RK4 reference (short times: not yet chaotic).
        double th = 0.3, om = 0.1;
        for (int k = 1; k <= 3 && k < rows.Count; k++)
        {
            Rk4((t, a, b) => (b, -gamma * b - Math.Sin(a) + F * Math.Cos(wd * t)), ref th, ref om, (k - 1) * T, k * T, 20000);
            Assert.Equal(th, rows[k][1], 6);
            Assert.Equal(om, rows[k][2], 6);
        }
    }

    [Fact]
    public void Driven_Duffing_Attractors_Are_Stroboscopic_Fixed_Points_And_Settle_After_One_Period()
    {
        var (region, p) = Preset("User System - Driven Duffing Sections");
        var scene = UserSystemScene.Build(p);
        Assert.Null(scene.Model.Error);
        var sys = scene.Model.System!;
        Assert.Equal(4, sys.Attractors.Count);
        double delta = p.UserSysP0, gamma = p.UserSysP1, wd = p.UserSysP2, T = 2 * Math.PI / wd;
        Span<double> s = stackalloc double[16];
        foreach (var at in sys.Attractors)
        {
            double x0 = at.At[0].Eval(new double[sys.Variables.Count]), v0 = at.At[1].Eval(new double[sys.Variables.Count]);
            // Independent: one RK4 drive period from the point returns to it.
            double x = x0, v = v0;
            Rk4((t, xx, vv) => (vv, -delta * vv + xx - xx * xx * xx + gamma * Math.Cos(wd * t)), ref x, ref v, 0, T, 4000);
            Assert.True(Math.Abs(x - x0) + Math.Abs(v - v0) < 1e-5, $"{at.Name}: strobe moves the point by {Math.Abs(x - x0) + Math.Abs(v - v0)}");
            // The engine: a launch on the point is inside at t = 0 and settles at the second sample, t = T.
            var o = scene.Trace(x0, v0, s);
            Assert.Equal(at.Ordinal, o.Gate);
            Assert.Equal(T, o.Time, 9);
        }
        var c = Render(p, region.CenterX, region.CenterY, region.Zoom, 64, 36);
        Assert.Null(c.LastError);
        Assert.True(c.GateBuffer.Distinct().Count(g => g >= 0) >= 3, "fewer than three attractor basins in frame");
    }

    [Fact]
    public void Settle_Time_Is_Measured_From_Entry_And_A_Pass_Through_Does_Not_Settle()
    {
        // x' = -x from x = 1 enters r = 0.1 at t = ln 10 and settles 5 later (checks every accepted step).
        var p = WithText("state x y\nx' = -x\ny' = 0\nattractor home at 0 0 radius 0.1 for 5", r => r.UserSysMaxStep = 0.01);
        Span<double> s = stackalloc double[16];
        var o = UserSystemScene.Build(p).Trace(1.0, 0.0, s);
        Assert.Equal(0, o.Gate);
        double expected = Math.Log(10) + 5;
        Assert.InRange(o.Time, expected, expected + 0.0201);   // entry and settle each seen within one 0.01 step

        // A harmonic oscillator on the unit circle crosses the ball about (1, 0) (radius 0.2) in about
        // 0.4 time units: never settles for 1, settles on entry for 0.
        var through = WithText("state x v\nx' = v\nv' = -x\nattractor A at 1 0 radius 0.2 for 1", r => { r.UserSysMaxTime = 30; r.UserSysMaxStep = 0.01; });
        Assert.Equal(-1, UserSystemScene.Build(through).Trace(0.0, 1.0, s).Gate);
        var entry = WithText("state x v\nx' = v\nv' = -x\nattractor A at 1 0 radius 0.2", r => { r.UserSysMaxTime = 30; r.UserSysMaxStep = 0.01; });
        var oe = UserSystemScene.Build(entry).Trace(0.0, 1.0, s);
        Assert.Equal(0, oe.Gate);
        // x = sin t, v = cos t reaches (1, 0) at t = pi/2; |(x, v) - (1, 0)|^2 = 2 - 2 sin t <= 0.04 from
        // t = pi/2 - acos(0.98), seen within one 0.01 step.
        double entryT = 0.5 * Math.PI - Math.Acos(0.98);
        Assert.InRange(oe.Time, entryT, entryT + 0.0101);
    }

    [Fact]
    public void Exit_And_Attractor_Rules_Share_Fate_Numbers_In_Statement_Order()
    {
        const string rules = "\nexit if x > 10\nattractor rest at 3 0 radius 0.1 for 1\nexit if x < -10";   // x' = 1 passes the ball in 0.2
        int Fate(string rate) => UserSystemScene.Build(WithText("state x y\nx' = " + rate + "\ny' = 0" + rules)).Trace(0.0, 0.0, new double[16]).Gate;
        Assert.Equal(0, Fate("1"));
        Assert.Equal(1, Fate("3 - x"));
        Assert.Equal(2, Fate("-1"));
        Assert.True(RealSystem.TryParse("state x y\nx' = 1\ny' = 0" + rules, out var sys, out var err), err);
        Assert.Equal(new[] { 0, 2 }, sys!.Exits.Select(e => e.Ordinal));
        Assert.Equal(new[] { 1 }, sys.Attractors.Select(a => a.Ordinal));
        Assert.Equal(3, UserSystemModel.For("state x y\nx' = 1\ny' = 0" + rules).FateCount);
    }

    [Fact]
    public void Attractor_Coordinates_Take_Commas_Params_And_Lets()
    {
        Assert.True(RealSystem.TryParse("state x y\nparam a = 2 [0, 5]\nlet h = a/2\nx' = 1\ny' = 0\nattractor A at 1 + a, -a radius h", out var sys, out var err), err);
        var at = sys!.Attractors.Single();
        var vars = new[] { 3.0, -2.0, 0.0, 2.0 };   // x, y, t, a
        Assert.Equal(0.0, at.DistanceSquared.Eval(vars), 12);
        Assert.Equal(1.0, at.Radius.Eval(vars), 12);
        Assert.Equal(0.0, at.SettleTime.Eval(vars), 12);
        vars[0] = 4.0;
        Assert.Equal(1.0, at.DistanceSquared.Eval(vars), 12);
    }

    [Fact]
    public void A_Maps_T_Is_The_Iteration_Number_And_Classify_Runs_At_The_Limit()
    {
        Span<double> s = stackalloc double[16];
        var count = WithText("state x y\nx -> x + 1\ny -> t", r => r.UserSysMaxTime = 10);
        var o = UserSystemScene.Build(count).Trace(0.5, 7.0, s);
        Assert.True(o.Valid);
        Assert.Equal(-1, o.Gate);
        Assert.Equal(10, o.Steps);
        Assert.Equal(10.5, s[0]);
        Assert.Equal(9.0, s[1]);   // the last line ran with t = 9, the tenth iteration's number

        var classify = WithText("state x y\nx -> x/2\ny -> y\nclassify y > 0 ? 1 : 0", r => r.UserSysMaxTime = 20);
        var oc = UserSystemScene.Build(classify).Trace(0.3, 0.2, s);
        Assert.True(oc.Classified);
        Assert.Equal(1, oc.Gate);

        // Simultaneous update: the swap map exchanges x and y every iteration.
        var swap = WithText("state x y\nx -> y\ny -> x", r => r.UserSysMaxTime = 3);
        UserSystemScene.Build(swap).Trace(1.0, 2.0, s);
        Assert.Equal((2.0, 1.0), (s[0], s[1]));

        // A map attractor: halving reaches r = 0.01 of the origin from (1, 0) after 7 iterations.
        var halve = WithText("state x y\nx -> x/2\ny -> y/2\nattractor zero at 0 0 radius 0.01");
        var oh = UserSystemScene.Build(halve).Trace(1.0, 0.0, s);
        Assert.Equal(0, oh.Gate);
        Assert.Equal(7, oh.Steps);
    }

    [Theory]
    [InlineData("state x y\nx' = 1\ny -> 0", "mixes a discrete map with differential equations (line 2 uses ')")]
    [InlineData("state x y\nx -> 1\ny -> 0\nmaxstep = 0.1", "a map has no step size")]
    [InlineData("state x y\nx -> 1\ny -> 0\nsection every 1", "a map is already sampled once per iteration")]
    [InlineData("state x y\nhamiltonian H = x^2 + y^2\nx -> 1", "mixes a discrete map")]
    [InlineData("state x y\nx -> y\nx -> 1\ny -> 0", "already has a map line (line 2)")]
    [InlineData("state x y\nx -> 1", "Add: y -> ...")]
    [InlineData("state x y\nmap", "one line per state variable")]
    [InlineData("state x y\nx' = 1\ny' = 0\nattractor A at 0 radius 1", "gives 1 coordinate; the state has 2 (x, y)")]
    [InlineData("state x y\nx' = 1\ny' = 0\nattractor A at 0 0", "needs a radius")]
    [InlineData("state x y\nx' = 1\ny' = 0\nattractor A by 0 0 radius 1", "Expected 'at' after attractor 'A' at line 4")]
    [InlineData("state x y\nx' = 1\ny' = 0\nattractor x at 0 0 radius 1", "'x' at line 4, col 11 is already declared")]
    [InlineData("state x y\nparam radius = 1\nx' = 1\ny' = 0", "reserved word")]
    [InlineData("state x y\nx' = 1\ny' = 0\nattractor A at 0 q radius 1", "Unknown identifier 'q' at line 4, col 18")]
    public void Errors_Name_The_Line(string text, string expected)
    {
        Assert.False(RealSystem.TryParse(text, out _, out var err));
        Assert.Contains(expected, err);
    }

    [Fact]
    public void The_Gpu_Route_Refuses_Maps_Attractors_And_Sections_With_A_Reason()
    {
        foreach (var name in Presets)
        {
            var (_, p) = Preset(name);
            var info = UserSystemGpu.For(UserSystemModel.For(p.UserSysText));
            Assert.Null(info.Family);
            Assert.Contains("on the CPU for now", info.Refusal);
        }
        Assert.Contains("section every", UserSystemGpu.For(UserSystemModel.For(FractalParameters.UserSysDefaultText + "\nsection every 2*pi/w")).Refusal);
        Assert.NotNull(UserSystemGpu.For(UserSystemModel.For(FractalParameters.UserSysDefaultText)).Family);
    }

    [Fact]
    public void New_Presets_Render_The_Same_Live_From_The_Command_Line_And_As_A_Poster()
    {
        foreach (var name in Presets)
        {
            var (region, p) = Preset(name);
            var live = Render(p, region.CenterX, region.CenterY, region.Zoom, 48, 32);
            Assert.Null(live.LastError);
            Assert.Null(live.LastPrecisionLabel);   // no warnings in the presets
            var snap = RegionFractalParams.Snapshot(FractalType.UserSystemBasins, p)!;
            var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
            {
                Fractal = FractalType.UserSystemBasins, Parameters = p, FamilyParams = snap.ToKeyValues(),
            });
            Assert.DoesNotContain(report.Gaps, g => g.Contains("UserSys", StringComparison.OrdinalIgnoreCase));
            Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var opts, out var err), err);
            var q = new FractalParameters();
            RegionFractalParams.FromKeyValues(opts.Params, FractalType.UserSystemBasins, out var perr)!.ApplyTo(q);
            Assert.Null(perr);
            Assert.Equal(p.UserSysText, q.UserSysText);
            var cli = Render(q, region.CenterX, region.CenterY, region.Zoom, 48, 32);
            Assert.True(live.ColorBuffer.SequenceEqual(cli.ColorBuffer), $"{name}: --param render differs from live");
            var req = new PosterRequest
            {
                FractalType = FractalType.UserSystemBasins, Width = 48, Height = 32,
                CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom, MaxIterations = live.MaxIterations,
                Quality = QualityPreset.Standard, FractalParameters = p, ColorMap = new HsvPalette(),
            };
            var poster = PosterRenderer.RenderToPixels(req, TestContext.Current.CancellationToken, out _, out _);
            Assert.True(live.ColorBuffer.SequenceEqual(poster), $"{name}: poster differs from live");
            Assert.Contains(live.GateBuffer, g => g >= 0);
        }
    }

    [Fact]
    public void The_Panel_Shows_No_Note_For_A_Section_Line()
    {
        var p = new FractalParameters();
        var vm = new FractalParamsViewModel(FractalType.UserSystemBasins, p);
        vm.UserSysText = FractalParameters.UserSysDefaultText + "\nsection every 2*pi/w";
        Assert.Equal("", vm.UserSysError);
        Assert.Equal("", vm.UserSysNotes);
        Assert.Equal(3, vm.UserSysSliders.Count);
    }

    [Fact]
    public void Help_Names_The_New_Statements_Presets_And_Sources()
    {
        string help = HelpTextBundle.MathUserSystemText;
        Assert.All(Presets, n => Assert.Contains(n, help));
        foreach (var word in new[] { "attractor", "radius", "for", "x -> ", "section every", "iteration" })
            Assert.Contains(word, help);
        Assert.Contains("Henon 1976", help);
        Assert.Contains("Moon & Li 1985", help);
        Assert.Contains("Guckenheimer & Holmes", help);
        Assert.Contains("Kovacic & Brennan", help);
    }
}
