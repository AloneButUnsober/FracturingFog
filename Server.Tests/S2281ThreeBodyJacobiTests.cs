// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2281 — the Jacobi constant C looked live in the Three-Body Lagrange view but
// changed nothing. That is the maths: the view runs Newton-Raphson on
// grad Omega = 0, and the equilibria L1-L5 have no C in them. The bar on the
// System tab now greys out there (caption, no marker, clicks ignored) and the
// number box shows greyed with the reason instead of vanishing.
//
// Independent check first: the engine itself must ignore C in the Lagrange view
// and honour it in the Fates view, or greying the control would hide a real bug.

using System;
using System.Linq;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2281ThreeBodyJacobiTests
{
    private static uint[] Render(ThreeBodyView view, double jacobi)
    {
        var p = new FractalParameters { ThreeBodyView = view, ThreeBodyJacobi = jacobi, ThreeBodyMassRatio = 0.5 };
        var c = new ThreeBodyCalculator(48, 32) { ColorMap = new HsvPalette(), FractalParameters = p, Zoom = ThreeBodyCalculator.DefaultZoom };
        c.Calculate(TestContext.Current.CancellationToken);
        return c.ColorBuffer.Take(48 * 32).ToArray();
    }

    [Fact]
    public void The_Lagrange_View_Ignores_C_And_The_Fates_View_Uses_It()
    {
        int fates = Render(ThreeBodyView.Fates, 3.2).Zip(Render(ThreeBodyView.Fates, 3.9)).Count(t => t.First != t.Second);
        Assert.True(fates > 0, "precondition: C reaches the Fates render");
        Assert.Equal(Render(ThreeBodyView.LagrangeBasins, 3.2), Render(ThreeBodyView.LagrangeBasins, 3.9));
    }

    [Fact]
    public void The_Bar_Takes_Input_Only_Where_C_Is_Used()
    {
        var g = new ThreeBodyGeometry(0.5, new (double, double)[5], new double[5], (_, _) => 0);
        Assert.True(ThreeBodyDiagram.BarAcceptsInput(g, jacobiActive: true));
        Assert.False(ThreeBodyDiagram.BarAcceptsInput(g, jacobiActive: false));
        Assert.False(ThreeBodyDiagram.BarAcceptsInput(null, jacobiActive: true));
    }

    [Fact]
    public void The_Form_Greys_C_In_The_Lagrange_View_And_Says_Why()
    {
        string x = ParamFormXaml.Text("PhysicsBasinsForm");
        Assert.Contains("JacobiActive=\"{Binding TbIsFates}\"", x);
        int box = x.IndexOf("Value=\"{Binding ThreeBodyJacobi, Mode=TwoWay}\"", StringComparison.Ordinal);
        Assert.True(box > 0);
        int start = x.LastIndexOf("<NumericUpDown", box, StringComparison.Ordinal);
        string tag = x.Substring(start, x.IndexOf("/>", box, StringComparison.Ordinal) - start);
        Assert.Contains("IsEnabled=\"{Binding TbIsFates}\"", tag);
        Assert.DoesNotContain("IsVisible=", tag);
        Assert.Contains("ToolTip.ShowOnDisabled=\"True\"", tag);
        Assert.Contains("do not depend on C", tag);
    }
}
