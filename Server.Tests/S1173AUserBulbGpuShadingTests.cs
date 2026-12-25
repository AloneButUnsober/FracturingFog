// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1173-A / GPU parity plan G2.4 — User Bulb GPU shading. Both User Bulb GPU paths
// used to shade with one Lambert light over a 0.15 ambient and a sine rainbow, with
// no sky, no G-buffers (so no post stack) and AOV views / stereo depth forced onto
// the CPU. They now run UserBulbShadeKernel: the family kernels' shading around the
// user DE — the sandbox path splices the compiled DE into that kernel's own source.
//
// The CPU UserBulbCalculator (ShadingPipeline.Shade + the post tail) is the
// reference. On the ILGPU CPU accelerator the GPU frame must match the CPU frame for
// vec and quaternion sources, with shadows / AO / specular / reflections / fog, with
// tonemap + bloom (the post stack on the kernel's HDR G-buffer), in an AOV view and
// with the Normal colour driver — and the lighting must reach the pixels: the
// features-on GPU frame is far from the CPU features-off frame.

using System;
using System.Linq;
using System.Threading;

using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering.Lighting;
using ILGPU;
using ILGPU.Runtime;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1173AUserBulbGpuShadingTests(ITestOutputHelper output)
{
    private const int W = 64, H = 48;

    public enum Look { Plain, Lit, Post, AovNormals, NormalDriver }

    private static LightingFxData Fx(Look look)
    {
        var fx = LightingFxData.CreateDefault();
        switch (look)
        {
            case Look.Lit:
                fx.ShadowSteps = 24; fx.ShadowLightMask = 0x1;
                fx.AoSamples = 4; fx.AoStrength = 0.6;
                fx.SpecularStrength = 0.6; fx.Roughness = 0.4;
                fx.ReflectionStrength = 0.3; fx.Metallic = 0.3;
                fx.FogDensity = 0.08; fx.VolumeSteps = 24;
                break;
            case Look.Post:
                fx.ToneMap = ToneMapOperator.Reinhard; fx.BloomStrength = 0.6; fx.BloomThreshold = 0.2;
                break;
            case Look.AovNormals:
                fx.DebugAov = AovView.Normals;
                break;
        }
        return fx;
    }

    private static (uint[] color, GpuRoute route) Render(bool gpu, bool quat, Look look)
    {
        var fp = new FractalParameters
        {
            UserBulbSource = quat ? "qpow(z, 2) + c" : "z^8 + c",
            UserBulbAxisMode = quat ? UserBulbAxisModeKind.Quat : UserBulbAxisModeKind.Vec3,
            UserBulbCompiler = UserBulbCompilerKind.Sandbox,
            UserBulbBackend = gpu ? UserBulbBackendKind.GPU : UserBulbBackendKind.CPU,
            UserBulbIterations = 8,
            UserBulbMaxSteps = 96,
            UserBulbTemporalReuse = false,
            // Vec3 runs on the GPU only with the analytic power DE the CPU also uses
            // (Auto rejects it for z^8 + c); quaternion runs the numerical Jacobian.
            UserBulbDEMode = quat ? UserBulbDEModeKind.Auto : UserBulbDEModeKind.Analytic,
            UserBulbColorDriver = look == Look.NormalDriver ? BulbColorDriver.Normal : BulbColorDriver.StepDepth,
            Lighting = Fx(look),
        };
        var calc = new UserBulbCalculator(W, H) { ColorMap = ColorPalette.BuiltIns[39], FractalParameters = fp };
        calc.Calculate(CancellationToken.None);
        return ((uint[])calc.ColorBuffer.Clone(), calc.LastGpuRoute);
    }

    private static double MeanDrift(uint[] a, uint[] b)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++)
            for (int s = 0; s < 24; s += 8)
                sum += Math.Abs((int)((a[i] >> s) & 0xFF) - (int)((b[i] >> s) & 0xFF));
        return sum / (a.Length * 3.0);
    }

    private static T OnCpuAccelerator<T>(Func<T> body)
    {
        using var ctx = GpuAcceleratorHost.CreateContext();
        using var acc = ctx.Devices.First(d => d.AcceleratorType == AcceleratorType.CPU).CreateAccelerator(ctx);
        GpuAcceleratorHost.SetTestOverride(acc);
        try { return body(); }
        finally { GpuAcceleratorHost.SetTestOverride(null); }
    }

    [Theory]
    [InlineData(false, Look.Plain)]
    [InlineData(false, Look.Lit)]
    [InlineData(false, Look.Post)]
    [InlineData(false, Look.AovNormals)]
    [InlineData(false, Look.NormalDriver)]
    [InlineData(true, Look.Plain)]
    [InlineData(true, Look.Lit)]
    public void Gpu_User_Bulb_Matches_The_Cpu(bool quat, Look look)
    {
        OnCpuAccelerator(() =>
        {
            string label = $"{(quat ? "quat" : "vec")} {look}";
            var g = Render(gpu: true, quat, look);
            Assert.True(g.route.State == GpuRouteState.Gpu, $"{label}: frame did not run on the GPU ({g.route.Reason}: {g.route.Detail})");
            double same = MeanDrift(g.color, Render(gpu: false, quat, look).color);
            Assert.True(same < 1.0, $"{label}: GPU vs CPU mean drift {same:F2} (bound 1.0)");

            if (look != Look.Plain)
            {
                // The look reached the pixels: the CPU frame without it is far away.
                double vsPlain = MeanDrift(g.color, Render(gpu: false, quat, Look.Plain).color);
                Assert.True(vsPlain > Math.Max(1.0, 8 * same),
                    $"{label}: the GPU frame is as close to the plain CPU frame ({vsPlain:F2}) as to its own ({same:F2})");
            }
            return 0;
        });
    }

    // ── #1202 — the orbit colour drivers ─────────────────────────────────────

    public enum Bulb { Power, NumericalJulia, Quaternion, Chain, NoC }

    private static FractalParameters Orbit(Bulb bulb, BulbColorDriver driver, bool gpu, Action<FractalParameters>? tweak = null)
    {
        var fp = new FractalParameters
        {
            UserBulbSource = bulb switch { Bulb.Quaternion => "qpow(z, 2) + c", Bulb.NoC => "z^2 + vec(0.3, 0.5, 0.1)", _ => "z^8 + c" },
            UserBulbAxisMode = bulb == Bulb.Quaternion ? UserBulbAxisModeKind.Quat : UserBulbAxisModeKind.Vec3,
            UserBulbCompiler = UserBulbCompilerKind.Sandbox,
            UserBulbBackend = gpu ? UserBulbBackendKind.GPU : UserBulbBackendKind.CPU,
            UserBulbIterations = 8, UserBulbMaxSteps = 96, UserBulbTemporalReuse = false,
            UserBulbDEMode = bulb == Bulb.Power ? UserBulbDEModeKind.Analytic : UserBulbDEModeKind.Auto,
            UserBulbColorDriver = driver,
            Lighting = LightingFxData.CreateDefault(),
        };
        if (bulb == Bulb.NumericalJulia)
            (fp.UserBulbJuliaMode, fp.UserBulbJuliaCX, fp.UserBulbJuliaCY, fp.UserBulbJuliaCZ) = (true, 0.4, 0.3, -0.2);
        if (bulb == Bulb.Chain)
        {
            fp.UserBulbChain.Add(new UserBulbChainStep { OutputName = "s0", Source = "boxfold(z, 1)" });
            fp.UserBulbChain.Add(new UserBulbChainStep { OutputName = "s1", Source = "s0^4 + c" });
        }
        tweak?.Invoke(fp);
        return fp;
    }

    private static (uint[] Color, GpuRoute Route) Draw(FractalParameters fp, IColorMap map)
    {
        var calc = new UserBulbCalculator(W, H) { ColorMap = map, FractalParameters = fp };
        calc.Calculate(CancellationToken.None);
        Assert.True(string.IsNullOrEmpty(calc.LastError), calc.LastError);
        return ((uint[])calc.ColorBuffer.Clone(), calc.LastGpuRoute);
    }

    /// <summary>Exact colours: the bits of what the map was given, so a wrong range, a clamp or a table
    /// between the driver and the map shows.</summary>
    private sealed class Bits : IColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; }
        public uint InSetColor => 0xFF000000u;
        public int Map(float smooth, float distance, int iterations) => Map(smooth, distance, iterations, 0, 0);
        public int Map(float smooth, float distance, int iterations, float nx, float ny)
            => unchecked((int)(0xFF000000u | (uint)((BitConverter.SingleToInt32Bits(smooth) >> 3) & 0xFFFFFF)));
    }

    /// <summary>Red falls from 200 at 0 to 0 at 200, green stays.</summary>
    private sealed class Ramp : IColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; }
        public uint InSetColor => 0xFF000000u;
        public int Map(float smooth, float distance, int iterations) => Map(smooth, distance, iterations, 0, 0);
        public int Map(float smooth, float distance, int iterations, float nx, float ny)
            => unchecked((int)(0xFF00C800u | ((uint)Math.Clamp(200f - smooth, 0f, 200f) << 16)));
    }

    public static TheoryData<Bulb, BulbColorDriver> OrbitCases()
    {
        var d = new TheoryData<Bulb, BulbColorDriver>();
        foreach (var b in Enum.GetValues<Bulb>())
            foreach (var c in new[] { BulbColorDriver.OrbitTrap, BulbColorDriver.EscapeAngle, BulbColorDriver.FinalMagnitude, BulbColorDriver.IterComponent })
                d.Add(b, c);
        return d;
    }

    private static readonly (Bulb, BulbColorDriver)[] s_flatOnTheCpuToo =
    {
        // The last iterate overshoots the bailout by far, so the magnitude is capped at every point.
        (Bulb.Power, BulbColorDriver.FinalMagnitude), (Bulb.NumericalJulia, BulbColorDriver.FinalMagnitude), (Bulb.Chain, BulbColorDriver.FinalMagnitude),
        (Bulb.Quaternion, BulbColorDriver.FinalMagnitude), (Bulb.NoC, BulbColorDriver.FinalMagnitude),
    };

    [Theory]
    [MemberData(nameof(OrbitCases))]
    public void Gpu_Orbit_Colours_Match_The_Cpu(Bulb bulb, BulbColorDriver driver)
    {
        OnCpuAccelerator(() =>
        {
            Action<FractalParameters> tweak = p => (p.UserBulbOrbitTrapX, p.UserBulbOrbitTrapY, p.UserBulbOrbitTrapZ, p.UserBulbIterComponentAxis) = (0.3, -0.2, 0.1, 1);
            // The component runs far past the range where a theme has colours.
            IColorMap map = driver == BulbColorDriver.IterComponent ? new Bits() : ColorPalette.BuiltIns[39];
            var g = Draw(Orbit(bulb, driver, gpu: true, tweak), map);
            Assert.True(g.Route.State == GpuRouteState.Gpu, $"not on the GPU ({g.Route.Reason}: {g.Route.Detail})");
            var c = Draw(Orbit(bulb, driver, gpu: false, tweak), map).Color;
            double same = MeanDrift(g.Color, c), step = MeanDrift(g.Color, Draw(Orbit(bulb, BulbColorDriver.StepDepth, gpu: false), map).Color);
            output.WriteLine($"{bulb} {driver}: drift {same:F3}, from step + depth {step:F2}, {c.Distinct().Count()} colours");
            Assert.True(c.Count(q => q != c[0]) > c.Length / 20, "precondition: a surface");
            Assert.True(same < 1.0, $"GPU vs CPU mean drift {same:F2}");
            Assert.True(step > Math.Max(0.3, 4 * same), $"as close to the step + depth colours ({step:F2}) as to its own ({same:F2})");
            if (!s_flatOnTheCpuToo.Contains((bulb, driver))) Assert.True(c.Distinct().Count() > 100, "precondition: the driver colours the surface");
            return 0;
        });
    }

    [Fact]
    public void The_Component_Colours_Are_The_Maps_Own_However_Far_The_Orbit_Went()
    {
        // The values run to 1e11 here, in both signs. Neighbouring ones have unrelated colours in this map, so
        // a table, a clamp or a neighbour's value would show at nearly every pixel; the light is the same.
        OnCpuAccelerator(() =>
        {
            var g = Draw(Orbit(Bulb.Power, BulbColorDriver.IterComponent, gpu: true), new Bits());
            var c = Draw(Orbit(Bulb.Power, BulbColorDriver.IterComponent, gpu: false), new Bits()).Color;
            Assert.Equal(GpuRouteState.Gpu, g.Route.State);
            int body = c.Count(q => q != c[0]), same = Enumerable.Range(0, c.Length).Count(i => c[i] != c[0] && MeanDrift([c[i]], [g.Color[i]]) <= 1.0);
            output.WriteLine($"{same} of {body} surface pixels have the same colour");
            Assert.True(body > 300 && c.Distinct().Count() > body / 2, "precondition: many different values");
            Assert.True(same > 0.98 * body, $"only {same} of {body} pixels have the map's own colour");
            return 0;
        });
    }

    [Fact]
    public void A_Trap_Out_Of_The_Tables_Reach_Still_Has_The_Right_Colours()
    {
        // Bailout 1000: a table over 0..128,000 would leave a few entries for the whole picture.
        OnCpuAccelerator(() =>
        {
            Action<FractalParameters> far = p => { p.UserBulbBailout = 1000; p.UserBulbOrbitTrapX = 1.5; };
            var g = Draw(Orbit(Bulb.Quaternion, BulbColorDriver.OrbitTrap, gpu: true, far), ColorPalette.BuiltIns[39]);
            Assert.Equal(GpuRouteState.Gpu, g.Route.State);
            double same = MeanDrift(g.Color, Draw(Orbit(Bulb.Quaternion, BulbColorDriver.OrbitTrap, gpu: false, far), ColorPalette.BuiltIns[39]).Color);
            Assert.True(same < 1.0, $"GPU vs CPU mean drift {same:F2}");
            return 0;
        });
    }

    /// <summary>A map that still changes far out: red falls from 250 at 0 to 0 at 1000.</summary>
    private sealed class LongRamp : IColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; }
        public uint InSetColor => 0xFF000000u;
        public int Map(float smooth, float distance, int iterations) => Map(smooth, distance, iterations, 0, 0);
        public int Map(float smooth, float distance, int iterations, float nx, float ny)
            => unchecked((int)(0xFF00C800u | ((uint)Math.Clamp(250f - smooth / 4f, 0f, 250f) << 16)));
    }

    /// <summary>The values of a trap away from the body lie past the table of the other drivers.</summary>
    [Fact]
    public void The_Colour_Table_Reaches_As_Far_As_The_Trap_Values()
    {
        OnCpuAccelerator(() =>
        {
            Action<FractalParameters> aside = p => (p.UserBulbOrbitTrapX, p.UserBulbOrbitTrapY) = (6, 1);
            var c = Draw(Orbit(Bulb.Power, BulbColorDriver.OrbitTrap, gpu: false, aside), new LongRamp()).Color;
            var lit = c.Where(q => ((q >> 8) & 0xFF) > 60).ToArray();
            // The other drivers' table ends at 264: red : green is 0.92 there.
            Assert.True(lit.Length > 100 && lit.Count(q => ((q >> 16) & 0xFF) < 0.8 * ((q >> 8) & 0xFF)) > 0.7 * lit.Length, "precondition: most values are past the other drivers' table");
            var g = Draw(Orbit(Bulb.Power, BulbColorDriver.OrbitTrap, gpu: true, aside), new LongRamp());
            Assert.Equal(GpuRouteState.Gpu, g.Route.State);
            double same = MeanDrift(g.Color, c);
            Assert.True(same < 0.3, $"GPU vs CPU mean drift {same:F2}");
            return 0;
        });
    }

    /// <summary>A wide range gets more entries, not coarser ones; without a range the table is the usual one.</summary>
    [Fact]
    public void A_Wide_Colour_Table_Keeps_Its_Entries_Close()
    {
        var sp = GpuShadingParams.Build(LightingFxData.CreateDefault());
        GpuAlbedoLut.Bake(new LongRamp(), 256.0, 4.0, 1.5, ref sp);
        var (usual, usualEnd) = (sp.AlbedoLutSmooth, sp.AlbedoSMax);
        foreach (double range in new[] { 600.0, 2000.0, 4000.0 })
        {
            var lut = GpuAlbedoLut.Bake(new LongRamp(), 256.0, 4.0, 1.5, ref sp, range);
            Assert.True(sp.AlbedoSMax >= range && sp.AlbedoSMax >= usualEnd);
            Assert.Equal(sp.AlbedoLutSmooth * sp.AlbedoLutNormals * sp.AlbedoLutNormals, lut.Length);
            Assert.True(sp.AlbedoSMax / (sp.AlbedoLutSmooth - 1) <= GpuAlbedoLut.WideStep + 1e-9, $"range {range}: entries {sp.AlbedoSMax / (sp.AlbedoLutSmooth - 1):F2} apart");
        }
        GpuAlbedoLut.Bake(new LongRamp(), 256.0, 4.0, 1.5, ref sp, 100.0);
        Assert.Equal((usual, usualEnd), (sp.AlbedoLutSmooth, sp.AlbedoSMax));
    }

    [Fact]
    public void The_Orbit_Colours_Belong_To_The_Slice_Shown()
    {
        OnCpuAccelerator(() =>
        {
            Action<FractalParameters> slice = p => (p.UserBulbSource, p.UserBulbJuliaMode, p.UserBulbJuliaCW, p.UserBulbJuliaCX, p.UserBulbJuliaCY, p.UserBulbQuatSliceW, p.UserBulbOrbitTrapX)
                = ("qpow(z, 2) + c", true, -0.2, 0.6, 0.2, 0.35, 0.3);
            Action<FractalParameters> middle = p => { slice(p); p.UserBulbQuatSliceW = 0; };
            var g = Draw(Orbit(Bulb.Quaternion, BulbColorDriver.OrbitTrap, gpu: true, slice), ColorPalette.BuiltIns[39]);
            Assert.Equal(GpuRouteState.Gpu, g.Route.State);
            double same = MeanDrift(g.Color, Draw(Orbit(Bulb.Quaternion, BulbColorDriver.OrbitTrap, gpu: false, slice), ColorPalette.BuiltIns[39]).Color);
            double other = MeanDrift(g.Color, Draw(Orbit(Bulb.Quaternion, BulbColorDriver.OrbitTrap, gpu: false, middle), ColorPalette.BuiltIns[39]).Color);
            Assert.True(other > 2, "precondition: another slice looks different");
            Assert.True(same < 1.0, $"GPU vs CPU mean drift {same:F2}");
            return 0;
        });
    }

    /// <summary>#2385 — the orbit's start is 0 for every point outside Julia mode, and so is the default
    /// trap point: with the start counted the whole surface had one colour.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Default_Trap_Colours_The_Surface(bool gpu)
    {
        OnCpuAccelerator(() =>
        {
            // Not the quaternion square: outside Julia mode that set is a ball, and one distance is right for it.
            foreach (var bulb in new[] { Bulb.Power, Bulb.Chain })
            {
                // The light changes brightness only, so with one colour from the map red : green would be one ratio.
                var map = new Ramp();
                var body = Draw(Orbit(bulb, BulbColorDriver.OrbitTrap, gpu), map).Color.Where(q => q != map.InSetColor && ((q >> 8) & 0xFF) > 40)
                    .Select(q => ((q >> 16) & 0xFF) / (double)((q >> 8) & 0xFF)).OrderBy(v => v).ToArray();
                double low = body[body.Length / 20], high = body[body.Length * 19 / 20];
                output.WriteLine($"{bulb}: {body.Length} points, red : green {low:F2} .. {high:F2}");
                Assert.True(high > low + 0.1, $"{bulb}: red : green {low:F2} .. {high:F2}");
            }
            return 0;
        });
    }

    [Fact]
    public void In_Julia_Mode_The_Start_Counts()
    {
        // It is the point itself there. A trap on the surface point's own side: the nearest iterate is the start.
        var p = Orbit(Bulb.NumericalJulia, BulbColorDriver.OrbitTrap, gpu: false);
        p.UserBulbSource = "z*0 + c";                 // every later iterate is C = (0.4, 0.3, -0.2)
        (p.UserBulbOrbitTrapX, p.UserBulbOrbitTrapY, p.UserBulbOrbitTrapZ) = (3, 0, 0);
        var calc = new UserBulbCalculator(8, 8) { ColorMap = new Bits(), FractalParameters = p };
        calc.Compile(p.UserBulbSource!);
        var colour = calc.MakeExportColor((x, y, z) => 0)!;
        uint Of(double v) => (uint)new Bits().Map((float)(v * 128.0), 0, 256);
        Assert.Equal(Of(1.0), colour(2, 0, 0, 1, 0, 0));                                                        // the start is nearer
        Assert.Equal(Of(Math.Sqrt(2.6 * 2.6 + 0.09 + 0.04)), colour(-2, 0, 0, 1, 0, 0));                        // C is nearer
        p.UserBulbJuliaMode = false;                  // now C is the point and the start is 0
        var c = calc.MakeExportColor((x, y, z) => 0)!;
        Assert.Equal(Of(5.0), c(-2, 0, 0, 1, 0, 0));  // not 3, the start's distance
    }

    /// <summary>One calculator, as in the dialog: the kernel compiled for step + depth has no orbit pass.</summary>
    [Theory]
    [InlineData(Bulb.Quaternion)]
    [InlineData(Bulb.Chain)]
    public void Switching_The_Driver_Compiles_The_Orbit_Pass(Bulb bulb)
    {
        OnCpuAccelerator(() =>
        {
            var calc = new UserBulbCalculator(W, H) { ColorMap = ColorPalette.BuiltIns[39], FractalParameters = Orbit(bulb, BulbColorDriver.StepDepth, gpu: true) };
            calc.Calculate(CancellationToken.None);
            Assert.Equal(GpuRouteState.Gpu, calc.LastGpuRoute.State);
            calc.FractalParameters = Orbit(bulb, BulbColorDriver.EscapeAngle, gpu: true);
            calc.Calculate(CancellationToken.None);
            Assert.Equal(GpuRouteState.Gpu, calc.LastGpuRoute.State);
            double same = MeanDrift(calc.ColorBuffer, Draw(Orbit(bulb, BulbColorDriver.EscapeAngle, gpu: false), ColorPalette.BuiltIns[39]).Color);
            Assert.True(same < 1.0, $"GPU vs CPU mean drift {same:F2}");
            return 0;
        });
    }

    [Fact]
    public void Only_The_Orbit_Drivers_Compile_The_Orbit_Pass()
    {
        string plain = UserBulbSandboxGpuCompiler.SpliceIntoTemplate("    // step\n", quatMode: true);
        string orbit = UserBulbSandboxGpuCompiler.SpliceIntoTemplate("    // step\n", quatMode: true, orbitColours: true);
        Assert.Contains("=> (0.0, 0.0, 0.0, 0.0, 0.0);", plain);
        Assert.DoesNotContain("q.TrapFrom", plain);
        Assert.Contains("q.TrapFrom", orbit);
    }

    [Theory]
    [InlineData(BulbColorDriver.StepDepth)]
    [InlineData(BulbColorDriver.OrbitTrap)]        // #1202 — each kernel has its own orbit pass
    [InlineData(BulbColorDriver.EscapeAngle)]
    public void Legacy_And_Sandbox_Kernels_Render_The_Same_Frame(BulbColorDriver driver)
    {
        // The legacy path (built-in triplex DE, compiled with Engine) and the sandbox
        // path (the same template text, user DE spliced in, Roslyn-compiled) share one
        // shading body: for the triplex the built-in DE implements, the frames agree.
        OnCpuAccelerator(() =>
        {
            var q = new GpuRenderParams
            {
                Width = 48, Height = 36,
                CamZ = -3.0, FwdZ = 1.0, RightX = 1.0, UpY = 1.0,
                FovScale = Math.Tan(Math.PI / 6.0), Aspect = 48.0 / 36.0,
                DEIter = 8, MaxSteps = 96, Eps = 1e-3, Bailout = 4.0, CullRadiusSq = 4.0,
                Power = 8.0, UseAnalyticDE = 1,   // the built-in DE is the analytic power DE
                InSetColor = 0xFF000000u,
                ColorDriver = (int)driver, TrapX = 0.3, TrapY = -0.2, TrapZ = 0.1, TrapFrom = 1,
            };
            var r = UserBulbGpuDispatch.Raymarch(in q);
            var sp = GpuShadingParams.Build(LightingFxData.CreateDefault());
            uint[] lut = GpuAlbedoLut.Bake(ColorPalette.BuiltIns[39], 256.0, 4.0, 8.0, ref sp);
            var legacy = new uint[48 * 36];
            using var gpu = new UserBulbGpuCalculator();
            Assert.True(gpu.Render(legacy, null, r, sp, q, null, null, null, null, lut, null), gpu.LastError);
            using var sbx = new UserBulbSandboxGpuCompiler();
            Assert.True(sbx.TryCompile("triplex(z, 8) + c", Array.Empty<string>(), quatMode: false, orbitColours: driver != BulbColorDriver.StepDepth), sbx.LastError);
            var sandbox = new uint[48 * 36];
            Assert.True(sbx.Render(sandbox, new[] { 0.0 }, r, sp, q, null, null, null, null, lut, null), sbx.LastError);
            double d = MeanDrift(legacy, sandbox);
            Assert.True(legacy.Count(c => c != q.InSetColor) > legacy.Length / 10, "the legacy frame shows almost no surface");
            Assert.True(d < 1.0, $"legacy vs sandbox kernel drift {d:F2}");
            return 0;
        });
    }

    [Fact]
    public void Sandbox_Kernel_Is_The_Shared_Template_With_The_User_De()
    {
        // The splice keeps everything outside the USERDE region byte-for-byte.
        string spliced = UserBulbSandboxGpuCompiler.SpliceIntoTemplate("    // step\n", quatMode: false);
        Assert.Contains("public static class SandboxBulbShade", spliced);
        Assert.Contains("=> SandboxDE(cx, cy, cz, q, __p);", spliced);
        Assert.DoesNotContain("TriplexPower", spliced);
        Assert.Contains("GpuKernelUtils.ComposeSurfacePbr(", spliced);   // the family shading body
    }
}
