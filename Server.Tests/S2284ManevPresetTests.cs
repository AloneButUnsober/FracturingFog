// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2284 — the Manev-type Copenhagen presets (Suraj, Zotos, Kaur, Aggarwal & Mittal 2018). The
// counts are held to the ranges of e the paper gives, found from starts over the plane without the
// presets' root lists; the lists are then held to a gradient written out by hand.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.Render;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2284ManevPresetTests
{
    private const string Prefix = "User Equation - Manev Copenhagen, ";

    private static double[] Gradient(double e, double x, double y)
    {
        double d = 2 + 4 * e, gx = x, gy = y;
        foreach (double s in new[] { -0.5, 0.5 })
        {
            double dx = x - s, r = Math.Sqrt(dx * dx + y * y), f = (1 / (r * r * r) + 2 * e / (r * r * r * r)) / d;
            gx -= dx * f; gy -= y * f;
        }
        return new[] { gx, gy };
    }

    private static List<(double X, double Y)> Search(double e)
    {
        var model = RealNewtonModel.For(ManevText(e.ToString("R", CultureInfo.InvariantCulture)));
        Assert.Null(model.Error);
        var v = new double[2];
        var found = new List<(double X, double Y)>();
        void Grid(double half, int n)
        {
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    var (x, y, _, ok) = model.Solve((2 * (i + 0.37) / n - 1) * half, (2 * (j + 0.41) / n - 1) * half, 200, v);
                    if (ok && !found.Any(p => Math.Abs(p.X - x) + Math.Abs(p.Y - y) < 1e-5)) found.Add((x, y));
                }
        }
        Grid(1, 110); Grid(4, 80);
        return found;
    }

    private static string ManevText(string e)
    {
        string p = Presets().First().Params!.UserEquationPotential!;
        int a = p.IndexOf('=') + 1, b = p.IndexOf(" in ", StringComparison.Ordinal);
        return p[..a] + " " + e + p[b..];
    }

    private static FractalRegion[] Presets()
        => FractalRegionLibrary.Instance.BuiltIns.Where(r => r.Name.StartsWith(Prefix, StringComparison.Ordinal)).ToArray();

    private static double EpsOf(FractalRegion r)
    {
        string p = r.Params!.UserEquationPotential!;
        int a = p.IndexOf('=') + 1;
        return double.Parse(p[a..p.IndexOf(" in ", StringComparison.Ordinal)], CultureInfo.InvariantCulture);
    }

    // The paper's ranges, inside each one and just either side of its limits; the split over the axes is
    // the one its section 3 describes (its section 2 list counts two of the ranges differently).
    [Theory]
    [InlineData(0.4, 5, 3, 2)]
    [InlineData(0.0, 5, 3, 2)]
    [InlineData(-0.05, 13, 7, 2)]
    [InlineData(-0.17, 13, 7, 2)]
    [InlineData(-0.1745, 11, 5, 2)]
    [InlineData(-0.194, 11, 5, 2)]
    [InlineData(-0.197, 7, 1, 2)]
    [InlineData(-0.232, 7, 1, 2)]
    [InlineData(-0.235, 9, 1, 4)]
    [InlineData(-0.456, 9, 1, 4)]
    [InlineData(-0.4595, 13, 5, 4)]
    [InlineData(-0.465, 13, 5, 4)]
    [InlineData(-0.468, 9, 5, 4)]
    [InlineData(-0.485, 9, 5, 4)]
    public void Equilibrium_Count_Follows_From_E(double e, int total, int onX, int onY)
    {
        var p = Search(e);
        Assert.All(p, q => Assert.True(Gradient(e, q.X, q.Y).All(g => Math.Abs(g) < 1e-7), $"({q.X}, {q.Y}) is not an equilibrium"));
        Assert.Equal(total, p.Count);
        Assert.Equal(onX, p.Count(q => Math.Abs(q.Y) < 1e-7));
        Assert.Equal(onY, p.Count(q => Math.Abs(q.X) < 1e-7 && Math.Abs(q.Y) >= 1e-7));
    }

    [Fact]
    public void Presets_List_Every_Equilibrium_And_The_Frame_Says_So()
    {
        var presets = Presets();
        Assert.Equal(new[] { 5, 7, 9, 9, 11, 13 }, presets.Select(r => int.Parse(r.Name[Prefix.Length..].Split(' ')[0])).ToArray());
        foreach (var r in presets)
        {
            int n = int.Parse(r.Name[Prefix.Length..].Split(' ')[0]);
            double e = EpsOf(r);
            Assert.Contains($"e = {e.ToString(CultureInfo.InvariantCulture)}:", r.Description);
            Assert.Contains("Suraj", r.Description); Assert.Contains("model", r.Description); Assert.Contains("Newton's method", r.Description);
            var p = new FractalParameters();
            r.Params!.ApplyTo(p);
            Assert.True(RealNewtonModel.TryParseRoots(p.UserEquationNewtonRoots, out var roots, out _));
            Assert.Equal(n, roots.Length);
            Assert.All(roots, q => Assert.True(Gradient(e, q.X, q.Y).All(g => Math.Abs(g) < 1e-9), $"{r.Name}: ({q.X}, {q.Y})"));
            Assert.All(Search(e), q => Assert.True(RealNewtonModel.Match(q.X, q.Y, roots) >= 0));

            var c = Render(p, r.Zoom);
            Assert.Equal($"Newton \u03A6: {n} equilibria", ((IFrameReadoutSource)c).LastReadout);
            Assert.False(((IFrameReadoutSource)c).LastReadoutIsProblem);
            Assert.True(c.RootBuffer.Count(g => g < 0) < c.RootBuffer.Length / 50, $"{r.Name}: too many starts without a point");
        }
    }

    private static UserEquationCalculator Render(FractalParameters p, double zoom)
    {
        var c = new UserEquationCalculator(320, 180) { Zoom = zoom, MaxIterations = 60, ColorMap = new HsvPalette(), FractalParameters = p };
        c.Calculate(CancellationToken.None);
        return c;
    }

    // Changing the constant leaves the old list behind: the frame must not look like a valid basin map.
    [Fact]
    public void Readout_Tells_A_Stale_List_And_Counts_Without_One()
    {
        var p = new FractalParameters();
        var r = Presets().Single(q => q.Name.EndsWith("13 Points"));
        r.Params!.ApplyTo(p);
        p.UserEquationPotential = ManevText("-0.2129");
        IFrameReadoutSource c = Render(p, 0.5);
        Assert.True(c.LastReadoutIsProblem);
        Assert.Contains("Roots", c.LastReadout);
        p.UserEquationNewtonRoots = null;
        c = Render(p, 0.5);
        Assert.Equal("Newton \u03A6: 7 equilibria found", c.LastReadout);
        p.UserEquationPotential = "x +* y";
        c = Render(p, 0.5);
        Assert.True(c.LastReadoutIsProblem);
        p.UserEquationPotential = null; p.UserEquationSource = "z*z + c";
        c = Render(p, 0.5);
        Assert.Null(c.LastReadout);
    }

    [Fact]
    public void Fourteen_Roots_Have_Fourteen_Colours_And_The_First_Seven_Are_Unchanged()
    {
        var c = Enumerable.Range(0, 14).Select(UserEquationCalculator.RootColor).ToArray();
        Assert.Equal(14, c.Distinct().Count());
        for (int i = 0; i < 7; i++) Assert.Equal(new BilliardGatesMap().MapBilliard(i, 7, 0, 1, 0f), c[i]);
    }

    [Fact]
    public void Command_Builder_Carries_The_Preset()
    {
        var r = Presets().Single(q => q.Name.EndsWith("11 Points"));
        var p = new FractalParameters();
        r.Params!.ApplyTo(p);
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.UserEquation, Parameters = p, FamilyParams = RegionFractalParams.Snapshot(FractalType.UserEquation, p)!.ToKeyValues(),
        });
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(o.Params, FractalType.UserEquation, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        Assert.Equal((p.UserEquationPotential, p.UserEquationNewtonRoots), (q.UserEquationPotential, q.UserEquationNewtonRoots));
    }
}
