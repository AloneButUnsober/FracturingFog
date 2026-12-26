// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2397 — ILGPU's double sin / cos / tan for NVIDIA cards take turns off the angle in a loop that never ends
// for a huge or infinite one, and its exp doubles up to 2^31 times. GpuMath bounds the argument first. The hang
// itself needs an NVIDIA card that can build the kernel (S860StopConditionTests' self-test equation reaches it),
// so the bounds, the values and the kernels' source are checked here, and that the kernels still compile.

using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FracturingFog.CalculatorGen;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using ILGPU;
using ILGPU.Backends.EntryPoints;
using ILGPU.Backends.PTX;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class GpuMathTests
{
    private static readonly double[] s_sizes = Enumerable.Range(-320, 629).Select(e => Math.Pow(10, e))
        .SelectMany(p => new[] { p, 1.7 * p, 3.3 * p, 7.9 * p }).Where(double.IsFinite).Concat([0.0, double.MaxValue, double.Epsilon]).ToArray();

    // ILGPU's reduction, counted: what the card would do with the angle it is handed.
    private static int Turns(double x)
    {
        int n = 0;
        while (x < -Math.PI && n < 100_000) { x += 2 * Math.PI; n++; }
        while (x > Math.PI && n < 100_000) { x -= 2 * Math.PI; n++; }
        return n;
    }

    [Fact]
    public void Every_Angle_Is_Brought_Into_Range_In_A_Few_Turns()
    {
        Assert.Equal(100_000, Turns(1e17));   // the loop that does not end
        Assert.Equal(100_000, Turns(double.PositiveInfinity));
        foreach (double x in s_sizes.SelectMany(v => new[] { v, -v }))
        {
            double a = GpuMath.Angle(x);
            Assert.True(double.IsFinite(a) && Turns(a) <= 160, $"{x:R} -> {a:R}");
            if (Math.Abs(x) <= GpuMath.MaxPlainAngle) Assert.Equal(BitConverter.DoubleToInt64Bits(x), BitConverter.DoubleToInt64Bits(a));
            else Assert.True(Math.Abs(a) <= 4.0, $"{x:R} -> {a:R}");
        }
        foreach (double x in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Assert.True(double.IsNaN(GpuMath.Angle(x)));
            Assert.Equal(0, Turns(GpuMath.Angle(x)));
        }
    }

    [Fact]
    public void The_Values_Are_Maths_Own()
    {
        var rng = new Random(2397);
        for (int i = 0; i < 20_000; i++)
        {
            double x = (rng.NextDouble() * 2 - 1) * Math.Pow(10, rng.NextDouble() * 4 - 1), y = (rng.NextDouble() * 2 - 1) * 1000;
            Assert.Equal(Math.Exp(x), GpuMath.Exp(x));
            Assert.Equal(Math.Tanh(x), GpuMath.Tanh(x));
            if (Math.Abs(x) < 710) { Assert.Equal(Math.Sinh(x), GpuMath.Sinh(x)); Assert.Equal(Math.Cosh(x), GpuMath.Cosh(x)); }
            Assert.Equal(Math.Pow(x, y), GpuMath.Pow(x, y));
            double s = 1e-15 * Math.Max(1, Math.Abs(x));   // the size's own rounding
            if (Math.Abs(x) <= GpuMath.MaxPlainAngle) s = 0;
            Assert.InRange(Math.Abs(Math.Sin(x) - GpuMath.Sin(x)), 0, s);
            Assert.InRange(Math.Abs(Math.Cos(x) - GpuMath.Cos(x)), 0, s);
        }
        foreach (double x in s_sizes.SelectMany(v => new[] { v, -v }).Concat([double.PositiveInfinity, double.NegativeInfinity, double.NaN, 709.7827128933841, 709.79, -745.13, -745.14]))
        {
            Assert.Equal(Math.Exp(x), GpuMath.Exp(x));
            Assert.Equal(Math.Sinh(x), GpuMath.Sinh(x));
            Assert.Equal(Math.Cosh(x), GpuMath.Cosh(x));
            Assert.Equal(Math.Tanh(x), GpuMath.Tanh(x));
            Assert.Equal(double.IsFinite(x), double.IsFinite(GpuMath.Tan(x)));
            foreach (double b in new[] { 2.0, 0.5, -2.0, -0.5, 1.0, 0.0, 1e300 })
                Assert.Equal(Math.Pow(b, x), GpuMath.Pow(b, x));
        }
    }

    private static readonly Regex s_bare = new(@"(?<![\w.])(?:System\.)?Math\.(Sin|Cos|Tan|Exp|Sinh|Cosh|Tanh|Pow)\(");

    [Theory]
    [InlineData("exp(z) + c", "re(z) > 50", false)]
    [InlineData("sin(z) + cosh(z) + c", "exp(re(z)) > 50", false)]
    [InlineData("z^2.5 + c", null, true)]
    public void A_Generated_Kernel_Asks_GpuMath(string dsl, string? cond, bool staysOnCpu)
    {
        var gen = cond is null ? CalculatorGenApi.Generate(dsl, "GpuMathCase") : CalculatorGenApi.Generate(dsl, "GpuMathCase", stop: new StopCondition(cond, ReplacesModulus: true));
        Assert.True(gen.Ok, gen.Error);
        int from = gen.Source!.IndexOf("private static void Kernel(", StringComparison.Ordinal), to = gen.Source.IndexOf("public void Dispose()", from, StringComparison.Ordinal);
        string kernel = gen.Source[from..to];
        Assert.DoesNotMatch(s_bare, kernel);
        Assert.Matches(s_bare, gen.Source[..from] + (staysOnCpu ? " Math.Sin(" : ""));   // the processor's loops keep the plain calls
        Assert.Equal(staysOnCpu, kernel.Contains("Complex.Pow("));
        Assert.Contains($"s_gpuKernelEnds = {(staysOnCpu ? "false" : "true")};", gen.Source);
        if (staysOnCpu) return;

        // And ILGPU can still turn it into NVIDIA code.
        var k = S860Compile.Load(gen.Source, "GpuMathCaseCalculator").GetMethod("Kernel", BindingFlags.NonPublic | BindingFlags.Static)!;
        using var ctx = GpuAcceleratorHost.CreateContext();
        using var ptx = new PTXBackend(ctx, new CudaCapabilityContext(CudaArchitecture.SM_80), CudaArchitecture.SM_80, CudaInstructionSet.ISA_70, null!);
        Assert.Contains(".entry", ((PTXCompiledKernel)ptx.Compile(EntryPointDescription.FromImplicitlyGroupedKernel(k), KernelSpecialization.Empty)).PTXAssembly);
    }

    [Fact]
    public void A_User_Bulb_Equation_And_Its_Helpers_Ask_GpuMath()
    {
        string src = UserBulbSandboxGpuCompiler.SpliceIntoTemplate("double User(double x) => Math.Sin(1 / x) + Math.Abs(x) * Math.Exp(x) + MyMath.Sin(x);\n", quatMode: false);
        Assert.Contains("GpuMath.Sin(1 / x) + Math.Abs(x) * FracturingFog.Calculators.Gpu.GpuMath.Exp(x) + MyMath.Sin(x)", src);
        foreach (string file in new[] { "Quat.cs", "Vec3GpuOps.cs" })
        {
            string text = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "Engine", "Models", file));
            Assert.DoesNotMatch(s_bare, Regex.Replace(text, @"//.*", ""));
        }
    }

    private static string RepoRoot()
    {
        var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "FracturingFogCLD.sln"))) d = d.Parent;
        return d!.FullName;
    }
}
