// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2161 (Physics DSL P1, epic #2159) — User System. Independent checks:
//   • golden twins: Hénon–Heiles and the restricted three-body problem written as system text give
//     the built-in families' fates on >= 99 % of pixels at the same tolerance, and every pixel that
//     differs sits on a basin boundary of the built-in map (a 3x3 neighbour with another fate);
//   • the twins' equations equal the built-in families' hand-written derivatives at random states;
//   • a damped pendulum's energy (computed here from the recorded states, not by the system) never
//     rises along a trace;
//   • t is integrated: x' = cos(t) ends at x0 + sin(T), the last step landing on the time limit;
//   • system text -> params -> --param -> system text is exact (args and a shell-quoted line), and a
//     hand-written --param with the text alone takes the text's declared param values;
//   • the plan's §3.1 driven pendulum renders, its 'section every' line now used (#2165) with no warning;
//   • "Open as user system" of the User Potential / User Hamiltonian defaults renders their fates;
//   • parse errors name the line and column; presets render live = command line = poster; the
//     animation's frames equal the stills; masked AA is exact; help names everything.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Help;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2161UserSystemTests
{
    private static readonly string[] Presets =
    {
        "User System - Driven Pendulum", "User System - Damped Pendulum Wells",
        "User System - Henon-Heiles Twin", "User System - Three-Body Twin",
    };

    private static UserSystemCalculator Render(FractalParameters p, double cx, double cy, double zoom, int w, int h,
                                               UserSystemCalculator? reuse = null)
    {
        var c = reuse ?? new UserSystemCalculator(w, h) { ColorMap = new HsvPalette() };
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
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                        if (reference[yy * w + xx] != reference[i]) { boundary = true; break; }
                    }
                if (!boundary) off++;
            }
        return (differ, off);
    }

    // ── Golden twins ──

    [Fact]
    public void Henon_Heiles_Twin_Gives_The_Built_In_Section_Fates()
    {
        const int w = 120, h = 80;
        var mine = Render(WithText(RegionFractalParams.UserSysHenonHeilesText), 0.2, 0.0, 1.6, w, h);
        Assert.Null(mine.LastError);
        var hp = new FractalParameters { HenonHeilesView = HenonHeilesView.Section };
        var hh = new HenonHeilesCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = hp, CenterX = 0.2, CenterY = 0.0, Zoom = 1.6 };
        hh.Calculate(TestContext.Current.CancellationToken);
        var (differ, off) = Compare(mine.GateBuffer, hh.ExitBuffer, w, h);
        Assert.True(differ <= w * h / 100, $"{differ} of {w * h} pixels differ from the Henon-Heiles section");
        Assert.Equal(0, off);
        Assert.Equal(3, mine.GateBuffer.Distinct().Count(g => g >= 0));
        Assert.Contains(mine.GateBuffer, g => g == UserSystemCalculator.ForbiddenGate);
    }

    [Fact]
    public void Three_Body_Twin_Gives_The_Built_In_Fates()
    {
        const int w = 120, h = 80;
        var mine = Render(WithText(RegionFractalParams.UserSysThreeBodyText, r => RegionFractalParams.UserSysThreeBodySettings(r)),
                          0.0, 0.0, 1.0, w, h);
        Assert.Null(mine.LastError);
        var tb = new ThreeBodyCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = new FractalParameters(), CenterX = 0.0, CenterY = 0.0, Zoom = 1.0 };
        tb.Calculate(TestContext.Current.CancellationToken);
        var (differ, off) = Compare(mine.GateBuffer, tb.GateBuffer, w, h);
        Assert.True(differ <= w * h / 100, $"{differ} of {w * h} pixels differ from the built-in three-body fates");
        Assert.Equal(0, off);
        Assert.True(mine.GateBuffer.Distinct().Count(g => g >= 0) >= 3);
    }

    [Fact]
    public void Twin_Equations_Equal_The_Hand_Written_Derivatives()
    {
        var rng = new Random(2161);
        var hhModel = UserSystemModel.For(RegionFractalParams.UserSysHenonHeilesText);
        var tbModel = UserSystemModel.For(RegionFractalParams.UserSysThreeBodyText);
        Assert.Null(hhModel.Error); Assert.Null(tbModel.Error);
        Assert.False(hhModel.CarriesTime); Assert.False(tbModel.CarriesTime);
        double[] s = new double[4], mine = new double[4], theirs = new double[4];
        for (int trial = 0; trial < 200; trial++)
        {
            for (int k = 0; k < 4; k++) s[k] = rng.NextDouble() * 2.4 - 1.2;
            Eval(hhModel, s, new[] { 0.25 }, mine);
            default(HenonHeilesSystem).Derivative(s, theirs);
            for (int k = 0; k < 4; k++) Assert.Equal(theirs[k], mine[k], 1e-12);
            Eval(tbModel, s, new[] { 0.5, 3.0 }, mine);
            new ThreeBodySystem { Mu = 0.5 }.Derivative(s, theirs);
            for (int k = 0; k < 4; k++) Assert.True(Math.Abs(theirs[k] - mine[k]) <= 1e-12 * Math.Max(1, Math.Abs(theirs[k])), $"three-body {k}: {mine[k]} vs {theirs[k]}");
        }
    }

    private static void Eval(UserSystemModel m, double[] s, double[] prms, double[] ds)
    {
        var v = new double[m.VarCount];
        for (int k = 0; k < m.N; k++) v[k] = s[k];
        for (int k = 0; k < prms.Length; k++) v[m.N + 1 + k] = prms[k];
        var sys = new UserSystemSystem { Model = m, Vars = v, Out = new double[16] };
        sys.Derivative(s, ds);
    }

    // ── Physics checks ──

    [Fact]
    public void A_Damped_Pendulums_Energy_Never_Rises()
    {
        var p = WithText(RegionFractalParams.UserSysDampedPendulumText);
        p.UserSysMaxTime = 40;
        p.UserSysTolerance = 1e-11;   // integrator error far below the damping per step
        var scene = UserSystemScene.Build(p);
        Assert.Null(scene.Model.Error);
        Span<double> s = stackalloc double[16];
        foreach (var (th, om) in new[] { (0.5, 0.0), (-2.0, 1.5), (3.0, 2.5), (0.1, -3.0) })
        {
            var rec = new ScatterPathRecorder(2);
            var o = scene.Trace(th, om, s, ref rec);
            Assert.True(o.Valid);
            Assert.True(rec.Count > 20);
            double E(int i) => 0.5 * rec[i, 1] * rec[i, 1] - Math.Cos(rec[i, 0]);   // the test's own energy
            for (int i = 1; i < rec.Count; i++)
                Assert.True(E(i) <= E(i - 1) + 1e-9, $"launch ({th}, {om}): energy rose at state {i}: {E(i - 1)} -> {E(i)}");
            Assert.True(E(rec.Count - 1) < E(0) - 0.1, "the energy should fall well below its start");
            s[0] = rec[0, 0]; s[1] = rec[0, 1];
            Assert.Equal(E(0), scene.EnergyAt(s, 0), 1e-12);   // the declared energy is the same quantity
        }
    }

    [Fact]
    public void Time_Is_Integrated_And_The_Last_Step_Lands_On_The_Limit()
    {
        const string text = "state x y\nx' = cos(t)\ny' = 0\nlaunch x y\nclassify 0";
        var p = WithText(text);
        p.UserSysMaxTime = 7.3;
        var scene = UserSystemScene.Build(p);
        Assert.True(scene.Model.CarriesTime);
        Assert.Equal(3, scene.Model.Dimension);
        Span<double> s = stackalloc double[16];
        var o = scene.Trace(0.25, -1.0, s);
        Assert.True(o.Valid);
        Assert.True(o.Classified);
        Assert.Equal(7.3, o.Time, 1e-12);
        Assert.Equal(7.3, s[2], 1e-12);
        Assert.Equal(0.25 + Math.Sin(7.3), s[0], 1e-7);
        Assert.Equal(-1.0, s[1]);
    }

    [Fact]
    public void Exit_Rules_Classify_And_Forbid_Follow_Their_Definitions()
    {
        const string text = "state x y\nparam k = 1 [0, 2]\nx' = k*x\ny' = 0\nlaunch x y\n" +
                            "forbid if abs(y) > 0.9\nexit -1 if x > 1     // negative fate: keeps going\n" +
                            "exit if x > 2\nexit 5 if x < -2\nclassify y > 0 ? 3 : -1";
        var p = WithText(text);
        p.UserSysMaxTime = 10;
        var scene = UserSystemScene.Build(p);
        Assert.Null(scene.Model.Error);
        Span<double> s = stackalloc double[16];
        Assert.False(scene.Trace(0.5, 0.95, s).Valid);                 // forbidden
        Assert.Equal(1, scene.Trace(0.5, 0.0, s).Gate);                 // x grows past 2: the second exit (number 1)
        Assert.Equal(5, scene.Trace(-0.5, 0.0, s).Gate);                // fate expression
        var still = scene.Trace(0.0, 0.5, s);                           // x stays 0: classify at the limit
        Assert.Equal(3, still.Gate); Assert.True(still.Classified);
        Assert.Equal(-1, scene.Trace(0.0, -0.5, s).Gate);               // classify negative: no fate
        p.UserSysP0 = 0.0;                                              // k = 0 via the slot: nothing moves
        Assert.Equal(-1, UserSystemScene.Build(p).Trace(0.5, -0.5, s).Gate);
        Assert.Same(scene.Model, UserSystemScene.Build(p).Model);       // a param change does not recompile
    }

    // ── Parsing ──

    [Theory]
    [InlineData("state x y\nx' = vx\ny' = 0", "Unknown identifier 'vx' at line 2, col 6")]
    [InlineData("state x y\nx' = y\n", "No equation for 'y'")]
    [InlineData("state x y\nx' = s\ny' = 0\nlet s = 2", "'s' at line 2, col 6 is a let declared further down (line 4)")]
    [InlineData("state x y\nparam a = 5 [0, 1]\nx' = a\ny' = 0", "outside its range")]
    [InlineData("state x y\nx' = y\nx' = 1\ny' = 0", "already has an equation (line 2)")]
    [InlineData("state x sin\nx' = 1\nsin' = 0", "reserved word or function name")]
    [InlineData("state x y\nhamiltonian H = x^2 + y^2\nx' = 1", "the hamiltonian (line 2) already gives this equation")]
    [InlineData("state x y z\npotential V = x^2", "needs an even number of state variables")]
    [InlineData("state x y\nx' = 1\ny' = 0\nattractor A at 0 0", "needs a radius")]   // #2165 checks: S2165UserSystemP6Tests
    [InlineData("state x y\nx' = 1\ny' = 0\nlaunch x x", "two different state variables")]
    [InlineData("state x y\nx' = 1\ny' = 0\ninit x = 1", "is a pixel axis")]
    [InlineData("state x y\nx' = d(x^2, 3)\ny' = 0", "must be a variable name")]
    [InlineData("state x y\nx' = 1\ny' = 0\nexti if x > 1", "Did you mean 'exit'?")]
    public void Errors_Name_The_Line_And_Column(string text, string expected)
    {
        Assert.False(RealSystem.TryParse(text, out _, out var err));
        Assert.Contains(expected, err);
    }

    [Fact]
    public void Shorthands_Derivatives_Lets_And_Semicolons_Parse_As_Documented()
    {
        // potential: x' = vx, vx' = -dV/dx; extra terms with +=; d() of a let; ';' between statements;
        // a block right-hand side keeps its own ';'.
        const string text = "state x y vx vy; param c = 0.3\nlet r2 = x^2 + y^2\npotential V = r2/2 + x^2*y\n" +
                            "vx' += -c*vx; vy' += -c*vy\nenergy = var k = (vx^2 + vy^2)/2; return k + V\nlaunch x y";
        Assert.True(RealSystem.TryParse(text, out var sys, out var err), err);
        Assert.Equal(RealSystemShorthand.Potential, sys!.Shorthand);
        Assert.Equal(new[] { "x", "y", "vx", "vy", "t", "c" }, sys.Variables);
        var at = new[] { 0.3, -0.7, 0.2, 0.5, 0.0, 0.3 };
        Assert.Equal(0.2, sys.Rates[0].Eval(at), 12);
        Assert.Equal(-(0.3 + 2 * 0.3 * -0.7) - 0.3 * 0.2, sys.Rates[2].Eval(at), 12);
        Assert.Equal(-(-0.7 + 0.3 * 0.3) - 0.3 * 0.5, sys.Rates[3].Eval(at), 12);
        Assert.Equal((0.04 + 0.25) / 2 + (0.09 + 0.49) / 2 + 0.09 * -0.7, sys.Energy!.Eval(at), 12);
        Assert.False(sys.UsesTime);
        // hamiltonian: q' = dH/dp, p' = -dH/dq; the energy defaults to H.
        Assert.True(RealSystem.TryParse("state q p\nhamiltonian H = p^2/2 + q^4/4", out var ham, out err), err);
        Assert.Equal(1.5, ham!.Rates[0].Eval(new[] { 2.0, 1.5, 0 }), 12);
        Assert.Equal(-8.0, ham.Rates[1].Eval(new[] { 2.0, 1.5, 0 }), 12);
        Assert.Equal(1.5 * 1.5 / 2 + 4.0, ham.Energy!.Eval(new[] { 2.0, 1.5, 0 }), 12);
    }

    [Fact]
    public void The_Plans_Driven_Pendulum_Renders()
    {
        // Docs/Technical/Physics-DSL-DesignPlan.md §3.1, as written there.
        const string text =
            "// Driven, damped pendulum (illustrative syntax, not final)\n" +
            "state theta omega                 // state variables, dimension <= 16\n" +
            "param gamma = 0.1  [0, 1]         // named constant: slider range, animatable\n" +
            "param F     = 1.2  [0, 3]\n" +
            "param w     = 0.67 [0, 3]\n" +
            "let   s = sin(theta)              // shared definition, visible below\n" +
            "theta' = omega\n" +
            "omega' = -gamma*omega - s + F*cos(w*t)\n" +
            "energy = omega^2/2 - cos(theta)   // monitored, not enforced\n" +
            "launch theta omega                // pixel axes: two state variables\n" +
            "exit if abs(theta) > 40*pi        // optional fate rule (as today)\n" +
            "section every 2*pi/w              // optional stroboscopic sampling for driven systems\n";
        var p = WithText(text);
        Assert.Equal(0.1, p.UserSysP0); Assert.Equal(1.2, p.UserSysP1); Assert.Equal(0.67, p.UserSysP2);
        var c = Render(p, 0, 0, 0.557, 48, 27);
        Assert.Null(c.LastError);
        Assert.Null(c.LastPrecisionLabel);   // #2165: 'section every' is used, so no warning
        Assert.Contains(c.GateBuffer, g => g == 0);
        Assert.DoesNotContain(c.ColorBuffer, px => px == UserSystemCalculator.ErrorColor);
    }

    [Fact]
    public void The_Default_Slots_Are_The_Default_Texts_Params()
    {
        var p = new FractalParameters();
        Assert.True(RealSystem.TryReadParams(p.UserSysText, out var ps, out var err), err);
        for (int k = 0; k < RealSystem.ParamSlots; k++)
            Assert.Equal(k < ps.Count ? ps[k].Value : 0.0, p.GetUserSysSlot(k));
        Assert.True(RealSystem.TryParse(p.UserSysText, out var sys, out err), err);
        Assert.Empty(sys!.Warnings);
    }

    [Fact]
    public void A_Bad_Text_Paints_The_Error_Colour_And_Says_Where()
    {
        var p = new FractalParameters { UserSysText = "state x y\nx' = 1\ny' = foo" };
        var c = Render(p, 0, 0, 1, 16, 10);
        Assert.Contains("line 3, col 6", c.LastError);
        Assert.Equal(c.LastError, c.LastPrecisionLabel);
        Assert.All(c.ColorBuffer, px => Assert.Equal(UserSystemCalculator.ErrorColor, px));
    }

    // ── Conversion ("Open as user system") ──

    [Fact]
    public void Converted_User_Potential_And_User_Hamiltonian_Defaults_Give_The_Same_Fates()
    {
        const int w = 96, h = 60;
        var up = new FractalParameters();
        var upCalc = new UserPotentialCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = up, CenterX = 0.0, CenterY = -0.25, Zoom = 0.85 };
        upCalc.Calculate(TestContext.Current.CancellationToken);
        var target = new FractalParameters();
        target.UserSysText = UserSystemConvert.FromUserPotential(up, target, out var notes);
        target.ResetUserSysSlots();
        Assert.Empty(notes);
        var mine = Render(target, 0.0, -0.25, 0.85, w, h);
        Assert.Null(mine.LastError);
        var (differ, off) = Compare(mine.GateBuffer, upCalc.GateBuffer, w, h);
        Assert.True(differ <= w * h / 100, $"User Potential: {differ} of {w * h} pixels differ");
        Assert.Equal(0, off);

        var uh = new FractalParameters();
        var uhCalc = new UserHamiltonianCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = uh, CenterX = 0.2, CenterY = 0.0, Zoom = 1.6 };
        uhCalc.Calculate(TestContext.Current.CancellationToken);
        target = new FractalParameters();
        target.UserSysText = UserSystemConvert.FromUserHamiltonian(uh, target, out notes);
        target.ResetUserSysSlots();
        Assert.Empty(notes);
        mine = Render(target, 0.2, 0.0, 1.6, w, h);
        Assert.Null(mine.LastError);
        (differ, off) = Compare(mine.GateBuffer, uhCalc.GateBuffer, w, h);
        Assert.True(differ <= w * h / 100, $"User Hamiltonian: {differ} of {w * h} pixels differ");
        Assert.Equal(0, off);
    }

    [Fact]
    public void Converted_Copenhagen_Presets_Parse_And_Say_What_Was_Dropped()
    {
        foreach (var name in new[] { "User Potential - Copenhagen Problem", "User Hamiltonian - Copenhagen Canonical" })
        {
            var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
            var p = new FractalParameters();
            region.Params!.ApplyTo(p);
            var t = new FractalParameters();
            t.UserSysText = region.FractalType == FractalType.UserPotentialBasins
                ? UserSystemConvert.FromUserPotential(p, t, out _)
                : UserSystemConvert.FromUserHamiltonian(p, t, out _);
            Assert.True(RealSystem.TryParse(t.UserSysText, out _, out var err), $"{name}: {err}");
        }
        var proj = new FractalParameters { UserHamProjectEvery = 12 };
        var text = UserSystemConvert.FromUserHamiltonian(proj, new FractalParameters(), out var notes);
        Assert.Single(notes);
        Assert.Contains("// Constraint projection", text);
        Assert.True(RealSystem.TryParse(text, out _, out var e2), e2);
    }

    // ── Batch, presets, animation, AA, help ──

    private static (FractalRegion Region, FractalParameters P) Preset(string name)
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        Assert.Equal(FractalType.UserSystemBasins, region.FractalType);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return (region, p);
    }

    private static FractalParameters ViaCommandLine(FractalParameters p, bool throughShell = false)
    {
        var snap = RegionFractalParams.Snapshot(FractalType.UserSystemBasins, p)!;
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.UserSystemBasins, Parameters = p, FamilyParams = snap.ToKeyValues(),
        });
        Assert.DoesNotContain(report.Gaps, g => g.Contains("UserSys", StringComparison.OrdinalIgnoreCase));
        var args = throughShell ? Tokenize(report.Command).Skip(2).ToArray() : report.Args.ToArray();
        Assert.True(BatchOptions.TryParse(args, 0, out var o, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, FractalType.UserSystemBasins, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        return q;
    }

    // Split a command line the way a shell would, honouring double quotes and \" (as UserCodeSourceTests).
    private static IEnumerable<string> Tokenize(string cmd)
    {
        var sb = new System.Text.StringBuilder();
        bool inQuote = false, any = false;
        for (int i = 0; i < cmd.Length; i++)
        {
            char c = cmd[i];
            if (c == '\\' && inQuote && i + 1 < cmd.Length && cmd[i + 1] == '"') { sb.Append('"'); i++; continue; }
            if (c == '"') { inQuote = !inQuote; any = true; continue; }
            if (c == ' ' && !inQuote)
            {
                if (sb.Length > 0 || any) { yield return sb.ToString(); sb.Clear(); any = false; }
                continue;
            }
            sb.Append(c);
        }
        if (sb.Length > 0 || any) yield return sb.ToString();
    }

    [Fact]
    public void Text_Params_And_Settings_Survive_The_Region_Snapshot_And_The_Command_Line()
    {
        var p = new FractalParameters
        {
            UserSysText = RegionFractalParams.UserSysThreeBodyText + "\n/* a \"quoted\" note; with a semicolon */\n",
            UserSysP0 = 0.31, UserSysP1 = 3.07, UserSysP2 = -4.5, UserSysP3 = 1e-7, UserSysP4 = 123.25,
            UserSysP5 = -0.0, UserSysP6 = 6, UserSysP7 = 7.000000000000001,
            UserSysMaxTime = 77, UserSysTolerance = 3e-9, UserSysMaxStep = 0.07, UserSysInitialStep = 0.003,
            UserSysStepBudget = 123457, AdaptiveAa = true,
        };
        foreach (bool shell in new[] { false, true })
        {
            var q = ViaCommandLine(p, shell);
            foreach (var prop in typeof(FractalParameters).GetProperties().Where(x => x.Name.StartsWith("UserSys", StringComparison.Ordinal)))
                Assert.Equal(prop.GetValue(p), prop.GetValue(q));
            Assert.Equal(p.UserSysText, q.UserSysText);   // exact, newlines and quotes included
        }
        Assert.True(AdaptiveAaCapabilities.Supports(FractalType.UserSystemBasins));
    }

    [Fact]
    public void A_Hand_Written_Text_Param_Takes_The_Declared_Values()
    {
        var pairs = new[] { new KeyValuePair<string, string>("UserSysText", RegionFractalParams.UserSysThreeBodyText),
                            new KeyValuePair<string, string>("UserSysP1", "3.2") };
        var q = new FractalParameters { UserSysP0 = 99, UserSysP2 = 42 };   // leftovers from another system
        RegionFractalParams.FromKeyValues(pairs, FractalType.UserSystemBasins, out var err)!.ApplyTo(q);
        Assert.Null(err);
        Assert.Equal(0.5, q.UserSysP0);   // declared mu
        Assert.Equal(3.2, q.UserSysP1);   // given
        Assert.Equal(0.0, q.UserSysP2);   // no third param
    }

    [Fact]
    public void Every_Preset_Renders_The_Same_Live_From_The_Command_Line_And_As_A_Poster()
    {
        foreach (var name in Presets)
        {
            var (region, p) = Preset(name);
            var live = Render(p, region.CenterX, region.CenterY, region.Zoom, 48, 32);
            Assert.Null(live.LastError);
            Assert.Null(live.LastPrecisionLabel);   // no warnings in the presets
            var cli = Render(ViaCommandLine(p), region.CenterX, region.CenterY, region.Zoom, 48, 32);
            Assert.True(live.ColorBuffer.SequenceEqual(cli.ColorBuffer), $"{name}: --param render differs from live");
            var req = new PosterRequest
            {
                FractalType = FractalType.UserSystemBasins, Width = 48, Height = 32,
                CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom, MaxIterations = live.MaxIterations,
                Quality = QualityPreset.Standard, FractalParameters = p, ColorMap = new HsvPalette(),
            };
            var poster = PosterRenderer.RenderToPixels(req, TestContext.Current.CancellationToken, out _, out _);
            Assert.True(live.ColorBuffer.SequenceEqual(poster), $"{name}: poster differs from live");
            Assert.True(live.GateBuffer.Distinct().Count(e => e >= 0) >= 2, $"{name}: fewer than two fates in frame");
        }
    }

    [Fact]
    public void Animated_Frames_Equal_The_Stills()
    {
        var lib = AnimationLibrary.Instance;
        lib.Load();
        var (region, p0) = Preset("User System - Driven Pendulum");
        var anim = lib.GetByName(region.AnimationName!)!;
        var animatable = FractalAnimatableParamsMap.For(FractalType.UserSystemBasins).Select(d => d.ParamName).ToHashSet();
        Assert.All(anim.Tracks, t => Assert.Contains(t.ParamName, animatable));
        var video = p0.Clone();
        UserSystemCalculator? calc = null;
        var seen = new List<double>();
        foreach (int frame in new[] { 0, 9, 17, 26 })
        {
            anim.ApplyAt(video, frame / 2.0);
            seen.Add(video.UserSysP1);
            calc = Render(video, region.CenterX, region.CenterY, region.Zoom, 40, 24, calc);
            var frameColours = (uint[])calc.ColorBuffer.Clone();
            var still = p0.Clone();
            still.UserSysP1 = video.UserSysP1;
            var stillCalc = Render(ViaCommandLine(still), region.CenterX, region.CenterY, region.Zoom, 40, 24);
            Assert.True(frameColours.SequenceEqual(stillCalc.ColorBuffer), $"F = {video.UserSysP1}: frame {frame} differs");
        }
        Assert.True(seen.Distinct().Count() >= 3);
    }

    [Fact]
    public void A_Masked_Frame_Matches_The_Full_Frame_There()
    {
        var (region, p) = Preset("User System - Damped Pendulum Wells");
        const int w = 48, h = 30;
        var full = Render(p, region.CenterX, region.CenterY, region.Zoom, w, h);
        var masked = Render(p, region.CenterX, region.CenterY, region.Zoom, w, h);
        Array.Fill(masked.ColorBuffer, 0x12345678u);
        var mask = new byte[w * h];
        var rng = new Random(2161);
        for (int i = 0; i < mask.Length; i++) mask[i] = (byte)(rng.Next(3) == 0 ? 1 : 0);
        masked.PixelMask = mask;
        masked.Calculate(TestContext.Current.CancellationToken);
        masked.PixelMask = null;
        for (int i = 0; i < mask.Length; i++)
            Assert.Equal(mask[i] != 0 ? full.ColorBuffer[i] : 0x12345678u, masked.ColorBuffer[i]);
    }

    [Fact]
    public void Help_Names_Every_Preset_Animation_Statement_And_Source()
    {
        string help = HelpTextBundle.MathUserSystemText;
        Assert.All(Presets, n => Assert.Contains(n, help));
        Assert.Contains("User System: pendulum forcing", help);
        foreach (var word in new[] { "state", "param", "let", "potential", "hamiltonian", "energy", "launch", "init",
                                     "forbid if", "exit if", "classify", "maxstep", "section every", "d(f, v)" })
            Assert.Contains(word, help);
        Assert.Contains("Baker & Gollub", help);
        Assert.Contains("Henon & Heiles 1964", help);
        Assert.Contains("UserSysText", help);
    }
    [Fact]
    public void Panel_Sliders_Follow_The_Param_Lines()
    {
        var p = new FractalParameters();
        var vm = new FractalParamsViewModel(FractalType.UserSystemBasins, p);
        int fired = 0;
        vm.ParamChanged += () => fired++;
        Assert.True(vm.IsUserSystemBasins);
        Assert.False(vm.UserSysCanOpenAs);
        Assert.Equal(ParamsTemplate.PhysicsBasins, ParamsFormRegistry.TemplateFor(FractalType.UserSystemBasins));
        Assert.Equal(new[] { "gamma", "F", "w" }, vm.UserSysSliders.Select(r => r.Name));
        Assert.Equal((0.0, 3.0), (vm.UserSysSliders[1].Min, vm.UserSysSliders[1].Max));
        Assert.Equal("UserSysP1", vm.UserSysSliders[1].SlotKey);
        Assert.Equal("", vm.UserSysError);

        vm.UserSysSliders[0].Value = 0.3;
        vm.UserSysSliders[1].Value = 1.4;
        Assert.Equal((0.3, 1.4), (p.UserSysP0, p.UserSysP1));
        Assert.Equal(2, fired);

        // Renaming slot 2 resets only that slot (to the new declared value); gamma and F keep theirs.
        vm.UserSysText = p.UserSysText.Replace("param w     = 0.67 [0, 3]", "param nu = 0.9 [0, 2]", StringComparison.Ordinal)
                                      .Replace("cos(w*t)", "cos(nu*t)", StringComparison.Ordinal);
        Assert.Equal(new[] { "gamma", "F", "nu" }, vm.UserSysSliders.Select(r => r.Name));
        Assert.Equal((0.3, 1.4, 0.9), (p.UserSysP0, p.UserSysP1, p.UserSysP2));
        Assert.Equal("", vm.UserSysError);

        // A mistake further down keeps the sliders and names its line.
        vm.UserSysText = vm.UserSysText + "\nexit if (";
        Assert.Contains("line 13", vm.UserSysError);
        Assert.Equal(3, vm.UserSysSliders.Count);
        Assert.Equal(1.4, p.UserSysP1);

        // A note shows as a note, not an error (#2165 made 'section every' work, so a params overflow
        // is the note now).
        vm.UserSysText = "state x v\n" + string.Concat(Enumerable.Range(0, 9).Select(k => $"param q{k} = 0\n")) + "x' = v\nv' = -x";
        Assert.Equal("", vm.UserSysError);
        Assert.Contains("keep their declared values", vm.UserSysNotes);
        Assert.Equal(8, vm.UserSysSliders.Count);
    }

    [Fact]
    public void Open_As_User_System_From_The_Potential_And_Hamiltonian_Panels()
    {
        foreach (var type in new[] { FractalType.UserPotentialBasins, FractalType.UserHamiltonianBasins })
        {
            var p = new FractalParameters();
            var vm = new FractalParamsViewModel(type, p);
            Assert.True(vm.UserSysCanOpenAs);
            int raised = 0;
            vm.OpenAsUserSystemRequested += () => raised++;
            vm.OpenAsUserSystem();
            Assert.Equal(1, raised);
            var fresh = new FractalParameters();
            string expect = type == FractalType.UserPotentialBasins
                ? UserSystemConvert.FromUserPotential(fresh, new FractalParameters(), out _)
                : UserSystemConvert.FromUserHamiltonian(fresh, new FractalParameters(), out _);
            Assert.Equal(expect, p.UserSysText);
            Assert.True(RealSystem.TryParse(p.UserSysText, out _, out var err), err);
            Assert.True(RealSystem.TryReadParams(p.UserSysText, out var ps, out _));
            for (int k = 0; k < RealSystem.ParamSlots; k++)
                Assert.Equal(k < ps.Count ? ps[k].Value : 0.0, p.GetUserSysSlot(k));
            Assert.Equal(type == FractalType.UserPotentialBasins ? p.UserPotentialMaxTime : p.UserHamMaxTime, p.UserSysMaxTime);
            Assert.Equal(p.UserSysText, vm.UserSysText);
        }
    }
}
