// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1952 (epic #1253) — a User Equation as an IDeepOrbitMap, so the deep finders (DeepGeneralFinder: Zoom to
// minibrot, Snap to spiral, Julia morph) work on it past double. Abstractions has only the double interpreter
// (UserEquationMap); the BigFloat evaluator of the equation's AST is AstPlan.Eval here, the one the
// perturbation engine computes its reference orbit with, so finder and renderer iterate the same map.
//
//   • Taken exactly when the calculator renders the equation past double (UserEquationCalculator.Deep): no
//     z₀ seed, no bailout condition, not prev or n, and operators the engine has a plan for.
//   • Jacobians: for an equation built from holomorphic operators ∂f/∂z and ∂f/∂c are derived symbolically
//     (AstDifferentiator) and evaluated in BigFloat. Beside a critical point z* ≠ 0 the difference z − z* is
//     all there is to ∂f/∂z, and a rounded z has lost it. With conj, re, im, abs or a piecewise operator:
//     R2Plan's 2×2 matrices at the rounded point, as the built-in Tricorn and Burning Ship.
//   • The finders look for z_p(0) = 0. That is the nucleus of a minibrot only when z₀ = 0 is a critical point
//     of the equation, so the local degree d there is measured (|f(h) − f(0)| ~ |a|·h^d for two tiny h), and
//     without one (d = 1) or with a fractional power DeepNuclei is false and WhyNoNuclei says so.
//     Misiurewicz points, the spiral centres of z₀'s own orbit, do not need it.
//   • In double (IOrbitMap) it is UserEquationMap itself: the shallow finders are unchanged.

using System;
using System.Linq;
using System.Numerics;
using FracturingFog.Abstractions.Explore;
using FracturingFog.CalculatorGen;
using FracturingFog.CalculatorGen.Parser;
using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Perturbation;

namespace FracturingFog.Explore;

public sealed class DeepEquationMap : IDeepOrbitMap
{
    private readonly UserEquationMap _double;
    private readonly AstNode _step;
    private readonly AstNode? _dz, _dc;   // null: use _r2
    private readonly R2Plan? _r2;

    private DeepEquationMap(UserEquationMap inDouble, AstNode step)
    {
        _double = inDouble;
        _step = step;
        if (IsHolomorphic(step)) { _dz = AstDifferentiator.DpDz(step); _dc = AstDifferentiator.DpDc(step); }
        else _r2 = R2Plan.TryCreate(step, EscapeRadius * EscapeRadius, out _);
        (CriticalDegree, DeepNuclei, WhyNoNuclei) = Critical();
    }

    /// <summary>The map of the User Equation in <paramref name="p"/>, or null with the reason when the renderer
    /// does not take the equation past double either.</summary>
    public static DeepEquationMap? TryCreate(FractalParameters p, out string? why)
    {
        ArgumentNullException.ThrowIfNull(p);
        why = null;
        string src = p.UserEquationSource?.Trim() ?? "";
        if (src.Length == 0) { why = "the User Equation has no source"; return null; }
        if (!string.IsNullOrWhiteSpace(p.UserEquationSeed)) { why = "a z₀ seed"; return null; }
        if (!string.IsNullOrWhiteSpace(p.UserEquationBailoutCondition)) { why = "a bailout condition"; return null; }
        SandboxExpression step;
        try
        {
            string dsl = EquationPreprocessor.Preprocess(src, out PreprocessDiagnostic? diag);
            if (diag != null) { why = diag.Message; return null; }
            step = SandboxExpression.Parse(dsl);
        }
        catch (Exception ex) { why = ex.Message; return null; }
        if (!UserEquationMap.IsAutonomous(step)) { why = "a step that depends on n or prev"; return null; }
        var lowered = CalcGenLowering.Lower(step);
        if (!lowered.Ok) { why = lowered.Refusal; return null; }
        double bailout2 = p.EscapeRadius > 0 ? p.EscapeRadius * p.EscapeRadius : 1024.0;
        if (AstPlan.TryCreateAny(lowered.Ast!, bailout2, out why) == null) return null;
        return new DeepEquationMap(new UserEquationMap(step, null, p.EscapeRadius, src), lowered.Ast!);
    }

    public string Name => _double.Name;
    public double EscapeRadius => _double.EscapeRadius;
    public int StepCost => _double.StepCost;
    public void Start(V2 c, out V2 z0, out M2 dz0dc) => _double.Start(c, out z0, out dz0dc);
    public void Step(V2 z, V2 c, out V2 next, out M2 a, out M2 b) => _double.Step(z, c, out next, out a, out b);
    public V2 Next(V2 z, V2 c) => _double.Next(z, c);

    public int CriticalDegree { get; }
    public bool DeepNuclei { get; }

    /// <summary>Why the deep minibrot search is refused (null when it is not).</summary>
    public string? WhyNoNuclei { get; }

    public void StepBig(ref BigFloat zr, ref BigFloat zi, BigFloat cr, BigFloat ci, int prec)
        => (zr, zi) = AstPlan.Eval(_step, zr, zi, cr, ci, prec);

    public void Jacobians(BigFloat zr, BigFloat zi, BigFloat cr, BigFloat ci, int prec, out M2 a, out M2 b)
    {
        if (_dz != null)
        {
            var (ar, ai) = AstPlan.Eval(_dz, zr, zi, cr, ci, prec);
            var (br, bi) = AstPlan.Eval(_dc!, zr, zi, cr, ci, prec);
            a = M2.Complex(ar.ToDouble(), ai.ToDouble());
            b = M2.Complex(br.ToDouble(), bi.ToDouble());
            return;
        }
        double x = zr.ToDouble(), y = zi.ToDouble(), p = cr.ToDouble(), q = ci.ToDouble();
        var m = _r2!.DzJacobian(x, y, p, q);
        var n = default(RealMat2);
        _r2.JacobianStep(x, y, p, q, ref n);   // from a zero Jacobian: ∂f/∂c
        a = new M2(m.M11, m.M12, m.M21, m.M22);
        b = new M2(n.M11, n.M12, n.M21, n.M22);
    }

    public double CriticalCoefficientLog2(BigFloat cr, BigFloat ci, int prec)
    {
        // Over directions, because conj / abs need not grow alike in all of them; for a conformal step equal.
        double sum = 0; int n = 0;
        for (int k = 0; k < Directions; k++)
        {
            double l = GrowthLog2(k, SmallLog2, cr, ci);
            if (double.IsFinite(l)) { sum += l + CriticalDegree * SmallLog2; n++; }
        }
        return n > 0 ? sum / n : 0;
    }

    private const int Directions = 8;
    private const int SmallLog2 = 96;      // h = 2^−96, and 2^−192
    private const int GrowthPrec = 2048;   // f(h) − f(0) keeps its digits up to a degree of ~9

    // log2 |f(h·e^{iθ}, c) − f(0, c)|, h = 2^−below.
    private double GrowthLog2(int direction, int below, BigFloat cr, BigFloat ci)
    {
        double t = 0.3 + direction * Math.PI / 4;   // off the axes and diagonals
        var hr = BigFloat.FromDouble(Math.Cos(t), GrowthPrec).ScaleB(-below);
        var hi = BigFloat.FromDouble(Math.Sin(t), GrowthPrec).ScaleB(-below);
        var o = BigFloat.Zero(GrowthPrec);
        cr = cr.WithPrecision(GrowthPrec); ci = ci.WithPrecision(GrowthPrec);
        var (ar, ai) = AstPlan.Eval(_step, hr, hi, cr, ci, GrowthPrec);
        var (br, bi) = AstPlan.Eval(_step, o, o, cr, ci, GrowthPrec);
        var dr = BigFloat.Sub(ar, br, GrowthPrec).ToFloatExp(); var di = BigFloat.Sub(ai, bi, GrowthPrec).ToFloatExp();
        return new CFx(dr, di).Log2Abs();
    }

    private (int Degree, bool Nuclei, string? Why) Critical()
    {
        double least = double.PositiveInfinity;
        foreach (var (x, y) in new[] { (0.3125, -0.6875), (-1.0625, 0.21875), (0.046875, 1.28125) })
        {
            var cr = BigFloat.FromDouble(x, GrowthPrec); var ci = BigFloat.FromDouble(y, GrowthPrec);
            for (int k = 0; k < Directions; k++)
            {
                double a = GrowthLog2(k, SmallLog2, cr, ci), b = GrowthLog2(k, 2 * SmallLog2, cr, ci);
                if (double.IsFinite(a) && double.IsFinite(b)) least = Math.Min(least, (a - b) / SmallLog2);
            }
        }
        const string start = "Its orbit starts at z₀ = 0, ";
        if (!double.IsFinite(least)) return (2, false, start + "where the step does not depend on z");
        int d = (int)Math.Round(least);
        if (Math.Abs(least - d) > 0.05) return (2, false, start + "where the step grows like a fractional power");
        return d < 2 ? (2, false, start + "which is not a critical point of the equation (f′(0) ≠ 0)") : (d, true, null);
    }

    // Only operators AstDifferentiator has the complex derivative of (PowC, for one, it treats as opaque).
    private static bool IsHolomorphic(AstNode n)
        => n is ZRef or CRef or RealConst or ImagUnit or Neg or Add or Sub or Mul or Div or Pow or Exp or Log or Sin or Cos or Sqrt
           && R2Plan.Children(n).All(IsHolomorphic);
}
