// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2167 — Physics DSL P8: 3D launch volumes. `launch x y z` names a third launch variable; the User
// System Volume type traces one launch per cell of a grid over a launch box and raymarches the fates.
//
// Independent checks (issue done-when):
//  - a z-slice of the volume equals the 2D User System render of the same system at that third launch
//    value, pixel fate for pixel fate (GateBuffer, not colour);
//  - the Duffing-over-damping volume (damping a state with delta' = 0) agrees with the Duffing Wells
//    preset (damping a param) at the same damping: a different system text for the same physics;
//  - the Boundaries cells are recomputed here from the fates by their definition;
//  - batch: the volume travels through the Command builder and --param and renders headless the same
//    as live and as a poster.

using System;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2167UserSystemVolumeTests
{
    private const string Volume = "User System Volume - Duffing over Damping";

    private static (FractalRegion Region, FractalParameters P) Preset(string name)
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return (region, p);
    }

    /// <summary>A small, fast volume over the preset's system: the A and B spans are the 2D view's full
    /// width at zoom 1, so a slice lines up with a G x G 2D render pixel for pixel.</summary>
    private static FractalParameters SmallVolume(int g)
    {
        var (_, p) = Preset(Volume);
        p.UserSysVolumeGrid = g;
        p.UserSysVolumeCenterA = 0.1; p.UserSysVolumeCenterB = -0.05;
        p.UserSysVolumeSpanA = ViewCamera.PlaneExtent; p.UserSysVolumeSpanB = ViewCamera.PlaneExtent;
        p.UserSysMaxTime = 120;
        return p;
    }

    // ── The system text ──

    [Fact]
    public void Launch_Takes_A_Third_State_Variable()
    {
        Assert.True(RealSystem.TryParse("state x v k\nx' = v\nv' = -k*x\nk' = 0\nlaunch x v k", out var s, out var e), e);
        Assert.Equal((0, 1, 2, 3), (s!.LaunchA, s.LaunchB, s.LaunchC, s.LaunchCount));
        Assert.True(RealSystem.TryParse("state x v k\nx' = v\nv' = -k*x\nk' = 0\nlaunch k, x, v", out s, out e), e);
        Assert.Equal((2, 0, 1), (s!.LaunchA, s.LaunchB, s.LaunchC));
        Assert.True(RealSystem.TryParse("state x v\nx' = v\nv' = -x", out s, out e), e);
        Assert.Equal((-1, 2), (s!.LaunchC, s.LaunchCount));
    }

    [Theory]
    [InlineData("launch x v x", "three different state variables")]
    [InlineData("launch x v k w", "two or three state variables")]
    [InlineData("launch x v q", "'q' at line 5, col 12 is not a state variable")]
    [InlineData("launch x v k\ninit k = 1", "'k' is a pixel axis")]
    public void Bad_Three_Variable_Launches_Say_Why(string launch, string expected)
    {
        Assert.False(RealSystem.TryParse("state x v k\nx' = v\nv' = -k*x\nk' = 0\n" + launch, out _, out var e));
        Assert.Contains(expected, e);
    }

    // ── The done-when: a z-slice is the 2D render at that third launch value ──

    [Fact]
    public void A_Z_Slice_Equals_The_2D_Render_At_That_Third_Launch_Value()
    {
        const int g = 28;
        var p = SmallVolume(g);
        var grid = UserSystemVolumeCalculator.GridFor(p, TestContext.Current.CancellationToken);
        Assert.Null(grid.Error);
        Assert.Equal(g, grid.Grid);
        int compared = 0;
        foreach (int k in new[] { 0, 9, 17, g - 1 })
        {
            // The 2D view: the same system, its third launch variable at the slice's value; a G x G frame
            // at zoom 1 whose pixel centres are the cells' (the B axis runs up the frame).
            var q = p.Clone();
            q.UserSysLaunchC = p.UserSysVolumeCenterC + ((k + 0.5) - g * 0.5) * (p.UserSysVolumeSpanC / g);
            var flat = new UserSystemCalculator(g, g)
            {
                ColorMap = new HsvPalette(), FractalParameters = q,
                CenterX = p.UserSysVolumeCenterA, CenterY = -p.UserSysVolumeCenterB, Zoom = 1.0,
            };
            flat.Calculate(TestContext.Current.CancellationToken);
            Assert.Null(flat.LastError);
            for (int y = 0; y < g; y++)
                for (int x = 0; x < g; x++)
                {
                    int j = g - 1 - y;
                    Assert.True(flat.GateBuffer[y * g + x] == grid.Fates[grid.Index(x, j, k)],
                        $"slice {k}, cell ({x}, {j}): 2D fate {flat.GateBuffer[y * g + x]}, volume fate {grid.Fates[grid.Index(x, j, k)]}");
                    compared++;
                }
        }
        Assert.Equal(4 * g * g, compared);
        // A real basin picture in every compared slice: both wells present.
        Assert.True(grid.FateCells[0] > 0 && grid.FateCells[1] > 0);
    }

    [Fact]
    public void The_Damping_Volume_Agrees_With_Duffing_Wells_At_The_Same_Damping()
    {
        // Independent of the volume code: the Duffing Wells preset keeps the damping as a param and
        // classifies by attractor rules; the volume's text keeps it as a state with delta' = 0 and exit
        // rules. Same physics, so the fates agree away from the basin boundaries.
        const int g = 24;
        var p = SmallVolume(g);
        var grid = UserSystemVolumeCalculator.GridFor(p, TestContext.Current.CancellationToken);
        var (_, wells) = Preset("User System - Duffing Wells");
        wells.UserSysMaxTime = p.UserSysMaxTime;
        foreach (int k in new[] { 4, 12, 20 })
        {
            double delta = p.UserSysVolumeCenterC + ((k + 0.5) - g * 0.5) * (p.UserSysVolumeSpanC / g);
            wells.UserSysP0 = delta;
            var flat = new UserSystemCalculator(g, g)
            {
                ColorMap = new HsvPalette(), FractalParameters = wells,
                CenterX = p.UserSysVolumeCenterA, CenterY = -p.UserSysVolumeCenterB, Zoom = 1.0,
            };
            flat.Calculate(TestContext.Current.CancellationToken);
            int agree = 0, both = 0;
            for (int y = 0; y < g; y++)
                for (int x = 0; x < g; x++)
                {
                    sbyte a = flat.GateBuffer[y * g + x], b = grid.Fates[grid.Index(x, g - 1 - y, k)];
                    if (a < 0 || b < 0) continue;
                    both++;
                    if (a == b) agree++;
                }
            Assert.True(both > g * g / 2, $"delta {delta}: only {both} decided in both");
            Assert.True(agree >= both * 0.98, $"delta {delta}: {agree} of {both} agree");
        }
    }

    // ── What the volume draws ──

    [Fact]
    public void Show_Modes_Draw_The_Cells_Their_Definitions_Name()
    {
        const int g = 20;
        var grid = UserSystemVolumeCalculator.GridFor(SmallVolume(g), TestContext.Current.CancellationToken);
        var f = grid.Fates;
        var fates = UserSystemFateVolume.Coverage(grid, UserSystemVolumeShow.Fates, 0);
        var one = UserSystemFateVolume.Coverage(grid, UserSystemVolumeShow.OneFate, 1);
        var edges = UserSystemFateVolume.Coverage(grid, UserSystemVolumeShow.Boundaries, 0);
        int nEdges = 0;
        for (int k = 0; k < g; k++)
            for (int j = 0; j < g; j++)
                for (int i = 0; i < g; i++)
                {
                    int idx = grid.Index(i, j, k);
                    Assert.Equal(f[idx] >= 0 ? 1f : 0f, fates[idx]);
                    Assert.Equal(f[idx] == 1 ? 1f : 0f, one[idx]);
                    bool differs = false;
                    foreach (var (di, dj, dk) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
                    {
                        int ii = i + di, jj = j + dj, kk = k + dk;
                        if (ii < 0 || jj < 0 || kk < 0 || ii >= g || jj >= g || kk >= g) continue;
                        if (f[grid.Index(ii, jj, kk)] != f[idx]) differs = true;
                    }
                    bool want = f[idx] >= 0 && differs;
                    Assert.Equal(want ? 1f : 0f, edges[idx]);
                    if (want) nEdges++;
                }
        Assert.InRange(nEdges, 1, g * g * g / 2);
    }

    [Fact]
    public void The_Frame_Shows_The_Volume_And_Camera_Moves_Reuse_The_Grid()
    {
        var p = SmallVolume(24);
        var c = new UserSystemVolumeCalculator(64, 48) { ColorMap = new HsvPalette(), FractalParameters = p, DepthRequested = true };
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Null(c.LastError);
        Assert.Contains("volume 24^3", c.LastPrecisionLabel);
        var first = c.LastGrid;
        uint bg = c.ColorMap.InSetColor | 0xFF000000u;
        int drawn = c.ColorBuffer.Count(px => px != bg);
        Assert.True(drawn > 64 * 48 / 10, $"only {drawn} pixels show the volume");
        Assert.NotNull(c.DepthBuffer);
        Assert.Contains(c.DepthBuffer!, d => float.IsFinite(d));
        var before = (uint[])c.ColorBuffer.Clone();
        p.UserSysVolumeCameraTheta += 0.7;
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Same(first, c.LastGrid);
        Assert.False(before.SequenceEqual(c.ColorBuffer), "an orbit moves the picture");
        p.UserSysVolumeShow = UserSystemVolumeShow.OneFate;
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Same(first, c.LastGrid);
    }

    [Fact]
    public void A_Two_Variable_Launch_Stacks_Over_The_First_Param_Slice_By_Slice()
    {
        // The default pendulum (launch theta omega; param gamma first): the up axis sets gamma, so a
        // slice is the 2D render with UserSysP0 at the slice's value.
        const int g = 16;
        var p = new FractalParameters
        {
            UserSysVolumeGrid = g, UserSysMaxTime = 30,
            UserSysVolumeSpanA = ViewCamera.PlaneExtent, UserSysVolumeSpanB = ViewCamera.PlaneExtent,
            UserSysVolumeCenterC = 0.5, UserSysVolumeSpanC = 0.8,
        };
        var grid = UserSystemVolumeCalculator.GridFor(p, TestContext.Current.CancellationToken);
        Assert.Null(grid.Error);
        Assert.Equal(UserSystemFateVolume.DepthAxis.FirstParam, grid.Depth);
        foreach (int k in new[] { 0, 7, g - 1 })
        {
            var q = p.Clone();
            q.UserSysP0 = UserSystemLaunchBox.At(p.UserSysVolumeCenterC, p.UserSysVolumeSpanC, k, g);
            var flat = new UserSystemCalculator(g, g) { ColorMap = new HsvPalette(), FractalParameters = q, Zoom = 1.0 };
            flat.Calculate(TestContext.Current.CancellationToken);
            for (int y = 0; y < g; y++)
                for (int x = 0; x < g; x++)
                    Assert.Equal(flat.GateBuffer[y * g + x], grid.Fates[grid.Index(x, g - 1 - y, k)]);
        }
        var c = new UserSystemVolumeCalculator(8, 8) { ColorMap = new HsvPalette(), FractalParameters = p };
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Contains("up = the first param", c.LastPrecisionLabel);
    }

    [Fact]
    public void No_Third_Axis_Or_A_Broken_Text_Paints_The_Frame_Yellow_And_Says_Why()
    {
        var p = new FractalParameters { UserSysVolumeGrid = 16, UserSysText = "state x v\nx' = v\nv' = -x\nexit if x > 2" };
        var c = new UserSystemVolumeCalculator(8, 8) { ColorMap = new HsvPalette(), FractalParameters = p, DepthRequested = true };
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Equal(UserSystemFateVolume.TwoLaunchError, c.LastError);
        Assert.All(c.ColorBuffer, px => Assert.Equal(UserSystemVolumeCalculator.ErrorColor, px));
        Assert.NotNull(c.DepthBuffer);   // a depth of misses, for the stereo / fog passes
        p.UserSysText = "state x\nx' = ";
        c.Calculate(TestContext.Current.CancellationToken);
        Assert.Contains("line", c.LastError);
        Assert.All(c.ColorBuffer, px => Assert.Equal(UserSystemVolumeCalculator.ErrorColor, px));
    }

    // ── Math Plane paths of a three-variable launch ──

    [Fact]
    public void A_Sent_Path_Carries_The_Third_Launch_Value_And_Ends_In_The_Pixels_Fate()
    {
        var (_, p) = Preset(Volume);
        p.UserSysMaxTime = 120;
        p.UserSysLaunchC = 0.12;   // the slice: damping 0.12
        const int w = 14, h = 10;
        var calc = new UserSystemCalculator(w, h) { ColorMap = new HsvPalette(), FractalParameters = p, Zoom = 0.9 };
        calc.Calculate(TestContext.Current.CancellationToken);
        Assert.Null(calc.LastError);
        int checkedPaths = 0, decided = 0;
        for (int py = 0; py < h; py += 2)
            for (int px = 0; px < w; px += 2)
            {
                var (a, b) = MathPlaneTrajectory.PlaneAt(px + 0.5, py + 0.5, w, h, 0, 0, 0.9);
                var send = MathPlaneTrajectory.Send(FractalType.UserSystemBasins, p, a, b, 0, 0, 0.9)!;
                Assert.Contains("delta=0.12", send.Scene);
                Assert.True(MathPlaneScene.TryParse(send.Scene, out var sc, out var err), err?.ToString());
                var path = ScatterPathTracer.Trace(sc.Objects.Single(o => o.Kind == MathPlaneObjectKind.Trajectory));
                Assert.True(calc.GateBuffer[py * w + px] == (sbyte)path.Gate, $"pixel ({px},{py}): {calc.GateBuffer[py * w + px]} vs path {path.Gate}");
                checkedPaths++;
                if (path.Gate >= 0) decided++;
            }
        Assert.True(checkedPaths >= 30 && decided >= 20, $"{checkedPaths} paths, {decided} decided");
    }

    [Fact]
    public void The_Third_Launch_Key_Is_Checked_And_Changes_The_Path()
    {
        string sys = MathPlaneUserSystem.Quote(RegionFractalParams.UserSysDuffingDampingText);
        Assert.True(MathPlaneScene.TryParse($"trajectory p user {sys} 0.4 0.3 delta=0.5 tmax=30", out var s1, out var e1), e1?.ToString());
        Assert.True(MathPlaneScene.TryParse($"trajectory p user {sys} 0.4 0.3 delta=0.05 tmax=30", out var s2, out _));
        var a = ScatterPathTracer.Trace(s1.Objects.Single());
        var b = ScatterPathTracer.Trace(s2.Objects.Single());
        Assert.NotEqual(a.Points.Last(), b.Points.Last());
        Assert.False(MathPlaneScene.TryParse($"trajectory p user {sys} 0.4 0.3 delta=fast", out _, out var bad));
        Assert.Contains("third launch variable", bad!.Message);
        Assert.False(MathPlaneScene.TryParse($"trajectory p user {sys} 0.4 0.3 gamma=1", out _, out bad));
        Assert.Contains("delta (the third launch variable)", bad!.Message);
        // orbit3 draws the three launch variables by default.
        Assert.True(MathPlane3DScene.TryParse($"orbit3 q user {sys} 0.4 0.3 delta=0.2 tmax=5", out var s3, out var e3), e3?.ToString());
        var o3 = s3.Objects.Single();
        Assert.Equal(new[] { 0, 1, 2 }, MathPlaneUserSystem.PlotIndices(o3, 1, 3));
    }

    [Fact]
    public void Help_Describes_The_Volume_And_The_Third_Launch()
    {
        string vol = FracturingFog.Help.HelpPages.PlainText("library/scattering/user-system-volume"), sys = FracturingFog.Help.HelpTextBundle.MathUserSystemText;
        foreach (var s in new[] { "launch x y z", "Boundaries", "OneFate", "first param", "UserSysVolumeGrid", "Drebin", "Levoy", "#2253" })
            Assert.Contains(s, vol);
        Assert.Contains("launch x y z", sys);
        Assert.Contains("UserSysLaunchC", sys);
    }

    // ── Batch ──

    [Fact]
    public void The_Volume_Travels_Through_The_Command_Line_And_Renders_Headless_As_Live()
    {
        var p = SmallVolume(20);
        p.UserSysVolumeShow = UserSystemVolumeShow.OneFate;
        p.UserSysVolumeFate = 1;
        p.UserSysVolumeCameraTheta = 1.3;
        var snap = RegionFractalParams.Snapshot(FractalType.UserSystemVolume, p)!;
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.UserSystemVolume, Parameters = p, FamilyParams = snap.ToKeyValues(),
        });
        Assert.DoesNotContain(report.Gaps, g => g.Contains("UserSys", StringComparison.OrdinalIgnoreCase));
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var opts, out var err), err);
        Assert.Equal(FractalType.UserSystemVolume, opts.FractalType);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(opts.Params, FractalType.UserSystemVolume, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        foreach (var name in new[] { "UserSysText", "UserSysVolumeCenterA", "UserSysVolumeCenterB", "UserSysVolumeCenterC",
                                     "UserSysVolumeSpanA", "UserSysVolumeSpanB", "UserSysVolumeSpanC", "UserSysVolumeGrid",
                                     "UserSysVolumeShow", "UserSysVolumeFate", "UserSysVolumeOpacity", "UserSysVolumeSteps",
                                     "UserSysVolumeCameraDistance", "UserSysVolumeCameraTheta", "UserSysVolumeCameraPhi", "UserSysMaxTime" })
        {
            var prop = typeof(FractalParameters).GetProperty(name)!;
            Assert.Equal(prop.GetValue(p), prop.GetValue(q));
        }

        var live = new UserSystemVolumeCalculator(48, 32) { ColorMap = new HsvPalette(), FractalParameters = p };
        live.Calculate(CancellationToken.None);
        Assert.Null(live.LastError);
        var cli = new UserSystemVolumeCalculator(48, 32) { ColorMap = new HsvPalette(), FractalParameters = q };
        cli.Calculate(CancellationToken.None);
        Assert.True(live.ColorBuffer.SequenceEqual(cli.ColorBuffer), "--param render differs from live");
        var req = new PosterRequest
        {
            FractalType = FractalType.UserSystemVolume, Width = 48, Height = 32, CenterX = 0, CenterY = 0,
            Zoom = 1.0, MaxIterations = live.MaxIterations, Quality = live.Quality, FractalParameters = p, ColorMap = new HsvPalette(),
        };
        var poster = PosterRenderer.RenderToPixels(req, TestContext.Current.CancellationToken, out _, out _);
        Assert.True(live.ColorBuffer.SequenceEqual(poster), "poster differs from live");
    }
}
