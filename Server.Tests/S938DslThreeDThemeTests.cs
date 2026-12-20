// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #938 — "User Equation / DSL renders no longer support 3D colour themes".
// Review result: the DSL interpreter (User Equation), the Sandbox and the
// generated (CalcGen) calculators all light a 3D (Phong) theme on the first
// pass. The Adaptive slider (histogram equalisation) did not on the generated
// calculators: the template's recolour passed zero normals, so a CalcGen User
// Equation or any Generated* type went flat as soon as Adaptive was above 0.
// The template now keeps the per-pixel normal (NormalX/YBuffer).
//
// Independent check: each path is compared with the same equation rendered
// with the normal switched off (UserEquationSkipJacobian = true, the flat
// reference). A lit theme must differ from flat, with Adaptive off and on;
// the generated calculator must also match the interpreter.

using System;
using System.Linq;
using System.Threading;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S938DslThreeDThemeTests(ITestOutputHelper output)
{
    private const int W = 96, H = 64;
    private const double Cx = -0.745, Cy = 0.11, Zoom = 60;
    private const int Iter = 600;

    private static IColorMap Theme() => new New3DPhongMap();

    private static int Diff(uint[] a, uint[] b)
    {
        int n = 0;
        for (int i = 0; i < W * H; i++)
            for (int k = 0; k < 3; k++)
                if (Math.Abs((int)((a[i] >> (8 * k)) & 0xFF) - (int)((b[i] >> (8 * k)) & 0xFF)) > 4) { n++; break; }
        return n;
    }

    private static uint[] Interpreter(bool flat, int adaptive)
    {
        var p = new FractalParameters { UserEquationSource = "z*z + c", UserEquationSkipJacobian = flat };
        var c = new UserEquationCalculator(W, H)
        { CenterX = Cx, CenterY = Cy, Zoom = Zoom, MaxIterations = Iter, ColorMap = Theme(), FractalParameters = p };
        c.Compile("z*z + c");
        c.Calculate(CancellationToken.None);
        if (adaptive > 0) c.ApplyHistogramEqualization(adaptive / 100.0);
        return c.ColorBuffer.Take(W * H).ToArray();
    }

    private static uint[] Sandbox(int adaptive)
    {
        var p = new FractalParameters { SandboxSource = "z*z + c" };
        var c = new SandboxCalculator(W, H)
        { CenterX = Cx, CenterY = Cy, Zoom = Zoom, MaxIterations = Iter, ColorMap = Theme(), FractalParameters = p };
        c.Calculate(CancellationToken.None);
        if (adaptive > 0) c.ApplyHistogramEqualization(adaptive / 100.0);
        return c.ColorBuffer.Take(W * H).ToArray();
    }

    private static uint[] Generated(int adaptive)
    {
        var c = new FracturingFog.Calculators.Generated.MandelbrotZ2Calculator(W, H)
        { CenterX = Cx, CenterY = Cy, Zoom = Zoom, MaxIterations = Iter, ColorMap = Theme() };
        c.Calculate(CancellationToken.None);
        if (adaptive > 0) c.ApplyHistogramEqualization(adaptive / 100.0);
        return c.ColorBuffer.Take(W * H).ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    public void Every_Dsl_Path_Lights_A_3D_Theme(int adaptive)
    {
        var flat = Interpreter(flat: true, adaptive);
        int interp = Diff(Interpreter(flat: false, adaptive), flat);
        int sandbox = Diff(Sandbox(adaptive), flat);
        int gen = Diff(Generated(adaptive), flat);
        output.WriteLine($"Adaptive {adaptive}: lit vs flat px — interpreter {interp}, sandbox {sandbox}, generated {gen} of {W * H}");

        int min = W * H / 10;
        Assert.True(interp > min, $"User Equation interpreter is lit ({interp} px differ from flat)");
        Assert.True(sandbox > min, $"Sandbox is lit ({sandbox} px differ from flat)");
        Assert.True(gen > min, $"generated calculator is lit ({gen} px differ from flat)");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void The_Generated_Calculator_Matches_The_Interpreter(int adaptive)
    {
        int d = Diff(Generated(adaptive), Interpreter(flat: false, adaptive));
        output.WriteLine($"Adaptive {adaptive}: generated vs interpreter {d} px differ");
        Assert.True(d <= W * H / 100, $"generated and interpreter agree ({d} px differ)");
    }
}
