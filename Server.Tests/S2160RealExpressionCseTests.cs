// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2160 — RealExpression shared subexpressions, fused system delegate, node budget.
// Independent checks:
//   • every shipped physics formula (User Potential / User Lens / User Hamiltonian presets and
//     defaults, plus real-Newton potentials): the fused delegate is bit-identical to the old
//     separate, unshared delegates (so existing renders cannot change) and agrees with the
//     interpreter Eval() (the independent reference) on random states;
//   • a 10-variable coupled system's Jacobian: the fused outputs equal per-entry Eval(), the
//     Jacobian equals central finite differences of the values, it compiles to fewer distinct
//     nodes than the unshared trees (counted), and it evaluates faster than 110 separate
//     delegates (measured, best of 3);
//   • a chain of 40 lets, each reading the previous one twice: parse, derivative and compile stay
//     fast (the unshared tree has ~2^40 nodes), and the value equals a direct C# loop;
//   • the node budget: an expression past MaxDistinctNodes is refused with a reason, and that
//     reason reaches the family's Error text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using FracturingFog.Models;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2160RealExpressionCseTests
{
    private readonly ITestOutputHelper _out;
    public S2160RealExpressionCseTests(ITestOutputHelper output) => _out = output;

    private static readonly string[] Xy = { "x", "y" };
    private static readonly string[] Xyz = { "x", "y", "z" };

    // Shipped sources: the family defaults and the preset regions (FractalRegion built-ins).
    public static IEnumerable<object[]> Shipped()
    {
        string[] ham2 = { "x", "y", "px", "py" };
        string[] ham3 = { "x", "y", "z", "px", "py", "pz" };
        yield return new object[] { FractalParameters.UserHamDefaultSource, ham2 };
        yield return new object[] { "(px^2 + py^2 + pz^2)/2 + (x^2 + y^2 + z^2)/2 + x^2*y - y^3/3 + 0.5*x*z^2", ham3 };
        yield return new object[] { "(px^2 + py^2)/2 + y*px - x*py - 0.5/sqrt((x + 0.5)^2 + y^2) - 0.5/sqrt((x - 0.5)^2 + y^2)", ham2 };
        yield return new object[] { FractalParameters.UserPotentialDefaultSource, Xy };
        yield return new object[] { "(x^2 + y^2)/2 - (x^4 + y^4)/4", Xy };
        yield return new object[] { "-(x^2 + y^2)/2 - 0.5/sqrt((x + 0.5)^2 + y^2) - 0.5/sqrt((x - 0.5)^2 + y^2)", Xy };
        yield return new object[] { "let r = sqrt(x^2 + y^2) in r^2/2 - r^3/3 + 0.1*x", Xy };
        yield return new object[] { FractalParameters.BlackHoleLensDefaultSource, Xyz };
        yield return new object[] { "1 + 0.25*(1/sqrt((x - 2.0)^2 + y^2 + z^2) + 1/sqrt((x - 1.414213562373)^2 + (y - 1.414213562373)^2 + z^2) + 1/sqrt(x^2 + (y - 2.0)^2 + z^2) + 1/sqrt((x + 1.414213562373)^2 + (y - 1.414213562373)^2 + z^2) + 1/sqrt((x + 2.0)^2 + y^2 + z^2) + 1/sqrt((x + 1.414213562373)^2 + (y + 1.414213562373)^2 + z^2) + 1/sqrt(x^2 + (y + 2.0)^2 + z^2) + 1/sqrt((x - 1.414213562373)^2 + (y + 1.414213562373)^2 + z^2))", Xyz };
        yield return new object[] { "1 + 1.5*exp(-(x^2 + y^2 + z^2)/2)", Xyz };
        yield return new object[] { "x^3 - 3*x*y^2 + 0.2*(x^2 + y^2)^2", Xy };
        yield return new object[] { "log(x^2 + y^2 + 1) * cos(x*y) + (x > 0 ? x^2 : -y)", Xy };
    }

    [Theory]
    [MemberData(nameof(Shipped))]
    public void Fused_Delegate_Is_BitIdentical_To_Unshared_And_Agrees_With_Eval(string src, string[] vars)
    {
        Assert.True(RealExpression.TryParse(src, vars, out var f, out var err), err);
        int n = vars.Length;
        // Values: f and its gradient; Jacobian on => the Hessian too (what RealNewton / a lens use).
        var values = new List<RealExpression> { f! };
        for (int k = 0; k < n; k++) values.Add(f!.Derivative(k));
        var sys = RealSystemFunction.Compile(values, jacobian: true);
        Assert.Equal(values.Count * (1 + n), sys.OutputCount);

        // The reference: every output as its own unshared tree, compiled separately (the old path).
        var refs = new List<RealExpression>(values);
        foreach (var e in values) for (int j = 0; j < n; j++) refs.Add(e.Derivative(j));
        var separate = refs.Select(e => e.Compile()).ToArray();

        var rng = new Random(2160);
        var v = new double[n];
        var o = new double[sys.OutputCount];
        for (int trial = 0; trial < 200; trial++)
        {
            for (int k = 0; k < n; k++) v[k] = rng.NextDouble() * 3 - 1.5;
            sys.Evaluate(v, o);
            for (int i = 0; i < refs.Count; i++)
            {
                double s = separate[i](v);
                Assert.True(BitConverter.DoubleToInt64Bits(s) == BitConverter.DoubleToInt64Bits(o[i]),
                    $"{src} output {i} at [{string.Join(", ", v)}]: fused {o[i]:R} vs separate {s:R}");
                double ev = refs[i].Eval(v);
                if (double.IsFinite(ev))
                    Assert.True(Math.Abs(ev - o[i]) <= 1e-12 * (1 + Math.Abs(ev)), $"{src} output {i}: fused {o[i]:R} vs Eval {ev:R}");
            }
        }
        Assert.True(sys.DistinctNodes <= sys.TreeNodes);
    }

    // x' _i = sum_j sin(x_j - x_i) + 1 / sqrt(1 + x_i^2 + x_{i+1}^2): ten coupled variables.
    private static (string[] Vars, RealExpression[] F) TenVariableSystem()
    {
        const int n = 10;
        var vars = Enumerable.Range(0, n).Select(i => "x" + i).ToArray();
        var f = new RealExpression[n];
        for (int i = 0; i < n; i++)
        {
            var sb = new StringBuilder();
            for (int j = 0; j < n; j++) if (j != i) sb.Append($"sin(x{j} - x{i}) + ");
            sb.Append($"1/sqrt(1 + x{i}^2 + x{(i + 1) % n}^2)");
            Assert.True(RealExpression.TryParse(sb.ToString(), vars, out f[i]!, out var err), err);
        }
        return (vars, f);
    }

    [Fact]
    public void Ten_Variable_Jacobian_Matches_Eval_And_Finite_Differences_And_Shares_Nodes()
    {
        var (vars, f) = TenVariableSystem();
        int n = vars.Length;
        var sys = RealSystemFunction.Compile(f, jacobian: true);
        Assert.Equal(n + n * n, sys.OutputCount);
        _out.WriteLine($"10-variable system + Jacobian: {sys.TreeNodes} nodes unshared, {sys.DistinctNodes} distinct");
        Assert.True(sys.DistinctNodes < sys.TreeNodes, $"{sys.DistinctNodes} distinct vs {sys.TreeNodes} unshared");

        var rng = new Random(7);
        var v = new double[n];
        var o = new double[sys.OutputCount];
        for (int trial = 0; trial < 50; trial++)
        {
            for (int k = 0; k < n; k++) v[k] = rng.NextDouble() * 4 - 2;
            sys.Evaluate(v, o);
            for (int i = 0; i < n; i++)
            {
                Assert.True(Math.Abs(f[i].Eval(v) - o[i]) <= 1e-12 * (1 + Math.Abs(o[i])), $"f{i}");
                for (int j = 0; j < n; j++)
                {
                    double jac = o[n + i * n + j];
                    Assert.True(Math.Abs(f[i].Derivative(j).Eval(v) - jac) <= 1e-12 * (1 + Math.Abs(jac)), $"J[{i},{j}] vs Eval");
                    // Independent of the symbolic rules: central differences of the values.
                    const double h = 1e-6;
                    var vp = (double[])v.Clone(); vp[j] += h;
                    var vm = (double[])v.Clone(); vm[j] -= h;
                    double fd = (f[i].Eval(vp) - f[i].Eval(vm)) / (2 * h);
                    Assert.True(Math.Abs(fd - jac) <= 1e-6 * (1 + Math.Abs(jac)), $"J[{i},{j}] = {jac} vs finite difference {fd}");
                }
            }
        }
    }

    [Fact]
    public void Ten_Variable_Jacobian_Fused_Evaluates_Faster_Than_Separate_Delegates()
    {
        var (vars, f) = TenVariableSystem();
        int n = vars.Length;
        var sys = RealSystemFunction.Compile(f, jacobian: true);
        var separate = f.Select(e => e.Compile())
                        .Concat(f.SelectMany(e => Enumerable.Range(0, n).Select(j => e.Derivative(j).Compile())))
                        .ToArray();
        var v = Enumerable.Range(0, n).Select(i => 0.1 * i - 0.4).ToArray();
        var o = new double[sys.OutputCount];
        const int reps = 20000;

        double Time(Action body)
        {
            double best = double.MaxValue;
            for (int round = 0; round < 3; round++)
            {
                var sw = Stopwatch.StartNew();
                for (int r = 0; r < reps; r++) body();
                best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
            }
            return best;
        }

        double sink = 0;
        sys.Evaluate(v, o);
        foreach (var d in separate) sink += d(v);   // JIT both before timing
        double fused = Time(() => sys.Evaluate(v, o));
        double apart = Time(() => { for (int i = 0; i < separate.Length; i++) o[i] = separate[i](v); });
        _out.WriteLine($"{reps} evaluations of 110 outputs: fused {fused:F1} ms, separate {apart:F1} ms ({apart / fused:F2}x); sink {sink:F3}");
        Assert.True(fused < apart, $"fused {fused:F1} ms is not faster than separate {apart:F1} ms");
    }

    [Fact]
    public void Let_Chain_Reading_Each_Name_Twice_Stays_Linear_And_Exact()
    {
        const int depth = 40;
        var sb = new StringBuilder("let a0 = x*y + 0.25 in ");
        for (int k = 1; k <= depth; k++) sb.Append($"let a{k} = sin(a{k - 1}) + 0.5*a{k - 1} in ");
        sb.Append($"a{depth}");
        var sw = Stopwatch.StartNew();
        Assert.True(RealExpression.TryParse(sb.ToString(), Xy, out var f, out var err), err);
        var fx = f!.Derivative(0);
        var c = f.Compile();
        var cx = fx.Compile();
        sw.Stop();
        _out.WriteLine($"depth {depth}: {f.TreeNodeCount} unshared nodes, {f.DistinctNodeCount} distinct; " +
                       $"derivative {fx.DistinctNodeCount} distinct; parse + d/dx + compile {sw.ElapsedMilliseconds} ms");
        Assert.True(f.TreeNodeCount > 1L << 40, "the unshared tree should be exponential in the depth");
        Assert.True(f.DistinctNodeCount < 10 * depth, $"{f.DistinctNodeCount} distinct nodes");
        Assert.True(sw.ElapsedMilliseconds < 10_000, $"took {sw.ElapsedMilliseconds} ms");

        var rng = new Random(3);
        for (int trial = 0; trial < 20; trial++)
        {
            double x = rng.NextDouble() * 2 - 1, y = rng.NextDouble() * 2 - 1;
            double a = x * y + 0.25;
            for (int k = 1; k <= depth; k++) a = Math.Sin(a) + 0.5 * a;
            Assert.Equal(BitConverter.DoubleToInt64Bits(a), BitConverter.DoubleToInt64Bits(c(new[] { x, y })));
            const double h = 1e-6;
            double fd = (c(new[] { x + h, y }) - c(new[] { x - h, y })) / (2 * h);
            Assert.True(Math.Abs(fd - cx(new[] { x, y })) <= 1e-5 * (1 + Math.Abs(fd)), $"d/dx {cx(new[] { x, y })} vs {fd}");
        }
    }

    // Wide but shallow: groups of 50 terms in parentheses, so the depth stays far under MaxDepth.
    private static string HugeSource(int terms)
    {
        var sb = new StringBuilder();
        for (int k = 1; k <= terms; k++)
        {
            if (k % 50 == 1) sb.Append(k > 1 ? " + (" : "(");
            else sb.Append(" + ");
            sb.Append("sin(x*").Append(k.ToString(CultureInfo.InvariantCulture)).Append(" + y)");
            if (k % 50 == 0 || k == terms) sb.Append(')');
        }
        return sb.ToString();
    }

    [Fact]
    public void Past_The_Node_Budget_A_Compile_Is_Refused_With_A_Reason()
    {
        Assert.True(RealExpression.TryParse(HugeSource(4500), Xy, out var f, out var err), err);
        Assert.True(f!.DistinctNodeCount > RealExpression.MaxDistinctNodes);
        var ex = Assert.Throws<RealExpressionTooLargeException>(() => f.Compile());
        Assert.Contains("too large to compile", ex.Message);
        Assert.Equal(RealExpression.MaxDistinctNodes, ex.Limit);
        Assert.Throws<RealExpressionTooLargeException>(() => RealSystemFunction.Compile(new[] { f }));

        // Under the budget still compiles.
        Assert.True(RealExpression.TryParse(HugeSource(200), Xy, out var small, out err), err);
        Assert.True(double.IsFinite(small!.Compile()(new[] { 0.1, 0.2 })));

        // The reason reaches the family's error text.
        var model = UserPotentialModel.For(HugeSource(4500), null);
        Assert.NotNull(model.Error);
        Assert.Contains("too large to compile", model.Error);
    }

    [Fact]
    public void Too_Deep_A_Tree_Is_Refused_At_Parse_With_A_Reason()
    {
        // A flat 3000-term sum nests 3000 levels deep: refused with a message, not a stack overflow.
        string deep = string.Join(" + ", Enumerable.Range(1, 3000).Select(k => $"x*{k}"));
        Assert.False(RealExpression.TryParse(deep, Xy, out _, out var err));
        Assert.Contains("nested too deeply", err);
        Assert.Contains("too deeply", UserPotentialModel.For(deep, null).Error);
        // The same terms grouped in parentheses parse and compile.
        string grouped = string.Join(" + ", Enumerable.Range(0, 60).Select(g =>
            "(" + string.Join(" + ", Enumerable.Range(1, 50).Select(k => $"x*{g * 50 + k}")) + ")"));
        Assert.True(RealExpression.TryParse(grouped, Xy, out var f, out err), err);
        Assert.Equal(Enumerable.Range(1, 3000).Sum(k => 0.5 * k), f!.Compile()(new[] { 0.5, 0.0 }), 6);
    }

    [Fact]
    public void System_Requires_Matching_Variables()
    {
        Assert.True(RealExpression.TryParse("x + y", Xy, out var a, out _));
        Assert.True(RealExpression.TryParse("x + y + z", Xyz, out var b, out _));
        Assert.Throws<ArgumentException>(() => RealSystemFunction.Compile(new[] { a!, b! }));
    }
}
