// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2166 — Physics DSL P7: user systems in Math Plane. `trajectory NAME user "SYSTEM" A B` (2D),
// `orbit3 NAME user "SYSTEM" A B` (3D), `flow NAME "SYSTEM"` (streamlines), the User System
// backdrop and "send this pixel's path" (J) from a User System view.
//
// Independent checks (issue done-when):
//  - a sent pixel's path ends in the fate the basin render stored for that pixel (GateBuffer: the
//    fate, not the colour), for an ODE, attractor rules, a map and stroboscopic sections;
//  - streamlines are tangent to the field at sampled points, checked against the field written
//    out by hand in the test (not the parser), and they point the way the field does;
//  - a map's path is the map iterated by hand.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Help;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2166UserSystemP7Tests
{
    private const int W = 40, H = 24;

    private static (FractalRegion Region, FractalParameters P) Preset(string name)
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return (region, p);
    }

    private static UserSystemCalculator Render(FractalParameters p, double cx, double cy, double zoom, int w = W, int h = H)
    {
        var c = new UserSystemCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = cx, CenterY = cy, Zoom = zoom };
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    private static MathPlaneObject Only(string scene, MathPlaneObjectKind kind = MathPlaneObjectKind.Trajectory)
    {
        Assert.True(MathPlaneScene.TryParse(scene, out var s, out var err), err?.ToString());
        return s.Objects.Single(o => o.Kind == kind);
    }

    private static string Err(string scene)
    {
        Assert.False(MathPlaneScene.TryParse(scene, out _, out var err));
        return err!.Message;
    }

    private const string Oscillator = "state x y\nparam k = 1 [0, 4]\nx' = y\ny' = -k*x\nlaunch x y";

    // ── Send: the sent path ends in the pixel's fate ──

    [Theory]
    [InlineData("")]   // the default: driven, damped pendulum (reads t), classify
    [InlineData("User System - Duffing Wells")]            // attractor rules
    [InlineData("User System - Henon Map")]                // a discrete map, exit rule
    [InlineData("User System - Damped Pendulum Wells")]    // classify at the time limit
    public void A_Sent_Pixel_Path_Ends_In_The_Fate_The_Basin_Pixel_Shows(string preset)
    {
        FractalParameters p;
        double cx, cy, zoom;
        if (preset == "")
        {
            p = new FractalParameters();
            (cx, cy, zoom) = (0, 0, 0.6);
        }
        else
        {
            var (region, rp) = Preset(preset);
            p = rp;
            (cx, cy, zoom) = (region.CenterX, region.CenterY, region.Zoom);
        }
        var calc = Render(p, cx, cy, zoom);
        Assert.Null(calc.LastError);
        var rng = new Random(2166 + preset.Length);
        int launched = 0, fates = 0;
        var seen = new HashSet<int>();
        for (int k = 0; k < 36; k++)
        {
            int px = rng.Next(W), py = rng.Next(H);
            var (a, b) = MathPlaneTrajectory.PlaneAt(px + 0.5, py + 0.5, W, H, cx, cy, zoom);
            var send = MathPlaneTrajectory.Send(FractalType.UserSystemBasins, p, a, b, cx, cy, zoom)!;
            Assert.Equal(MathPlaneBackdrop.UserSystem, send.Backdrop);
            Assert.Equal((cx, cy, zoom), (send.CenterX, send.CenterY, send.Zoom));   // the launch plane: same camera
            var o = Only(send.Scene);
            var path = ScatterPathTracer.Trace(o);
            sbyte want = calc.GateBuffer[py * W + px];
            if (!path.Launched) { Assert.Equal(UserSystemCalculator.ForbiddenGate, want); continue; }
            launched++;
            Assert.True(want == (sbyte)path.Gate, $"{preset}: pixel ({px},{py}) shows fate {want}, its sent path ends in {path.Gate} ({path.Fate})");
            if (path.Gate >= 0) fates++;
            seen.Add(path.Gate);
            Assert.Equal(a, path.Points[0].X);
            Assert.Equal(b, path.Points[0].Y);   // the path starts at the launch point
        }
        Assert.True(launched >= 20, $"{preset}: only {launched} launches");
        Assert.True(fates >= 5 && seen.Count >= 2, $"{preset}: {fates} decided paths, fates {string.Join(",", seen)}");
    }

    [Fact]
    public void A_Sent_Path_With_Sections_And_Attractors_Ends_In_The_Pixels_Fate()
    {
        var (region, p) = Preset("User System - Driven Duffing Sections");
        p.UserSysMaxTime = 120;
        var calc = Render(p, region.CenterX, region.CenterY, region.Zoom, 16, 10);
        int checkedPaths = 0;
        for (int py = 0; py < 10; py += 3)
            for (int px = 0; px < 16; px += 3)
            {
                var (a, b) = MathPlaneTrajectory.PlaneAt(px + 0.5, py + 0.5, 16, 10, region.CenterX, region.CenterY, region.Zoom);
                var o = MathPlaneTrajectory.FromFamily(FractalType.UserSystemBasins, p, a, b)!;
                var path = ScatterPathTracer.Trace(o);
                Assert.Equal(calc.GateBuffer[py * 16 + px], (sbyte)path.Gate);
                checkedPaths++;
            }
        Assert.True(checkedPaths >= 20);
    }

    [Fact]
    public void Send_Adds_To_A_User_System_Scene_And_Refuses_A_Broken_System()
    {
        var p = new FractalParameters { UserSysMaxTime = 20 };
        var first = MathPlaneTrajectory.Send(FractalType.UserSystemBasins, p, 0.5, 0.2, 0, 0, 0.6)!;
        Assert.False(first.Appended);
        first.Apply(p);
        Assert.Equal(MathPlaneBackdrop.UserSystem, p.MathPlaneBackdrop);
        var second = MathPlaneTrajectory.Send(FractalType.UserSystemBasins, p, -0.5, 0.2, 0, 0, 0.6)!;
        Assert.True(second.Appended);
        Assert.True(MathPlaneScene.TryParse(second.Scene, out var s, out _));
        Assert.Equal(2, s.Objects.Count(o => o.Kind == MathPlaneObjectKind.Trajectory));

        p.UserSysText = "state x y\nx' = y";   // y has no equation
        Assert.Null(MathPlaneTrajectory.Send(FractalType.UserSystemBasins, p, 0, 0, 0, 0, 1));
    }

    [Fact]
    public void Sent_Keys_Carry_Every_Slot_And_Setting()
    {
        var p = new FractalParameters
        {
            UserSysP0 = 0.31, UserSysP1 = 1.2, UserSysP2 = 0.9, UserSysMaxTime = 55, UserSysTolerance = 1e-9,
            UserSysMaxStep = 0.1, UserSysInitialStep = 0.01, UserSysStepBudget = 12345,
        };
        var o = MathPlaneTrajectory.FromFamily(FractalType.UserSystemBasins, p, 1, 2)!;
        var keys = o.Expressions.Skip(2).ToList();
        Assert.Equal(new[] { "gamma=0.31", "F=1.2", "w=0.9", "tmax=55", "tol=1E-09", "maxstep=0.1", "h0=0.01", "budget=12345" }, keys);
        var q = new FractalParameters();
        MathPlaneTrajectory.Apply(o, q);
        Assert.Equal((0.31, 1.2, 0.9, 55.0, 1e-9, 0.1, 0.01, 12345),
                     (q.UserSysP0, q.UserSysP1, q.UserSysP2, q.UserSysMaxTime, q.UserSysTolerance, q.UserSysMaxStep, q.UserSysInitialStep, q.UserSysStepBudget));
        Assert.True(double.IsNaN(q.UserSysP3));   // undeclared slots read as the declared value (none)
    }

    // ── The statement ──

    [Fact]
    public void The_System_Text_Round_Trips_Through_The_Scene()
    {
        string text = "// a \"quoted\" comment \\ here\nstate x y\nx' = y\ny' = -x\nlaunch x y";
        string quoted = MathPlaneUserSystem.Quote(text);
        Assert.DoesNotContain('\n', quoted);
        Assert.True(MathPlaneUserSystem.TryUnquote(quoted, out var back, out _));
        Assert.Equal(text, back);

        string scene = $"trajectory p1 user {quoted} 1 0 tmax=10 #E69F00; flow f1 {quoted} density=12 nolabel";
        Assert.True(MathPlaneScene.TryParse(scene, out var s, out var err), err?.ToString());
        Assert.Equal(text, s.Objects[0].Expressions[1]);
        Assert.Equal(text, s.Objects[1].Expressions[0]);
        string again = s.Serialize();
        Assert.True(MathPlaneScene.TryParse(again, out var s2, out _));
        Assert.Equal(again, s2.Serialize());
        Assert.Contains("trajectory p1 user \"", again);
        Assert.Contains("flow f1 \"", again);

        // Real line breaks between the quotes are read too.
        var o = Only("trajectory p user \"state x y\nx' = y\ny' = -x\nlaunch x y\" 1 0");
        Assert.Equal("state x y\nx' = y\ny' = -x\nlaunch x y", o.Expressions[1]);
    }

    [Theory]
    [InlineData("trajectory p user 1 0", "system text in quotes")]
    [InlineData("trajectory p user \"state x y\\nx' = y\" 1 0", "the system:")]
    [InlineData("trajectory p user \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\" 1", "launch point")]
    [InlineData("trajectory p user \"state x y\\ky\" 1 0", "\\n is a line break")]
    [InlineData("trajectory p user \"state x y\\nx' = y\\ny' = -k*x\\nparam k = 1\\nlaunch x y\" 1 0 kk=2", "unknown key 'kk'")]
    [InlineData("trajectory p user \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\" 1 0 tmax=0", "'tmax' must be above 0")]
    [InlineData("trajectory p user \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\" 1 0 tmax=5 tmax=6", "given twice")]
    [InlineData("trajectory p user \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\" 1 0 plot=x", "'plot' takes 2 names")]
    [InlineData("trajectory p user \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\" 1 0 plot=x,z", "not a state variable or t")]
    [InlineData("trajectory p user \"state x y\\nx -> y\\ny -> x\\nlaunch x y\" 1 0 tol=1e-6", "a map is iterated")]
    [InlineData("trajectory p user \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\" 1 0 budget=1.5", "whole number")]
    [InlineData("trajectory p kepler 1 0", "henonheiles, threebody, magbh or user")]
    [InlineData("flow f \"state x y\\nx -> y\\ny -> x\\nlaunch x y\"", "a map has no flow")]
    [InlineData("flow f \"state x y z\\nx' = y\\ny' = z\\nz' = -x\\nlaunch x y\"", "two state variables (this one has 3)")]
    [InlineData("flow f \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\" density=2", "'density' is a whole number from 4 to 60")]
    [InlineData("flow f \"state x y\\nx' = y\\ny' = -x\\nlaunch x y\" tmax=3", "unknown key 'tmax'")]
    [InlineData("flow 1f \"state x y\"", "'flow' needs a name")]
    public void Bad_Statements_Say_What_Is_Wrong(string scene, string expect)
        => Assert.Contains(expect, Err(scene));

    [Fact]
    public void Only_The_First_Eight_Params_Can_Be_Set()
    {
        string ps = string.Join("\\n", Enumerable.Range(0, 9).Select(k => $"param a{k} = {k}"));
        string scene = $"trajectory p user \"state x y\\n{ps}\\nx' = y\\ny' = -x\\nlaunch x y\" 1 0 a8=3";
        Assert.Contains("only the first 8 params", Err(scene));
        var o = Only(scene.Replace("a8=3", "a7=3"));
        var q = new FractalParameters();
        MathPlaneTrajectory.Apply(o, q);
        Assert.Equal(3, q.UserSysP7);
    }

    // ── What is drawn ──

    [Fact]
    public void A_Map_Path_Is_The_Map_Iterated_By_Hand_And_Is_Drawn_As_Dots()
    {
        string scene = "trajectory h user " + MathPlaneUserSystem.Quote(RegionFractalParams.UserSysHenonMapText)
                     + " 0.1 0.05 a=1.4 b=0.3 tmax=50";
        var path = ScatterPathTracer.Trace(Only(scene));
        Assert.True(path.Discrete);
        Assert.Equal(51, path.Points.Count);   // the launch, then 50 iterations (bounded)
        double x = 0.1, y = 0.05;
        for (int k = 0; k <= 50; k++)
        {
            // The map is chaotic: rounding differences (x^2 against x*x) grow by about e^0.42 an iteration.
            double tol = 1e-14 * Math.Pow(1.7, k);
            Assert.True(Math.Abs(x - path.Points[k].X) <= tol && Math.Abs(y - path.Points[k].Y) <= tol,
                        $"iteration {k}: ({path.Points[k].X}, {path.Points[k].Y}) against ({x}, {y}) by hand");
            (x, y) = (1 - 1.4 * x * x + y, 0.3 * x);
        }
        Assert.Equal(50, path.Time);
        Assert.StartsWith("no fate after 50 iterations", path.Fate);
    }

    [Fact]
    public void Plot_Picks_The_Drawn_Plane_And_Time_Is_A_Column()
    {
        string q = MathPlaneUserSystem.Quote(Oscillator);
        var plain = ScatterPathTracer.Trace(Only($"trajectory p user {q} 1 0 tmax=6.283185307179586 maxstep=0.05"));
        var swapped = Only($"trajectory p user {q} 1 0 tmax=6.283185307179586 maxstep=0.05 plot=y,x");
        Assert.False(MathPlaneTrajectory.LaunchIsPosition(swapped));
        Assert.Equal(0, MathPlaneSceneEdit.HandleCount(swapped));
        var sw = ScatterPathTracer.Trace(swapped);
        Assert.Equal(plain.Points.Count, sw.Points.Count);
        for (int i = 0; i < plain.Points.Count; i++) Assert.Equal((plain.Points[i].Y, plain.Points[i].X), sw.Points[i]);
        // x = cos t, y = -sin t: the circle, back near the start after one period.
        foreach (var (px, py) in plain.Points) Assert.Equal(1.0, px * px + py * py, 6);

        var vsT = ScatterPathTracer.Trace(Only($"trajectory p user {q} 1 0 tmax=6.283185307179586 maxstep=0.05 plot=t,x"));
        for (int i = 1; i < vsT.Points.Count; i++) Assert.True(vsT.Points[i].X > vsT.Points[i - 1].X);
        Assert.Equal(0, vsT.Points[0].X);
        Assert.Equal(vsT.Time, vsT.Points[^1].X, 9);
        foreach (var (t, xv) in vsT.Points) Assert.Equal(Math.Cos(t), xv, 6);   // x(t) = cos t, by hand
    }

    [Fact]
    public void A_Param_Key_Changes_The_Path()
    {
        string q = MathPlaneUserSystem.Quote(Oscillator);
        var k4 = ScatterPathTracer.Trace(Only($"trajectory p user {q} 1 0 k=4 tmax=3 maxstep=0.05 plot=t,x"));
        foreach (var (t, xv) in k4.Points) Assert.Equal(Math.Cos(2 * t), xv, 6);   // omega = sqrt(k) = 2
    }

    [Fact]
    public void Fate_Text_Names_The_Attractor()
    {
        var (_, p) = Preset("User System - Duffing Wells");
        var path = ScatterPathTracer.Trace(MathPlaneTrajectory.FromFamily(FractalType.UserSystemBasins, p, 1.05, 0)!);
        Assert.StartsWith("settles at right", path.Fate);
        var left = ScatterPathTracer.Trace(MathPlaneTrajectory.FromFamily(FractalType.UserSystemBasins, p, -1.05, 0)!);
        Assert.StartsWith("settles at left", left.Fate);
        Assert.NotEqual(path.Gate, left.Gate);
    }

    // ── Flow: streamlines are tangent to the field ──

    private static void AssertTangent(string text, Func<double, double, (double, double)> field, string keys,
                                      double xmin, double xmax, double ymin, double ymax)
    {
        var o = Only($"flow f {MathPlaneUserSystem.Quote(text)} {keys}", MathPlaneObjectKind.Flow);
        var lines = UserSystemFlow.Build(o, xmin, ymin, xmax, ymax);
        Assert.Null(lines.Error);
        Assert.True(lines.Lines.Count >= 15, $"only {lines.Lines.Count} streamlines");
        int sampled = 0;
        foreach (var line in lines.Lines)
            for (int i = 1; i + 1 < line.Count; i += 3)
            {
                var (fx, fy) = field(line[i].X, line[i].Y);
                double fn = Math.Sqrt(fx * fx + fy * fy);
                if (fn < 1e-3) continue;
                double cx = line[i + 1].X - line[i - 1].X, cy = line[i + 1].Y - line[i - 1].Y;
                double cn = Math.Sqrt(cx * cx + cy * cy);
                if (cn < 1e-12) continue;
                double cos = (cx * fx + cy * fy) / (cn * fn);
                Assert.True(cos > 0.999, $"at ({line[i].X:0.###}, {line[i].Y:0.###}) the line runs at {Math.Acos(Math.Min(1, cos)) * 180 / Math.PI:0.##}° to the field");
                sampled++;
            }
        Assert.True(sampled >= 300, $"only {sampled} points sampled");

        // Evenly spread: every point of a coarse grid over the view is near some line.
        double reach = 1.5 * lines.Spacing;
        int near = 0, total = 0;
        for (int gy = 1; gy < 10; gy++)
            for (int gx = 1; gx < 10; gx++)
            {
                double x = xmin + gx * (xmax - xmin) / 10, y = ymin + gy * (ymax - ymin) / 10;
                total++;
                if (lines.Lines.Any(l => l.Any(q => (q.X - x) * (q.X - x) + (q.Y - y) * (q.Y - y) < reach * reach))) near++;
            }
        Assert.True(near >= 0.9 * total, $"only {near} of {total} grid points near a streamline");
    }

    [Fact]
    public void Streamlines_Are_Tangent_To_A_Damped_Duffing_Field()
        => AssertTangent("state x v\nparam damp = 0.2\nx' = v\nv' = -damp*v + x - x^3\nlaunch x v",
                         (x, v) => (v, -0.2 * v + x - x * x * x), "", -2, 2, -1.5, 1.5);

    [Fact]
    public void Streamlines_Read_The_Param_Keys_And_The_Field_Time()
        => AssertTangent("state x y\nparam k = 1\nparam F = 0\nx' = y\ny' = -k*x + F*cos(t)\nlaunch x y",
                         (x, y) => (y, -2.5 * x + 0.7 * Math.Cos(1.3)), "k=2.5 F=0.7 t=1.3 density=16", -2, 2, -2, 2);

    [Fact]
    public void Streamlines_Use_The_Launch_Plane()
        // launch v x: the drawn plane is (v, x), so the field drawn is (v', x').
        => AssertTangent("state x v\nx' = v\nv' = -x - 0.1*v\nlaunch v x",
                         (v, x) => (-x - 0.1 * v, v), "", -2, 2, -2, 2);

    // ── Math Plane 3D: orbit3 user ──

    [Fact]
    public void Orbit3_User_Round_Trips_And_Draws_The_Launch_Pair_Against_Time()
    {
        string q = MathPlaneUserSystem.Quote(Oscillator);
        string text = $"orbit3 o user {q} 1 0 tmax=6 maxstep=0.05";
        Assert.True(MathPlane3DScene.TryParse(text, out var s, out var err), err?.ToString());
        var o = s.Objects.Single();
        Assert.Equal(FractalType.UserSystemBasins, MathPlane3DScene.PathTypeOf(o));
        Assert.True(MathPlane3DScene.TryParse(s.Serialize(), out var s2, out _));
        Assert.Equal(s.Serialize(), s2.Serialize());
        Assert.Equal(new[] { "x", "y", "t" }, MathPlaneUserSystem.PlotNames(o, 1, 3));

        var path = ScatterPath3DTracer.Trace(o, out var perr)!;
        Assert.Null(perr);
        Assert.True(path.Launched);
        foreach (var (x, y, t) in path.Points)
        {
            Assert.Equal(Math.Cos(t), x, 6);
            Assert.Equal(-Math.Sin(t), y, 6);
        }
        Assert.InRange(path.Points[^1].Z, 6.0, 6.1);   // the step that reaches the time limit

        // The same launch in 2D ends in the same fate.
        var flat = ScatterPathTracer.Trace(Only($"trajectory p user {q} 1 0 tmax=6 maxstep=0.05"));
        Assert.Equal(flat.Gate, path.Gate);
        Assert.Equal(flat.Fate, path.Fate);

        Assert.True(MathPlane3DScene.TryParse($"orbit3 o user {q} 1 0 plot=y,t,x", out var s3, out _));
        Assert.Equal(new[] { "y", "t", "x" }, MathPlaneUserSystem.PlotNames(s3.Objects[0], 1, 3));
        Assert.False(MathPlane3DScene.TryParse($"orbit3 o user {q} 1 0 plot=x,y", out _, out var e3));
        Assert.Contains("'plot' takes 3 names", e3!.Message);
    }

    // ── Scripts ──

    [Fact]
    public void A_Script_Moves_A_User_Path_And_Draws_It_Along_The_Way()
    {
        string q = MathPlaneUserSystem.Quote(Oscillator);
        string scene = $"trajectory p user {q} 1 0 tmax=3; flow f {q}; step 2 move p 0 1; with draw p; step 1 hide f";
        Assert.True(MathPlaneScene.TryParse(scene, out var s, out var err), err?.ToString());
        var mid = MathPlaneScript.Evaluate(s, new FractalParameters(), 1.0);
        var moved = mid.Scene.Objects.Single(o => o.Name == "p");
        Assert.Equal(0.5, moved.Coords[0], 9);
        Assert.Equal(0.5, moved.Coords[1], 9);
        Assert.InRange(mid.Reveal!.DrawnFraction("p"), 0.49, 0.51);
        var path = ScatterPathTracer.Trace(moved);
        Assert.Equal((0.5, 0.5), path.Points[0]);   // retraced from the moved launch

        Assert.Contains("'move' takes a point", Err($"flow f {q}; step 1 move f 0 1"));
        Assert.Contains("use 'show' for 'f'", Err($"flow f {q}; step 1 draw f"));
    }

    // ── The backdrop, the render and the command line ──

    [Fact]
    public void The_User_System_Backdrop_Is_The_Basin_Render_Dimmed()
    {
        var (region, p) = Preset("User System - Duffing Wells");
        p.MathPlaneBackdrop = MathPlaneBackdrop.UserSystem;
        p.MathPlaneScene = "axes off; grid off; ticks off";
        Assert.Equal(FractalType.UserSystemBasins, RegionFractalParams.MathPlaneBackdropFamily(MathPlaneBackdrop.UserSystem));
        double cx = region.CenterX, cy = region.CenterY, zoom = region.Zoom;
        var plane = new MathPlaneCalculator(W, H) { CenterX = cx, CenterY = cy, Zoom = zoom, FractalParameters = p };
        plane.Calculate(CancellationToken.None);
        var fam = new UserSystemCalculator(W, H)
        {
            FractalParameters = MathPlaneCalculator.ScatterBackdropParams(FractalType.UserSystemBasins, p),
            ColorMap = plane.ColorMap, MaxIterations = plane.MaxIterations, Quality = plane.Quality, CenterX = cx, CenterY = cy, Zoom = zoom,
        };
        fam.Calculate(CancellationToken.None);
        var want = new uint[W * H];
        MathPlaneCalculator.DimInto(fam.ColorBuffer, want, W, H, flipRows: false);
        Assert.Equal(want, plane.ColorBuffer);
        Assert.True(want.Distinct().Count() >= 3, "a real basin picture");
    }

    [Fact]
    public void A_User_Scene_Travels_Through_The_Command_Line_And_Renders_The_Same_As_A_Poster()
    {
        var (region, p) = Preset("User System - Duffing Wells");
        p.UserSysMaxTime = 40;
        var send = MathPlaneTrajectory.Send(FractalType.UserSystemBasins, p, 0.4, 0.3, region.CenterX, region.CenterY, region.Zoom)!;
        send.Apply(p);
        p.MathPlaneScene += "; flow f " + MathPlaneUserSystem.Quote(RegionFractalParams.UserSysDuffingWellsText) + " density=10 #56B4E9";
        Assert.True(MathPlaneScene.TryParse(p.MathPlaneScene, out var sp, out var perr0), perr0?.ToString());

        var snap = RegionFractalParams.Snapshot(FractalType.MathPlane, p)!;
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.MathPlane, Parameters = p, FamilyParams = snap.ToKeyValues(),
        });
        Assert.DoesNotContain(report.Gaps, g => g.Contains("MathPlane", StringComparison.OrdinalIgnoreCase) || g.Contains("UserSys", StringComparison.OrdinalIgnoreCase));
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var opts, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(opts.Params, FractalType.MathPlane, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        Assert.Equal(MathPlaneBackdrop.UserSystem, q.MathPlaneBackdrop);
        Assert.Equal(p.UserSysText, q.UserSysText);
        Assert.True(MathPlaneScene.TryParse(q.MathPlaneScene, out var sq, out _));
        Assert.Equal(sp.Serialize(), sq.Serialize());

        var live = new MathPlaneCalculator(48, 32) { CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom, FractalParameters = p, ColorMap = new HsvPalette() };
        live.Calculate(CancellationToken.None);
        Assert.Null(live.LastSceneError);
        var cli = new MathPlaneCalculator(48, 32) { CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom, FractalParameters = q, ColorMap = new HsvPalette() };
        cli.Calculate(CancellationToken.None);
        Assert.True(live.ColorBuffer.SequenceEqual(cli.ColorBuffer), "--param render differs from live");
        var req = new PosterRequest
        {
            FractalType = FractalType.MathPlane, Width = 48, Height = 32, CenterX = region.CenterX, CenterY = region.CenterY,
            Zoom = region.Zoom, MaxIterations = live.MaxIterations, Quality = live.Quality, FractalParameters = p, ColorMap = new HsvPalette(),
        };
        var poster = PosterRenderer.RenderToPixels(req, TestContext.Current.CancellationToken, out _, out _);
        Assert.True(live.ColorBuffer.SequenceEqual(poster), "poster differs from live");
    }

    // ── Help ──

    [Fact]
    public void Help_Names_The_New_Statements()
    {
        string plane = HelpTextBundle.MathPlaneText, plane3 = HelpTextBundle.MathPlane3DText, sys = HelpTextBundle.MathUserSystemText;
        foreach (var s in new[] { "trajectory NAME user", "flow NAME", "density=", "plot=", "\\n", "UserSystem", "Jobard" })
            Assert.Contains(s, plane);
        Assert.Contains("orbit3 NAME user", plane3);
        Assert.Contains("press J", sys);
        Assert.Contains("flow", sys);
    }
}
