// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2257 — Physics Lab P5c: the shared User System inspector sections, the fate colours and the
// colourings (Fate, Time to fate, Steps, Energy drift).
//
// Independent checks (issue done-when):
//  - a render with UserSysFateColors puts exactly those colours on the fates (read back per pixel
//    against the calculator's gate buffer and the hex typed in the test);
//  - with no overrides the fates get the board-43 palette (hex literals from the issue, not the code);
//  - the default palette keeps min ΔE76 ≥ 25 between entries under protan, deutan and tritan
//    simulation (Machado et al. 2009, CvdSimulation) — CIELAB recomputed here;
//  - every new key round-trips through save / load and the Command builder (--param), with the
//    same pixels;
//  - energy drift: the measured relative drift equals |E_end − E_0| / |E_0| from the energy formula
//    evaluated here; an undamped system conserves it (tiny drift), a damped one does not;
//  - the legend's shares equal a direct count of the gate buffer.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(S2255Collection.Name)]
public sealed class S2257PhysicsLabSectionsTests
{
    private const int W = 40, H = 26;

    /// <summary>Design board 43 / issue #2257, typed here (not read from the code).</summary>
    private static readonly string[] Board43 = { "#4881F2", "#F28518", "#8C4D81", "#E0F285", "#85F2BB", "#1313BF", "#818C4D" };
    private const string NoFateHex = "#2A2A2A";

    private static FractalParameters Preset(string name, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        var p = new FractalParameters();
        region.ApplyFamilyParams(p);
        return p;
    }

    private static UserSystemCalculator Render(FractalParameters p, FractalRegion r, IColorMap? map = null)
    {
        var c = new UserSystemCalculator(W, H) { ColorMap = map ?? new HsvPalette(), FractalParameters = p, CenterX = r.CenterX, CenterY = r.CenterY, Zoom = r.Zoom };
        c.Calculate(TestContext.Current.CancellationToken);
        return c;
    }

    private static uint Rgb(string hex) => 0xFF000000u | Convert.ToUInt32(hex.TrimStart('#'), 16);

    // ── Fate colours ──

    [Fact]
    public void UserSysFateColors_Puts_Exactly_Those_Colours_On_The_Fates()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 40;
        p.UserSysShadeByTime = 0;              // flat fate colours
        p.UserSysFateColors = "#102030,#A0B0C0";
        p.UserSysNoFateColor = "#556677";
        var c = Render(p, region);
        int[] seen = new int[3];
        for (int i = 0; i < W * H; i++)
        {
            int g = c.GateBuffer[i];
            if (g == 0) { Assert.Equal(Rgb("#102030"), c.ColorBuffer[i]); seen[0]++; }
            else if (g == 1) { Assert.Equal(Rgb("#A0B0C0"), c.ColorBuffer[i]); seen[1]++; }
            else if (g == -1) { Assert.Equal(Rgb("#556677"), c.ColorBuffer[i]); seen[2]++; }
        }
        Assert.True(seen[0] > 0 && seen[1] > 0, $"both wells drawn: {seen[0]} / {seen[1]}");
    }

    [Fact]
    public void Without_Overrides_The_Fates_Get_The_Board_43_Palette()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 40;
        p.UserSysShadeByTime = 0;
        Assert.Equal("", p.UserSysFateColors);
        var c = Render(p, region);
        for (int i = 0; i < W * H; i++)
        {
            int g = c.GateBuffer[i];
            if (g >= 0) Assert.Equal(Rgb(Board43[g % 7]), c.ColorBuffer[i]);
            else if (g == -1) Assert.Equal(Rgb(NoFateHex), c.ColorBuffer[i]);
        }
        // And the palette the UI offers is the same list.
        Assert.Equal(Board43, UserSystemFatePalette.Default.Select(UserSystemFatePalette.Hex).ToArray());
        Assert.Equal(NoFateHex, UserSystemFatePalette.Hex(UserSystemFatePalette.NoFate));
    }

    [Fact]
    public void Shade_By_Time_Darkens_Later_Outcomes_Only_By_The_Set_Amount()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 40;
        p.UserSysShadeByTime = 0.5;
        var scene = UserSystemScene.Build(p);
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        var (a, b) = UserSystemCalculator.PlaneAt(W / 2 + 0.5, H / 2 + 0.5, W, H, region.CenterX, region.CenterY, region.Zoom);
        var o = scene.Trace(a, b, s);
        Assert.True(o.Gate >= 0);
        var c = Render(p, region);
        uint got = c.ColorBuffer[(H / 2) * W + W / 2];
        double frac = Math.Clamp(Math.Log(1 + o.Time) / Math.Log(1 + 40.0), 0, 1);
        double k = 1 - 0.5 * frac;
        uint baseRgb = Rgb(Board43[o.Gate]);
        int Ch(uint v, int sh) => (int)((v >> sh) & 0xFF);
        foreach (int sh in new[] { 16, 8, 0 })
            Assert.InRange(Ch(got, sh), (int)(Ch(baseRgb, sh) * k) - 1, (int)(Ch(baseRgb, sh) * k) + 1);
    }

    [Fact]
    public void The_Default_Palette_Stays_Distinct_Under_Colour_Vision_Deficiency()
    {
        var cols = Board43.Append(NoFateHex).Select(h => ((byte)(Rgb(h) >> 16), (byte)(Rgb(h) >> 8), (byte)Rgb(h))).ToArray();
        foreach (var type in new[] { CvdType.Protan, CvdType.Deutan, CvdType.Tritan })
        {
            var lab = cols.Select(c => CieLab(CvdSimulation.Simulate(c.Item1, c.Item2, c.Item3, type))).ToArray();
            double min = double.MaxValue;
            for (int i = 0; i < lab.Length; i++)
                for (int j = i + 1; j < lab.Length; j++)
                    min = Math.Min(min, Math.Sqrt(Sq(lab[i].L - lab[j].L) + Sq(lab[i].A - lab[j].A) + Sq(lab[i].B - lab[j].B)));
            Assert.True(min >= 25, $"{type}: min ΔE76 {min:F1}");
        }
        // No yellow #FFCC00 (reserved for warnings and errors).
        Assert.DoesNotContain("#FFCC00", Board43);
    }

    private static double Sq(double v) => v * v;

    // sRGB (D65) → XYZ → CIELAB, the CIE formulas as written up by Bruce Lindbloom
    // (brucelindbloom.com, Eqn_RGB_to_XYZ / Eqn_XYZ_to_Lab; Docs/Resources-Bibliography.md).
    private static (double L, double A, double B) CieLab((byte r, byte g, byte b) c)
    {
        static double Lin(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        double r = Lin(c.r), g = Lin(c.g), b = Lin(c.b);
        double X = 0.4124564 * r + 0.3575761 * g + 0.1804375 * b;
        double Y = 0.2126729 * r + 0.7151522 * g + 0.0721750 * b;
        double Z = 0.0193339 * r + 0.1191920 * g + 0.9503041 * b;
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (24389.0 / 27 * t + 16) / 116;
        double fx = F(X / 0.95047), fy = F(Y), fz = F(Z / 1.08883);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    [Fact]
    public void Fate_Colour_List_Editing_Keeps_Other_Fates_And_Drops_Trailing_Defaults()
    {
        Assert.Equal(",#123456", UserSystemFatePalette.WithColour("", 1, "#123456"));
        Assert.Equal("#ABCDEF,#123456", UserSystemFatePalette.WithColour(",#123456", 0, "abcdef"));
        Assert.Equal("#ABCDEF", UserSystemFatePalette.WithColour("#ABCDEF,#123456", 1, null));
        Assert.Equal("", UserSystemFatePalette.WithColour("#ABCDEF", 0, ""));
        Assert.Null(UserSystemFatePalette.ParseColour("#12345"));
        Assert.Equal(Rgb("#4881F2"), UserSystemFatePalette.ColourFor(0, UserSystemFatePalette.ParseList("not-a-colour")));
    }

    // ── Colourings ──

    [Fact]
    public void Time_And_Steps_Colourings_Put_The_Channel_Through_The_Palette()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 40;
        p.UserSysChannelScale = 0.5;
        var map = new HsvPalette();
        var scene = UserSystemScene.Build(p);
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        int px = W / 3, py = H / 2, idx = py * W + px;
        var (a, b) = UserSystemCalculator.PlaneAt(px + 0.5, py + 0.5, W, H, region.CenterX, region.CenterY, region.Zoom);
        var o = scene.Trace(a, b, s);
        Assert.True(o.Gate >= 0);

        p.UserSysColourBy = UserSystemColourBy.TimeToFate;
        var t = Render(p, region, map);
        Assert.Equal(BlackHoleShadowCalculator.PaletteColour(map, Math.Log(1 + o.Time) * 24 * 0.5), t.ColorBuffer[idx]);

        p.UserSysColourBy = UserSystemColourBy.Steps;
        var st = Render(p, region, map);
        Assert.Equal(BlackHoleShadowCalculator.PaletteColour(map, Math.Log(1 + o.Steps) * 24 * 0.5), st.ColorBuffer[idx]);
        Assert.NotEqual(t.ColorBuffer, st.ColorBuffer);
    }

    [Fact]
    public void Energy_Drift_Matches_The_Energy_Formula_And_Is_Tiny_Without_Damping()
    {
        static double E(double x, double v) => v * v / 2 - x * x / 2 + x * x * x * x / 4;   // the Duffing Wells energy line
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 20;
        p.UserSysTolerance = 1e-10;
        var scene = UserSystemScene.Build(p);
        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
        int damped = 0, n = 0;
        for (int py = 2; py < H; py += 6)
            for (int px = 2; px < W; px += 6)
            {
                var (a, b) = UserSystemCalculator.PlaneAt(px + 0.5, py + 0.5, W, H, region.CenterX, region.CenterY, region.Zoom);
                var o = scene.Trace(a, b, s);
                if (!o.Valid) continue;
                Assert.True(o.HasDrift);
                double e0 = E(a, b), e1 = E(s[0], s[1]);
                double expect = Math.Abs(e1 - e0) / Math.Max(Math.Abs(e0), 1e-12);
                Assert.Equal(expect, o.EnergyDrift, 9);
                n++;
                if (o.EnergyDrift > 1e-3) damped++;
            }
        Assert.True(n > 10 && damped > n / 2, $"damped drifts: {damped} of {n}");

        // delta = 0: the energy is conserved, so the drift is the integrator's error only.
        p.SetUserSysSlot(0, 0.0);
        var cons = UserSystemScene.Build(p);
        for (int py = 2; py < H; py += 6)
            for (int px = 2; px < W; px += 6)
            {
                var (a, b) = UserSystemCalculator.PlaneAt(px + 0.5, py + 0.5, W, H, region.CenterX, region.CenterY, region.Zoom);
                var o = cons.Trace(a, b, s);
                if (!o.Valid || Math.Abs(E(a, b)) < 1e-3) continue;
                Assert.True(o.EnergyDrift < 1e-5, $"undamped drift {o.EnergyDrift:E2} at ({a:F3}, {b:F3})");
            }

        // The colouring: 16 + log10(drift) through the palette.
        p.SetUserSysSlot(0, 0.15);
        p.UserSysColourBy = UserSystemColourBy.EnergyDrift;
        var map = new HsvPalette();
        var c = Render(p, region, map);
        int i0 = (H / 2) * W + W / 3;
        var (a0, b0) = UserSystemCalculator.PlaneAt(W / 3 + 0.5, H / 2 + 0.5, W, H, region.CenterX, region.CenterY, region.Zoom);
        var o0 = UserSystemScene.Build(p).Trace(a0, b0, s);
        double v = Math.Clamp(16 + Math.Log10(o0.EnergyDrift), 0, 16);
        Assert.Equal(BlackHoleShadowCalculator.PaletteColour(map, v * 24), c.ColorBuffer[i0]);
    }

    [Fact]
    public void Energy_Drift_Without_An_Energy_Line_Shows_The_No_Fate_Colour()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysText = string.Join("\n", p.UserSysText.Split('\n').Where(l => !l.TrimStart().StartsWith("energy")));
        p.UserSysMaxTime = 10;
        p.UserSysColourBy = UserSystemColourBy.EnergyDrift;
        var c = Render(p, region);
        for (int i = 0; i < W * H; i++)
            if (c.GateBuffer[i] >= -1) Assert.Equal(Rgb(NoFateHex), c.ColorBuffer[i]);
    }

    // ── Shares ──

    [Fact]
    public void Published_Shares_Equal_A_Direct_Count_Of_The_Gate_Buffer()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 40;
        var c = Render(p, region);
        var s = UserSystemFateShares.Last!;
        Assert.NotNull(s);
        var g = c.GateBuffer;
        Assert.Equal(2, s.Counts.Count);
        Assert.Equal(g.Count(v => v == 0), s.Counts[0]);
        Assert.Equal(g.Count(v => v == 1), s.Counts[1]);
        Assert.Equal(g.Count(v => v == -1), s.NoFate);
        Assert.Equal(g.Count(v => v < -1), s.NotLaunch);
        Assert.Equal(1.0, s.ShareOf(0) + s.ShareOf(1) + s.ShareOf(-1), 12);
    }

    // ── The sections' view model ──

    private static FractalParamsViewModel Vm(FractalParameters p)
    {
        LibraryTestHost.EnsureRx();
        UserSystemExamples.Register();
        return new FractalParamsViewModel(FractalType.UserSystemBasins, p);
    }

    [Fact]
    public void Outcomes_Rows_Come_From_The_Text_And_Swatches_Write_The_Key()
    {
        var p = Preset("User System - Duffing Wells", out _);
        var vm = Vm(p);
        try
        {
            Assert.Equal(new[] { "left", "right", "no fate yet" }, vm.UserSysFates.Select(r => r.Name).ToArray());
            Assert.StartsWith("attractor at -1, 0 r 0.05", vm.UserSysFates[0].Rule);
            Assert.Equal("#4881F2", vm.UserSysFates[0].Hex);
            Assert.Equal(NoFateHex, vm.UserSysFates[2].Hex);

            vm.UserSysFates[1].SetColour("#123456");
            Assert.Equal(",#123456", p.UserSysFateColors);
            Assert.Equal("#123456", vm.UserSysFates[1].Hex);
            Assert.True(vm.UserSysFates[1].IsCustom);
            vm.UserSysFates[2].SetColour("#010203");
            Assert.Equal("#010203", p.UserSysNoFateColor);
            vm.UserSysResetColoursCommand.Execute().Subscribe();
            Assert.Equal("", p.UserSysFateColors);
            Assert.Equal("", p.UserSysNoFateColor);
            Assert.False(vm.UserSysFates[1].IsCustom);
        }
        finally { vm.StopAnimations(); }
    }

    [Fact]
    public void Colouring_And_Integrator_Controls_Write_Their_Keys()
    {
        var p = Preset("User System - Duffing Wells", out _);
        var vm = Vm(p);
        try
        {
            vm.UserSysColourBy = UserSystemColourBy.Steps;
            Assert.Equal(UserSystemColourBy.Steps, p.UserSysColourBy);
            Assert.True(vm.UserSysColourIsChannel);
            vm.UserSysShadeByTime = 2;   // clamped
            Assert.Equal(1.0, p.UserSysShadeByTime);
            vm.UserSysChannelScale = 3;
            Assert.Equal(3.0, p.UserSysChannelScale);
            vm.UserSysToleranceChoice = "1e-10";
            Assert.Equal(1e-10, p.UserSysTolerance);
            Assert.Equal("1e-10", vm.UserSysToleranceChoice);
            vm.UserSysTolerance = 3e-9;
            Assert.Equal("Custom", vm.UserSysToleranceChoice);
            Assert.True(vm.UserSysHasEnergy);
            Assert.Equal(5, FractalParamsViewModel.UserSysColourings.Count(c => c.Enabled));
            Assert.All(FractalParamsViewModel.UserSysColourings.Where(c => !c.Enabled), c => Assert.Contains("#2149", c.Description));
        }
        finally { vm.StopAnimations(); }
    }

    [Fact]
    public void More_Than_Eight_Params_Freezes_The_Extras_With_A_Note()
    {
        var p = new FractalParameters
        {
            UserSysText = "state x v\nparam a = 1\nparam b = 2\nparam c = 3\nparam d0 = 4\nparam e0 = 5\nparam f = 6\nparam g = 7\nparam h = 8\nparam q9 = 0.3\nparam q10 = 0.4\n"
                        + "x' = v\nv' = -a*x + 0*(b+c+d0+e0+f+g+h+q9+q10)",
        };
        p.ResetUserSysSlots();
        var vm = Vm(p);
        try
        {
            Assert.Equal(8, vm.UserSysSliders.Count);
            Assert.Equal(new[] { "q9", "q10" }, vm.UserSysFrozen.Select(f => f.Name).ToArray());
            Assert.Equal("0.3", vm.UserSysFrozen[0].Value);
            Assert.True(vm.UserSysHasFrozen);
            Assert.Contains("declares 10 params", vm.UserSysFrozenNote);
            Assert.Contains("q9, q10", vm.UserSysFrozenNote);
        }
        finally { vm.StopAnimations(); }
    }

    [Fact]
    public void Picking_A_Launch_Axis_Rewrites_The_Launch_Line()
    {
        var p = new FractalParameters { UserSysText = "state x v w\nx' = v\nv' = -x\nw' = 0\ninit w = 0.5\nlaunch x v\nexit if x > 3" };
        var vm = Vm(p);
        try
        {
            Assert.Equal(new[] { "x", "v", "w" }, vm.UserSysStateNames.ToArray());
            Assert.Equal("w = 0.5", vm.UserSysOthersText);
            vm.UserSysLaunchAxisA = "w";
            Assert.Contains("\nlaunch w v\n", p.UserSysText);
            Assert.Equal("w", vm.UserSysLaunchAxisA);
            Assert.Equal("x = 0", vm.UserSysOthersText);
            vm.UserSysLaunchAxisA = "v";   // the other axis: swap
            Assert.Contains("\nlaunch v w\n", p.UserSysText);
            Assert.True(RealSystem.TryParse(p.UserSysText, out _, out var err), err);
        }
        finally { vm.StopAnimations(); }
        Assert.Equal("state x v\nlaunch v x\n", FractalParamsViewModel.WithLaunchLine("state x v\n", new[] { "v", "x", "" }).Replace("\r\n", "\n"));
    }

    // Smoke-test report on #2269: a three-variable launch, swapping the third variable onto a screen axis.
    private const string DrivenSt1 =
        "state theta omega st1\nparam gamma = 0.5  [0, 1]\nparam F     = 1.35 [0, 3]\nparam w     = 0.67 [0, 3]\n"
        + "let   s = sin(theta)\ntheta' = omega\nomega' = -gamma*omega - s + F*cos(w*t)\nst1' = gamma*-omega -s + F*cos(w*t)\n"
        + "energy = omega^2/2 - cos(theta) + st1\nlaunch theta omega st1\nexit if theta > 20*pi     // fate 0\n"
        + "exit if theta < -20*pi    // fate 1\nexit if st1 > 20*e";

    [Fact]
    public void A_Three_Variable_Launch_Can_Put_Any_Variable_On_Either_Axis()
    {
        var p = new FractalParameters { UserSysText = DrivenSt1 };
        p.ResetUserSysSlots();
        var vm = Vm(p);
        try
        {
            Assert.Equal(new[] { "theta", "omega", "st1" }, vm.UserSysStateNames.ToArray());
            Assert.Equal("theta", vm.UserSysLaunchAxisA);
            vm.UserSysLaunchAxisA = "st1";
            Assert.Contains("launch st1 omega theta", p.UserSysText);
            Assert.Equal("st1", vm.UserSysLaunchAxisA);
            Assert.True(RealSystem.TryParse(p.UserSysText, out _, out var err), err);
            vm.UserSysLaunchAxisB = "theta";
            Assert.Contains("launch st1 theta omega", p.UserSysText);
            Assert.Equal("theta", vm.UserSysLaunchAxisB);
            Assert.Equal("st1", vm.UserSysLaunchAxisA);
        }
        finally { vm.StopAnimations(); }
    }

    // ── Batch parity ──

    [Fact]
    public void Every_New_Key_Round_Trips_Through_The_Command_Line_With_The_Same_Pixels()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 30;
        p.UserSysFateColors = "#102030,,#A0B0C0";
        p.UserSysNoFateColor = "#556677";
        p.UserSysColourBy = UserSystemColourBy.TimeToFate;
        p.UserSysShadeByTime = 0.3;
        p.UserSysChannelScale = 2.5;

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
        Assert.Equal(p.UserSysFateColors, q.UserSysFateColors);
        Assert.Equal(p.UserSysNoFateColor, q.UserSysNoFateColor);
        Assert.Equal(p.UserSysColourBy, q.UserSysColourBy);
        Assert.Equal(p.UserSysShadeByTime, q.UserSysShadeByTime);
        Assert.Equal(p.UserSysChannelScale, q.UserSysChannelScale);
        Assert.Equal(Render(p, region).ColorBuffer, Render(q, region).ColorBuffer);
        p.UserSysColourBy = q.UserSysColourBy = UserSystemColourBy.Fate;
        Assert.Equal(Render(p, region).ColorBuffer, Render(q, region).ColorBuffer);

        // The launch volume carries the same keys (its cells use the same colour function).
        var vol = RegionFractalParams.Snapshot(FractalType.UserSystemVolume, p)!;
        var r = new FractalParameters();
        vol.ApplyTo(r);
        Assert.Equal(p.UserSysFateColors, r.UserSysFateColors);
        Assert.Equal(p.UserSysShadeByTime, r.UserSysShadeByTime);

        // Saved systems keep them too (the store captures every UserSys* setting).
        var e = UserSystemEntry.Capture("t", FractalType.UserSystemBasins, p, null, null, null);
        var back = new FractalParameters();
        e.ApplyTo(back);
        Assert.Equal(p.UserSysFateColors, back.UserSysFateColors);
        Assert.Equal(p.UserSysChannelScale, back.UserSysChannelScale);
    }

    // ── Wiring ──

    [Fact]
    public void The_Sections_Are_Hosted_In_The_Form_And_The_Lab()
    {
        string root = ParamFormXaml.RepoRoot();
        string R(params string[] q) => File.ReadAllText(Path.Combine(new[] { root }.Concat(q).ToArray()));
        Assert.Contains("v:UserSystemSectionsView", R("UI.Avalonia", "Views", "ParamForms", "PhysicsBasinsForm.axaml"));
        string lab = R("UI.Avalonia", "Views", "PhysicsLabView.cs");
        Assert.Contains("UserSystemSectionsView", lab);
        Assert.Contains("PhysicsLabViewModel.Sections", lab);
        Assert.Contains("UserSystemParamsFactory", R("Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("SectionsFactory", R("UI.Avalonia", "ViewModels", "ShellViewModel.PhysicsLab.cs"));
    }
}
