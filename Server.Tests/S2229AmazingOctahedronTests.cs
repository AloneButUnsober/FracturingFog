// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

using FracturingFog.Batch;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.Export;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering.Lighting;
using ILGPU;
using ILGPU.Runtime;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2229 — the Amazing Octahedron type. What must hold: the distance is the published formula,
/// written out here a second time; a step of the Bound rule never passes the surface; the set lies inside
/// the ball the camera and the mesh export rely on; the GPU kernel draws the CPU picture; and every
/// setting survives a region, a command line and the Command builder.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2229AmazingOctahedronTests(ITestOutputHelper output)
{
    private const int W = 64, H = 48;

    private static FractalParameters P(params (string Name, object Value)[] set)
    {
        var p = new FractalParameters();
        foreach (var (n, v) in set) typeof(FractalParameters).GetProperty("AmazingOcta" + n)!.SetValue(p, v);
        return p;
    }

    // Values away from the defaults in every term of the formula, so no term can be left out unnoticed.
    public static TheoryData<string> Shapes() => new() { "default", "negative scale", "wide", "shell", "small fold", "julia", "julia scale 2" };
    private static FractalParameters Shape(string name) => name switch
    {
        "default" => P(),
        "negative scale" => P(("Scale", -1.4), ("Fold", 0.8), ("InnerRadius", 0.2), ("InversionRadius", 1.1), ("ShellRadius", 0.5), ("Bailout", 4.0)),
        "wide" => P(("Scale", 1.3), ("InversionRadius", 1.5), ("InnerRadius", 0.1), ("Iterations", 11)),
        "shell" => P(("ShellRadius", 0.6)),
        "small fold" => P(("Fold", 0.35)),
        "julia" => P(("Julia", true)),
        _ => P(("Julia", true), ("Scale", 2.0), ("JuliaX", 0.4), ("JuliaY", 0.7), ("JuliaZ", -0.2), ("Bailout", 9.0)),
    };

    /// <summary>The formula of the issue, by hand: inversion, box fold, scale + C, shell distance.</summary>
    private static double Published(FractalParameters p, double px, double py, double pz)
    {
        double Fold(double v) => v > p.AmazingOctaFold ? 2 * p.AmazingOctaFold - v : v < -p.AmazingOctaFold ? -2 * p.AmazingOctaFold - v : v;
        double x = px, y = py, z = pz, dr = 1, de = 1e20;
        var (cx, cy, cz) = p.AmazingOctaJulia ? (p.AmazingOctaJuliaX, p.AmazingOctaJuliaY, p.AmazingOctaJuliaZ) : (px, py, pz);
        for (int i = 0; i < p.AmazingOctaIterations; i++)
        {
            double k = p.AmazingOctaInversionRadius * p.AmazingOctaInversionRadius
                / Math.Max(x * x + y * y + z * z, p.AmazingOctaInnerRadius * p.AmazingOctaInnerRadius);
            (x, y, z) = (p.AmazingOctaScale * Fold(k * x) + cx, p.AmazingOctaScale * Fold(k * y) + cy, p.AmazingOctaScale * Fold(k * z) + cz);
            dr = Math.Abs(p.AmazingOctaScale) * dr * k + (p.AmazingOctaJulia ? 0 : 1);
            double r = Math.Sqrt(x * x + y * y + z * z);
            de = Math.Min(de, Math.Abs(r - p.AmazingOctaShellRadius) / dr);
            if (r > p.AmazingOctaBailout) break;
        }
        return de;
    }

    private static IEnumerable<(double X, double Y, double Z)> Points(int n, double range, int seed = 2229)
    {
        var r = new Random(seed);
        double V() => range * (2 * r.NextDouble() - 1);
        return Enumerable.Range(0, n).Select(_ => (V(), V(), V())).ToArray();
    }

    // ── The distance ─────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_Published_Rule_Is_The_Published_Formula(string shape)
    {
        var p = Shape(shape);
        p.AmazingOctaStepRule = AmazingOctaStepRule.Published;
        p.AmazingOctaDeMultiplier = 0.5;
        var de = AmazingOctahedronDe.From(p);
        double worst = 0;
        foreach (var (x, y, z) in Points(2000, 1.5))
        {
            double want = 0.5 * Published(p, x, y, z);
            worst = Math.Max(worst, Math.Abs(de.Evaluate(x, y, z) - want) / Math.Max(1e-6, want));
        }
        output.WriteLine($"{shape}: largest relative difference {worst:g3}");
        Assert.True(worst < 1e-6);
    }

    /// <summary>The bound says: no point of the surface lies within d. So the distance to the shell keeps
    /// its sign at every iterate inside that ball, and the published distance stays above zero there.</summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_Bound_Rule_Never_Steps_Past_The_Surface(string shape)
    {
        var p = Shape(shape);
        p.AmazingOctaStepRule = AmazingOctaStepRule.Bound;
        p.AmazingOctaDeMultiplier = 1;
        var de = AmazingOctahedronDe.From(p);
        var r = new Random(7);
        int crossed = 0, crossedPublished = 0, tests = 0;
        foreach (var (x, y, z) in Points(1500, 1.2))
        {
            double d = de.Evaluate(x, y, z), lin = Published(p, x, y, z);
            Assert.True(d <= lin * (1 + 1e-9), "the bound is longer than the estimate it corrects");
            var here = Signs(p, x, y, z);
            for (int k = 0; k < 8; k++)
            {
                double a = 6.283185307179586 * r.NextDouble(), u = 2 * r.NextDouble() - 1, q = Math.Sqrt(1 - u * u);
                (double ux, double uy, double uz) = (q * Math.Cos(a), u, q * Math.Sin(a));
                tests++;
                if (Differs(here, Signs(p, x + 0.9999 * d * ux, y + 0.9999 * d * uy, z + 0.9999 * d * uz))) crossed++;
                if (Differs(here, Signs(p, x + 0.9999 * lin * ux, y + 0.9999 * lin * uy, z + 0.9999 * lin * uz))) crossedPublished++;
            }
        }
        output.WriteLine($"{shape}: of {tests} steps the bound crosses {crossed}, the published distance {crossedPublished}");
        Assert.Equal(0, crossed);
        Assert.True(crossedPublished > 10, "precondition: the published distance does step past the surface");
    }

    /// <summary>Inside (−1) or outside (+1) the shell at every iterate up to the bailout.</summary>
    private static int[] Signs(FractalParameters p, double px, double py, double pz)
    {
        double F(double v) => 2 * Math.Clamp(v, -p.AmazingOctaFold, p.AmazingOctaFold) - v;
        double x = px, y = py, z = pz, s = p.AmazingOctaScale;
        var (cx, cy, cz) = p.AmazingOctaJulia ? (p.AmazingOctaJuliaX, p.AmazingOctaJuliaY, p.AmazingOctaJuliaZ) : (px, py, pz);
        var signs = new int[p.AmazingOctaIterations];
        for (int i = 0; i < signs.Length; i++)
        {
            double k = p.AmazingOctaInversionRadius * p.AmazingOctaInversionRadius / Math.Max(x * x + y * y + z * z, p.AmazingOctaInnerRadius * p.AmazingOctaInnerRadius);
            (x, y, z) = (s * F(k * x) + cx, s * F(k * y) + cy, s * F(k * z) + cz);
            double r = Math.Sqrt(x * x + y * y + z * z);
            signs[i] = r < p.AmazingOctaShellRadius ? -1 : 1;
            if (r > p.AmazingOctaBailout) break;
        }
        return signs;
    }

    // Compared up to the shorter orbit: past a bailout the iterate no longer counts.
    private static bool Differs(int[] a, int[] b)
    {
        for (int i = 0; i < a.Length && a[i] != 0 && b[i] != 0; i++) if (a[i] != b[i]) return true;
        return false;
    }

    [Fact]
    public void Auto_Is_The_Bound_In_Julia_Mode_And_The_Published_Rule_Otherwise()
    {
        foreach (bool julia in new[] { false, true })
        {
            double At(AmazingOctaStepRule rule) => AmazingOctahedronDe.From(P(("Julia", julia), ("StepRule", rule))).Evaluate(0.7, 0.5, 0.3);
            Assert.NotEqual(At(AmazingOctaStepRule.Published), At(AmazingOctaStepRule.Bound));
            Assert.Equal(At(julia ? AmazingOctaStepRule.Bound : AmazingOctaStepRule.Published), At(AmazingOctaStepRule.Auto));
        }
    }

    // ── How far the set reaches ──────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Nothing_Of_The_Set_Lies_Outside_Its_Radius_And_The_Mesh_Cube_Is_Not_Much_Too_Big(string shape)
    {
        var p = Shape(shape);
        double radius = AmazingOctahedronDe.SetRadius(p), mesh = AmazingOctahedronDe.MeshRange(p);
        Assert.InRange(mesh, 1e-3, radius);
        var safe = Shape(shape);
        safe.AmazingOctaStepRule = AmazingOctaStepRule.Bound;
        safe.AmazingOctaDeMultiplier = 1;
        var de = AmazingOctahedronDe.From(safe);
        double far = 0;
        foreach (var (x, y, z) in Points(6000, 1))
        {
            double l = Math.Sqrt(x * x + y * y + z * z);
            if (l < 0.1) continue;
            // From far outside inwards; a surface past the ball would stop the march there.
            double r = 3 * radius;
            for (int i = 0; i < 2000 && r > 0; i++)
            {
                double d = de.Evaluate(x / l * r, y / l * r, z / l * r);
                if (d < 1e-4) { far = Math.Max(far, r); break; }
                r -= d;
            }
        }
        output.WriteLine($"{shape}: ball {radius:F3}, mesh cube {mesh:F3}, surface out to {far:F3}");
        if (radius < 19.99) Assert.True(far <= radius + 1e-3, $"surface at {far} outside {radius}");   // 20 = the cap
        if (mesh < radius) Assert.InRange(far, mesh / 1.35, mesh);
    }

    [Fact]
    public void The_Mesh_Cube_Fits_The_Default_Shape_Closer_Than_The_Proven_Ball()
    {
        // The ball is more than twice as wide: a cube around it would be nine tenths empty.
        var p = new FractalParameters();
        Assert.InRange(AmazingOctahedronDe.MeshRange(p), 1e-3, 0.6 * AmazingOctahedronDe.SetRadius(p));
    }

    [Fact]
    public void The_Mesh_Export_Samples_The_Picture_And_Its_Own_Range()
    {
        var p = Shape("small fold");
        var mesh = RaymarchMeshSampler.For(FractalType.AmazingOctahedron, p)!;
        var de = AmazingOctahedronDe.From(p);
        foreach (var (x, y, z) in Points(200, 1.3)) Assert.Equal(de.Evaluate(x, y, z), mesh.Evaluate(x, y, z));
        Assert.Equal(AmazingOctahedronDe.MeshRange(p), RaymarchMeshSampler.SuggestedRange(FractalType.AmazingOctahedron, p));
    }

    // ── Colours ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(AmazingOctaColorSource.TrapRadius)]
    [InlineData(AmazingOctaColorSource.TrapNearest)]
    [InlineData(AmazingOctaColorSource.TrapX)]
    [InlineData(AmazingOctaColorSource.TrapY)]
    [InlineData(AmazingOctaColorSource.TrapZ)]
    public void A_Trap_Colour_Is_The_Smallest_Value_Of_The_First_Iterates(AmazingOctaColorSource source)
    {
        // The author's trap is min(abs(vec4(z, dot(z,z)))) over the iterates: one component per source.
        var p = P(("ColorSource", source), ("ColorIterations", 2), ("Scale", 1.2));
        var de = AmazingOctahedronDe.From(p);
        double F(double v) => 2 * Math.Clamp(v, -0.56, 0.56) - v;
        foreach (var (px, py, pz) in Points(300, 1.2))
        {
            double x = px, y = py, z = pz;
            double tx = 1e20, ty = 1e20, tz = 1e20, tr = 1e20;
            for (int i = 0; i < 2; i++)
            {
                double k = 1 / Math.Max(x * x + y * y + z * z, 1e-20);
                (x, y, z) = (1.2 * F(k * x) + px, 1.2 * F(k * y) + py, 1.2 * F(k * z) + pz);
                tx = Math.Min(tx, Math.Abs(x)); ty = Math.Min(ty, Math.Abs(y)); tz = Math.Min(tz, Math.Abs(z));
                tr = Math.Min(tr, Math.Sqrt(x * x + y * y + z * z));
            }
            double want = source switch
            {
                AmazingOctaColorSource.TrapRadius => tr,
                AmazingOctaColorSource.TrapX => tx,
                AmazingOctaColorSource.TrapY => ty,
                AmazingOctaColorSource.TrapZ => tz,
                _ => Math.Min(Math.Min(Math.Min(tx, ty), tz), tr * tr),
            };
            Assert.Equal(want, de.Trap(px, py, pz), 9);
        }
    }

    // ── GPU ──────────────────────────────────────────────────────────────────

    private static LightingFxData Fx(bool gpu, bool features)
    {
        var fx = LightingFxData.CreateDefault();
        fx.UseGpuRender = gpu;
        if (features)
        {
            fx.ShadowSteps = 24; fx.ShadowLightMask = 0x1;
            fx.AoSamples = 4; fx.AoStrength = 0.6;
            fx.ReflectionStrength = 0.4; fx.Metallic = 0.3;
            fx.FogDensity = 0.08; fx.VolumeSteps = 24;
        }
        return fx;
    }

    private static (uint[] Color, GpuRoute Route) Render(FractalParameters p, bool gpu, bool features)
    {
        var q = p.Clone();
        q.Lighting = Fx(gpu, features);
        var c = new AmazingOctahedronCalculator(W, H) { ColorMap = ColorPalette.BuiltIns[0], Zoom = 1.0, FractalParameters = q };
        c.Calculate(CancellationToken.None);
        return ((uint[])c.ColorBuffer.Clone(), c.LastGpuRoute);
    }

    private static double MeanDrift(uint[] a, uint[] b)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++)
            for (int s = 0; s < 24; s += 8)
                sum += Math.Abs((int)((a[i] >> s) & 0xFF) - (int)((b[i] >> s) & 0xFF));
        return sum / (a.Length * 3.0);
    }

    private static FractalParameters GpuCase(string name) => name switch
    {
        "default" => P(),
        "steps" => P(("ColorSource", AmazingOctaColorSource.StepDepth)),
        "trap x" => P(("ColorSource", AmazingOctaColorSource.TrapX), ("ColorIterations", 5)),
        "negative scale" => P(("Scale", -1.4), ("Fold", 0.8), ("InnerRadius", 0.2)),
        "bound" => P(("StepRule", AmazingOctaStepRule.Bound), ("DeMultiplier", 1.0)),
        _ => P(("Julia", true), ("DeMultiplier", 1.0)),
    };

    public static TheoryData<string, bool> GpuCases()
    {
        var d = new TheoryData<string, bool>();
        foreach (var n in new[] { "default", "steps", "trap x", "negative scale", "bound", "julia" }) d.Add(n, false);
        d.Add("default", true); d.Add("julia", true);
        return d;
    }

    [Theory]
    [MemberData(nameof(GpuCases))]
    public void The_Gpu_Frame_Is_The_Cpu_Frame(string name, bool features)
    {
        using var ctx = GpuAcceleratorHost.CreateContext();
        using var acc = ctx.Devices.First(d => d.AcceleratorType == AcceleratorType.CPU).CreateAccelerator(ctx);
        GpuAcceleratorHost.SetTestOverride(acc);
        try
        {
            var g = Render(GpuCase(name), gpu: true, features);
            Assert.Equal(GpuRouteState.Gpu, g.Route.State);
            var c = Render(GpuCase(name), gpu: false, features).Color;
            Assert.True(c.Distinct().Count() > 100, "precondition: the CPU frame shows something");
            double same = MeanDrift(g.Color, c);
            // Another case's picture is far away: the kernel got these settings, not the defaults.
            double other = MeanDrift(g.Color, Render(GpuCase(name == "default" ? "trap x" : "default"), gpu: false, features).Color);
            output.WriteLine($"{name}{(features ? " + shadows/AO/reflections/fog" : "")}: drift {same:F3}, other case {other:F2}");
            Assert.True(same < 1.5, $"GPU vs CPU mean drift {same:F2}");
            Assert.True(other > Math.Max(1.0, 4 * same), $"as close to another case ({other:F2}) as to its own ({same:F2})");
        }
        finally { GpuAcceleratorHost.SetTestOverride(null); }
    }

    // ── Regions, command line, Command builder ───────────────────────────────

    private static PropertyInfo[] Own => typeof(FractalParameters).GetProperties()
        .Where(q => q.Name.StartsWith("AmazingOcta", StringComparison.Ordinal) && q.CanWrite).ToArray();

    // The camera travels in the shared Cam3D* keys; the light is not a region setting for any 3D family.
    private static PropertyInfo[] Carried => Own.Where(q => !q.Name.Contains("Light")).ToArray();

    private static FractalParameters Dirty()
    {
        var p = new FractalParameters();
        int k = 1;
        foreach (var q in Carried)
            q.SetValue(p, q.GetValue(p) switch
            {
                double d => (object)(d + 0.01 * k++ + 1.0 / 3),
                int i => i + 1,
                bool b => !b,
                Enum e => Enum.GetValues(e.GetType()).Cast<object>().Last(),
                var v => throw new InvalidOperationException($"{q.Name}: {v}"),
            });
        return p;
    }

    private static void AssertSame(FractalParameters want, FractalParameters got)
        => Assert.All(Carried, q => Assert.Equal((q.Name, q.GetValue(want)), (q.Name, q.GetValue(got))));

    [Fact]
    public void Every_Setting_Survives_A_Region_The_Command_Line_And_A_Copy()
    {
        var live = Dirty();
        Assert.All(Carried, q => Assert.NotEqual(q.GetValue(new FractalParameters()), q.GetValue(live)));
        AssertSame(live, live.Clone());

        var region = System.Text.Json.JsonSerializer.Deserialize<RegionFractalParams>(
            System.Text.Json.JsonSerializer.Serialize(RegionFractalParams.Snapshot(FractalType.AmazingOctahedron, live)))!;
        var recalled = new FractalParameters();
        region.ApplyTo(recalled);
        AssertSame(live, recalled);

        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.AmazingOctahedron, Parameters = live,
            FamilyParams = RegionFractalParams.CommandKeyValues(FractalType.AmazingOctahedron, live),
        });
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        Assert.Equal(FractalType.AmazingOctahedron, o.FractalType);
        var overlay = RegionFractalParams.FromKeyValues(o.Params, FractalType.AmazingOctahedron, out err);
        Assert.True(overlay != null, err);
        var replayed = new FractalParameters();
        overlay!.ApplyTo(replayed);
        AssertSame(live, replayed);
    }

    [Fact]
    public void The_Built_In_Regions_Show_The_Set()
    {
        var regions = FractalRegionLibrary.Instance.BuiltIns.Where(r => r.FractalType == FractalType.AmazingOctahedron).ToArray();
        Assert.Equal(5, regions.Length);
        var frames = new List<uint[]>();
        foreach (var r in regions)
        {
            Assert.Equal(FractalType.AmazingOctahedron, (FractalType)r.Params!.Cam3DFamily!.Value);
            var clean = new FractalParameters();
            r.ApplyFamilyParams(clean);
            var dirty = Dirty();                   // whatever was set before does not leak into the preset
            r.ApplyFamilyParams(dirty);
            AssertSame(clean, dirty);
            var (color, _) = Render(clean, gpu: false, features: false);
            int body = color.Count(c => c != color[0]);
            output.WriteLine($"{r.Name}: {100.0 * body / color.Length:F0}% of the frame, set radius {AmazingOctahedronDe.SetRadius(clean):F2}, camera {clean.AmazingOctaCameraDistance}, multiplier {clean.AmazingOctaDeMultiplier}");
            Assert.InRange(body, color.Length / 16, color.Length * 3 / 4);
            Assert.All(frames, f => Assert.True(MeanDrift(f, color) > 3, r.Name + " looks like another preset"));
            frames.Add(color);
        }
    }
}
