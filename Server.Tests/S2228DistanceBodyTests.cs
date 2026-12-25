// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Calculators;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2228 — User Bulb's non-escaping estimator with the user's own distance candidate, the
/// <c>offset</c> variable and a |z| bailout. The reference is Pupukuusikko's Amazing Octahedron
/// (fractalforums.org, topic 5705), written out by hand below.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public class S2228DistanceBodyTests(ITestOutputHelper output)
{
    private static readonly Vec3[] Points = MakePoints();
    private static Vec3[] MakePoints()
    {
        var r = new Random(2228);
        return Enumerable.Range(0, 400).Select(_ => new Vec3(r.NextDouble() * 3 - 1.5, r.NextDouble() * 3 - 1.5, r.NextDouble() * 3 - 1.5)).ToArray();
    }

    private static FractalParameters Preset(Action<FractalParameters>? tweak = null)
    {
        var p = new FractalParameters();
        UserBulbStore.OctahedronEntry().ApplyTo(p);
        tweak?.Invoke(p);
        return p;
    }

    private static UserBulbCalculator Calc(FractalParameters p)
    {
        var c = new UserBulbCalculator(16, 16) { FractalParameters = p };
        c.Compile(p.UserBulbSource!);
        Assert.True(c.IsCompiled && string.IsNullOrEmpty(c.LastError), c.LastError);
        return c;
    }

    private static void Set(FractalParameters p, string name, double v) => p.UserBulbParams.Single(q => q.Name == name).Value = v;

    /// <summary>The forum code, by hand: inversion, box fold, scale + C, then the shell distance.</summary>
    private static double Reference(Vec3 pos, double scale, double fold, double minR, double maxR, double shell,
        int iterations, double bailout, double mult, Vec3? julia)
    {
        double x = pos.X, y = pos.Y, z = pos.Z;
        var c = julia ?? pos;
        double dr = 1, de = 1e20;
        for (int i = 0; i < iterations; i++)
        {
            double k = maxR * maxR / Math.Max(x * x + y * y + z * z, minR * minR);
            x *= k; y *= k; z *= k; dr *= k;
            x = 2 * Math.Clamp(x, -fold, fold) - x;
            y = 2 * Math.Clamp(y, -fold, fold) - y;
            z = 2 * Math.Clamp(z, -fold, fold) - z;
            x = scale * x + c.X; y = scale * y + c.Y; z = scale * z + c.Z;
            dr = Math.Abs(scale) * dr + (julia is null ? 1 : 0);
            double r = Math.Sqrt(x * x + y * y + z * z);
            de = Math.Min(de, Math.Abs(r - shell) / dr);
            if (r * r > bailout * bailout) break;
        }
        return mult * de;
    }

    [Theory]
    [InlineData(1.0, 0.56, 1e-10, 1.0, 0.32, 1e9, false)]
    [InlineData(1.0, 0.56, 1e-10, 1.0, 0.0, 1e9, false)]
    [InlineData(-1.4, 0.8, 0.2, 1.1, 0.5, 4.0, false)]
    [InlineData(1.3, 0.56, 0.1, 1.0, 0.32, 2.0, true)]
    public void The_Preset_Is_The_Reference(double scale, double fold, double minR, double maxR, double shell, double bailout, bool julia)
    {
        var calc = Calc(Preset(p =>
        {
            Set(p, "Scale", scale); Set(p, "Fold", fold); Set(p, "MinR", minR); Set(p, "MaxR", maxR); Set(p, "ShellRadius", shell);
            p.UserBulbNonEscBailout = bailout;
            (p.UserBulbJuliaMode, p.UserBulbJuliaCX, p.UserBulbJuliaCY, p.UserBulbJuliaCZ) = (julia, 0.4, 0.3, -0.2);
        }));
        var export = calc.MakeExportSampler(30, 1e-4)!;
        double worst = 0;
        foreach (var q in Points)
        {
            double want = Reference(q, scale, fold, minR, maxR, shell, 30, bailout, 0.5, julia ? new Vec3(0.4, 0.3, -0.2) : null);
            double got = calc.SampleDE(q.X, q.Y, q.Z);
            Assert.Equal(got, export(q.X, q.Y, q.Z));   // the mesh is of the surface on screen
            // A fold sends the last digits either way, so near-equal, not equal.
            worst = Math.Max(worst, Math.Abs(got - want) / Math.Max(1e-6, want));
        }
        output.WriteLine($"largest relative difference {worst:g3}");
        Assert.True(worst < 1e-6);
    }

    [Fact]
    public void Blank_Bodies_Give_One_Over_Dr()
    {
        // Written-out 1/dr and today's built-in rule are the same estimator, with and without a dr body.
        foreach (string? dr in new[] { null, UserBulbStore.DslOctahedronDeBody })
        {
            var blank = Calc(Preset(p => { p.UserBulbDistanceBody = null; p.UserBulbDeBody = dr; }));
            var written = Calc(Preset(p => { p.UserBulbDistanceBody = "1/dr"; p.UserBulbDeBody = dr; }));
            var shell = Calc(Preset(p => p.UserBulbDeBody = dr));
            Assert.All(Points, q => Assert.Equal(blank.SampleDE(q.X, q.Y, q.Z), written.SampleDE(q.X, q.Y, q.Z)));
            Assert.Contains(Points, q => Math.Abs(blank.SampleDE(q.X, q.Y, q.Z) - shell.SampleDE(q.X, q.Y, q.Z)) > 1e-3);
        }
    }

    [Theory]
    [InlineData("length(z - zPre)", 0.5)]                    // z after the step, zPre before it: |c|
    [InlineData("zPre.x + 10*zPre.y + 100*zPre.z", 12.3)]    // iteration 0 is the smallest
    [InlineData("n + c.x", 0.3)]
    [InlineData("n + dr", 3)]                                // dr of this iteration, already updated
    [InlineData("n < 1 ? 7 : de - 1", 5)]                    // de = the smallest so far: 7, 6, 5
    [InlineData("n + gain + t", 6.5)]                        // a named parameter and the time
    [InlineData("-2", -2)]                                   // a signed distance may be negative
    public void The_Body_Sees_What_The_Help_Lists(string body, double expected)
    {
        // z + c from the sample point; dr = 3 dr per step (3, 9, 27).
        var p = new FractalParameters
        {
            UserBulbSource = "z + c", UserBulbDEMode = UserBulbDEModeKind.NonEscaping, UserBulbIterations = 3,
            UserBulbDeBody = "3*dr", UserBulbDistanceBody = body, UserBulbNonEscDEMultiplier = 1, UserBulbTime = 4,
        };
        p.UserBulbParams.Add(new UserBulbParam { Name = "gain", Value = 2.5 });
        Assert.Equal(expected, Calc(p).SampleDE(0.3, 0.0, body.StartsWith("length") ? 0.4 : 0.12), 12);
    }

    [Fact]
    public void Offset_Is_One_And_In_Julia_Mode_Zero()
    {
        double De(string body, bool julia, params UserBulbParam[] ps)
        {
            var p = new FractalParameters
            {
                UserBulbSource = "z", UserBulbDEMode = UserBulbDEModeKind.NonEscaping, UserBulbIterations = 2,
                UserBulbDeBody = body, UserBulbNonEscDEMultiplier = 1, UserBulbJuliaMode = julia,
            };
            p.UserBulbParams.AddRange(ps);
            return Calc(p).SampleDE(0.1, 0.1, 0.1);
        }
        Assert.Equal(1.0 / 7, De("2*dr + offset", false), 12);   // 1 -> 3 -> 7
        Assert.Equal(1.0 / 4, De("2*dr + offset", true), 12);    // 1 -> 2 -> 4
        // A parameter the user called offset before the variable existed keeps its meaning.
        Assert.Equal(1.0 / 34, De("2*dr + offset", false, new UserBulbParam { Name = "offset", Value = 10 }), 12);   // 1 -> 12 -> 34
    }

    [Theory]
    [InlineData(null)]
    [InlineData("3*dr")]
    public void The_Bailout_Stops_After_The_Candidate(string? drBody)
    {
        // z = 0.5 -> 1 -> 2 -> 4 -> 8; the candidate falls with n, so the last one taken shows where it stopped.
        double De(double bailout, double clamp)
        {
            var p = new FractalParameters
            {
                UserBulbSource = "2*z", UserBulbDEMode = UserBulbDEModeKind.NonEscaping, UserBulbIterations = 10, UserBulbDeBody = drBody,
                UserBulbDistanceBody = "10 - n", UserBulbNonEscDEMultiplier = 1, UserBulbNonEscBailout = bailout,
                UserBulbNonEscStabilityAxis = 0, UserBulbNonEscStabilityLimit = clamp,
            };
            return Calc(p).SampleDE(0.5, 0, 0);
        }
        Assert.Equal(1, De(0, 0));     // both off: all ten
        Assert.Equal(8, De(3, 0));     // step 2 lands on 4 > 3 and still counts
        Assert.Equal(7, De(0, 5));     // the clamp stops before the step that starts at 8
        Assert.Equal(8, De(3, 5));
    }

    [Theory]
    [InlineData("z", "Distance body: ")]
    [InlineData("length(z", "Distance body: ")]
    [InlineData("zPost.x", "Distance body: ")]
    public void A_Bad_Body_Is_Reported_And_Left_Out(string body, string message)
    {
        var p = Preset(q => q.UserBulbDistanceBody = body);
        var c = new UserBulbCalculator(16, 16) { FractalParameters = p };
        c.Compile(p.UserBulbSource!);
        Assert.True(c.IsCompiled);
        Assert.StartsWith(message, c.LastError);
        var blank = Calc(Preset(q => q.UserBulbDistanceBody = null));
        Assert.Equal(blank.SampleDE(0.3, 0.2, 0.9), c.SampleDE(0.3, 0.2, 0.9));
    }

    [Fact]
    public void A_Map_That_Divides_By_A_Parameter_Compiles()
    {
        UserBulbCalculator Try(double scale)
        {
            var p = new FractalParameters { UserBulbSource = "z/Size*0 + z/Size + c" };
            p.UserBulbParams.Add(new UserBulbParam { Name = "Size", Value = scale });
            var c = new UserBulbCalculator(8, 8) { FractalParameters = p };
            c.Compile(p.UserBulbSource);
            return c;
        }
        Assert.True(Try(2).IsCompiled);
        Assert.False(Try(0).IsCompiled);
    }

    [Fact]
    public void An_Edit_Of_The_Body_Or_The_Bailout_Is_Drawn()
    {
        var p = Preset();
        p.UserBulbMaxSteps = 64;
        var c = new UserBulbCalculator(48, 36) { FractalParameters = p, Zoom = 1 };
        uint[] Frame() { c.Calculate(); return (uint[])c.ColorBuffer.Clone(); }
        var first = Frame();
        Assert.True(first.Distinct().Count() > 20);
        Assert.Equal(first, Frame());
        p.UserBulbDistanceBody = "abs(length(z) - 0.9) / dr";
        var second = Frame();
        Assert.NotEqual(first, second);
        p.UserBulbNonEscBailout = 0.5;
        Assert.NotEqual(second, Frame());
    }

    [Fact]
    public void The_Editor_Shows_Sets_And_Saves_The_Fields()
    {
        LibraryTestHost.EnsureRx();
        var p = new FractalParameters();
        var vm = new UserBulbViewModel(p);
        vm.LoadEquationByName(UserBulbStore.OctahedronName);
        Assert.Equal((UserBulbStore.DslShellDistanceBody, 0.0, 0.0), (vm.DistanceBody, vm.NonEscBailout, vm.NonEscStabilityLimit));

        vm.DistanceBody = "  ";
        vm.NonEscBailout = 9;
        Assert.Null(p.UserBulbDistanceBody);
        Assert.Equal(9, p.UserBulbNonEscBailout);

        // Shell: the body, and its parameter only when the bulb has none.
        vm.Params.Single(q => q.Name == "ShellRadius").Value = 0.7;
        vm.ShellBodyCommand.Execute().Subscribe(_ => { });
        Assert.Equal(UserBulbStore.DslShellDistanceBody, p.UserBulbDistanceBody);
        Assert.Equal(0.7, p.UserBulbParams.Single(q => q.Name == "ShellRadius").Value);

        // What Save stores, loaded over another bulb.
        string name = "zz2228-" + Guid.NewGuid().ToString("N");
        vm.NamePromptRequested += a => { a.Result = name; return System.Threading.Tasks.Task.CompletedTask; };
        try
        {
            vm.SaveCommand.Execute().Subscribe(_ => { });
            var q = new FractalParameters();
            UserBulbStore.Instance.GetByName(name)!.ApplyTo(q);
            Assert.Equal((UserBulbStore.DslShellDistanceBody, 9.0), (q.UserBulbDistanceBody, q.UserBulbNonEscBailout));
            Assert.Equal(0.7, q.UserBulbParams.Single(x => x.Name == "ShellRadius").Value);

            var other = new FractalParameters { UserBulbSource = "z^8 + c", UserBulbDEMode = UserBulbDEModeKind.NonEscaping };
            var fresh = new UserBulbViewModel(other);
            fresh.ShellBodyCommand.Execute().Subscribe(_ => { });
            Assert.Equal(("ShellRadius", 0.32), other.UserBulbParams.Select(x => (x.Name, x.Value)).Single());
        }
        finally { UserBulbStore.Instance.Remove(name); }
    }

    [Fact]
    public void The_Store_Carries_The_Fields_And_Clears_Them()
    {
        var p = new FractalParameters();
        var made = UserBulbStore.OctahedronEntry();
        made.Settings!.NonEscBailout = 12;
        string json = System.Text.Json.JsonSerializer.Serialize(made);
        System.Text.Json.JsonSerializer.Deserialize<UserBulbEntry>(json)!.ApplyTo(p);
        Assert.Equal((UserBulbStore.DslShellDistanceBody, 12.0, 0.0), (p.UserBulbDistanceBody, p.UserBulbNonEscBailout, p.UserBulbNonEscStabilityLimit));
        var copy = p.Clone();
        Assert.Equal((p.UserBulbDistanceBody, 12.0), (copy.UserBulbDistanceBody, copy.UserBulbNonEscBailout));
        // A bulb saved without them clears the last one's (#281, #2316).
        new UserBulbEntry { Name = "x", Source = "z^8 + c", Settings = new UserBulbSnapshot() }.ApplyTo(p);
        Assert.Null(p.UserBulbDistanceBody);
        Assert.Equal((0.0, 8.0), (p.UserBulbNonEscBailout, p.UserBulbNonEscStabilityLimit));
    }
}
