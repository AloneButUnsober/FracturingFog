// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserBulbQuatPolynomial.cs — #115: the exact derivative of a quaternion polynomial map.
//
// DE mode Analytic on a User Bulb map in quaternion mode. q² + c has had an exact distance
// estimate since #115's first slice; every other map took the numerical Jacobian, five orbits
// a small step apart. This file differentiates the user's own equation instead.
//
// The equation (or chain) becomes a list of operations on quaternions and reals, one result
// each, equal ones shared. Derivative then appends the derivative of every operation that
// depends on z or c, by the rules of non-commuting factors: d(a·b) = da·b + a·db, and q^n as in
// QuatPowerJet. The result is again a list of the same operations, so the CPU compile
// (expression tree) and the GPU source text come from one place and need no calculus.
//
// Three directions are carried: the picture's x, y and z. A quaternion map's derivative is a
// matrix, not a quaternion: it grows by different amounts in different directions.
//
// The derivative of a point's orbit is a matrix of three columns. The distance estimate divides by
// its Frobenius norm, the root of the sum of all squares, which is never less than the growth in any
// one direction. Measured on 20 maps, 400 rays each, against the set after 60 iterations: no step
// went past the surface. With the growth of |z| alone up to 1.5 % of the rays did, with the numerical
// Jacobian up to 4 %, and that one took about twice as many steps.
//
// Prior art. Differentiating along with the orbit, one derivative per axis, is forward automatic
// differentiation; for distance-estimated 3D fractals it is Mikael Hvidtfeldt Christensen's
// "Distance Estimated 3D Fractals (VII): Dual Numbers" (Syntopia, 2011), which divides by the growth
// of |z|. The estimate |z|·ln|z| / (2·|dz|) is Hubbard and Douady's, for quaternions Hart, Sandin and
// Kauffman's (1989). See Docs/Resources-Bibliography.md. The norm and the checks below are FF's own.
//
// Taken: + − * and / by a number, whole powers, qmul, qconj, qpow, qvec, vec as a summand,
// norm, components (z.x), let, chains, sliders and t. Everything else is no polynomial: the
// caller keeps the numerical Jacobian.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;

using FracturingFog.Models;

namespace FracturingFog.Calculators;

/// <summary>One iteration of a quaternion polynomial with its derivative: z and its change along the
/// picture's x, y and z. <paramref name="dc"/> is 1 when c is the point (its change along each axis is
/// that axis) and 0 when c is fixed. <paramref name="p"/> = the sliders, then t.</summary>
public delegate void QuatPolynomialStep(ref Quat z, ref Quat dx, ref Quat dy, ref Quat dz, Quat c, double dc, double[] p);

/// <summary>How a map leaves for infinity with the present sliders. The potential of a point far out is
/// ln|z| + <paramref name="Gain"/>, and one step of the map multiplies it by <paramref name="Degree"/>.
/// From <paramref name="Level"/> on every point leaves.</summary>
public readonly record struct QuatEscape(double Gain, double Level, int Degree);

public sealed class UserBulbQuatPolynomial
{
    /// <summary>The highest power taken. Above it the numbers leave double range within the bailout.</summary>
    public const int MaxPower = 32;

    private enum Op : byte
    {
        // Quaternion results.
        Z, C, Dz, Dc, Const, Add, Sub, Neg, Mul, Scale, Conj, Make, JetValue, JetDerivative,
        // The power's own state.
        Jet,
        // Real results.
        RConst, RParam, RAdd, RSub, RNeg, RMul, RDiv, RPart, RDot,
    }

    private readonly record struct Node(Op Op, int A = -1, int B = -1, int C = -1, int D = -1, int N = 0, double V = 0, Quat Q = default)
    {
        public bool IsReal => Op >= Op.RConst;
    }

    // ── From the equation ─────────────────────────────────────────────────────

    private enum Kind : byte { Real, Vec, Quat }
    private readonly record struct Val(int Id, Kind K);

    private sealed class NotPolynomial(string what) : Exception(what);

    private readonly List<Node> _nodes = new();
    private readonly Dictionary<Node, int> _index = new();
    private readonly int[] _out = new int[4];   // z and its three derivatives

    private UserBulbQuatPolynomial() { }

    /// <summary>The map of one equation, or null with what is no polynomial in <paramref name="why"/>.</summary>
    public static UserBulbQuatPolynomial? TryCreate(SandboxBulbExpression e, out string? why)
        => TryCreate([e.Root], [], e.ExtraScalarSlots, out why);

    /// <summary>The map of a chain: each step reads the results before it, the last one is the new z.</summary>
    public static UserBulbQuatPolynomial? TryCreate(SandboxBulbChain chain, out string? why)
        => TryCreate(chain.StepRoots, chain.StepOutputSlots, chain.ExtraScalarSlots, out why);

    private static UserBulbQuatPolynomial? TryCreate(IReadOnlyList<Sbx3Node> roots, IReadOnlyList<int> outputs, IReadOnlyList<int> extras, out string? why)
    {
        why = null;
        var p = new UserBulbQuatPolynomial();
        try
        {
            var slots = new Dictionary<int, Val>
            {
                [SandboxBulbExpression.SlotZ] = new(p.Put(new Node(Op.Z)), Kind.Quat),
                [SandboxBulbExpression.SlotC] = new(p.Put(new Node(Op.C)), Kind.Quat),
            };
            for (int i = 0; i < extras.Count; i++) if (extras[i] >= 0) slots[extras[i]] = new(p.Put(new Node(Op.RParam, N: i)), Kind.Real);
            Val last = default;
            for (int i = 0; i < roots.Count; i++)
            {
                last = p.Read(roots[i], slots);
                if (i < outputs.Count) slots[outputs[i]] = last;
            }
            int value = p.AsQuat(last);
            p._out[0] = value;
            for (int axis = 0; axis < 3; axis++) p._out[axis + 1] = p.Derivative(value, axis);
            return p;
        }
        catch (NotPolynomial e) { why = e.Message; return null; }
    }

    private int Put(Node n)
    {
        if (_index.TryGetValue(n, out int i)) return i;
        _nodes.Add(n);
        return _index[n] = _nodes.Count - 1;
    }

    private Val Real(double v) => new(Put(new Node(Op.RConst, V: v)), Kind.Real);
    private bool IsConst(int id, out double v) { v = _nodes[id].V; return _nodes[id].Op == Op.RConst; }

    private Val Read(Sbx3Node node, Dictionary<int, Val> slots)
    {
        switch (node)
        {
            case Sbx3Const k:
                return k.V.Kind == SbxKind.Real ? Real(k.V.X)
                    : new(Put(new Node(Op.Const, Q: new Quat(k.V.IsQuat ? k.V.W : 0, k.V.X, k.V.Y, k.V.Z))), k.V.IsQuat ? Kind.Quat : Kind.Vec);
            case Sbx3Slot s:
                return slots.TryGetValue(s.Slot, out var v) ? v : throw new NotPolynomial("the iteration number");
            case Sbx3Let l:
                slots[l.Slot] = Read(l.Value, slots);   // a slot of its own for every let
                return Read(l.Body, slots);
            case Sbx3Unary { Op: '-' } u:
            {
                var a = Read(u.A, slots);
                if (a.K == Kind.Real && IsConst(a.Id, out double c)) return Real(-c);
                return new(Put(new Node(a.K == Kind.Real ? Op.RNeg : Op.Neg, a.Id)), a.K);
            }
            case Sbx3Binary { Op: "+" or "-" } b:
                return AddSub(Read(b.A, slots), Read(b.B, slots), b.Op == "-");
            case Sbx3Binary { Op: "*" } b:
                return Mul(Read(b.A, slots), Read(b.B, slots));
            case Sbx3Binary { Op: "/" } b:
            {
                Val a = Read(b.A, slots), d = Read(b.B, slots);
                if (d.K != Kind.Real || Moves(d.Id)) throw new NotPolynomial("a division by something other than a number");
                if (a.K != Kind.Real) return new(Put(new Node(Op.Scale, a.Id, Put(new Node(Op.RDiv, Real(1.0).Id, d.Id)))), a.K);
                return IsConst(a.Id, out double x) && IsConst(d.Id, out double y) ? Real(x / y) : new(Put(new Node(Op.RDiv, a.Id, d.Id)), Kind.Real);
            }
            case Sbx3Binary { Op: "^" } b:
                return Power(Read(b.A, slots), Read(b.B, slots));
            case Sbx3Member m:
            {
                var a = Read(m.Target, slots);
                if (a.K == Kind.Real) return m.Axis == 'w' ? Real(0) : a;      // as the interpreter reads it
                if (a.K == Kind.Vec && m.Axis == 'w') return Real(0);
                return new(Put(new Node(Op.RPart, a.Id, N: "wxyz".IndexOf(m.Axis))), Kind.Real);
            }
            case Sbx3Call c:
                return Call(c, slots);
            case Sbx3Ternary:
                throw new NotPolynomial("a condition");
            default:
                throw new NotPolynomial("a comparison");
        }
    }

    private Val Call(Sbx3Call c, Dictionary<int, Val> slots)
    {
        Val Arg(int i) => Read(c.Args[i], slots);
        int RealArg(int i) => Arg(i) is { K: Kind.Real } r ? r.Id : throw new NotPolynomial($"the length of a vector in '{c.Name}'");
        switch (c.Name)
        {
            case "qmul": return Mul(new(AsQuat(Arg(0)), Kind.Quat), new(AsQuat(Arg(1)), Kind.Quat));
            case "qconj": return new(Put(new Node(Op.Conj, AsQuat(Arg(0)))), Kind.Quat);
            case "qpow": return Power(new(AsQuat(Arg(0)), Kind.Quat), Arg(1));
            case "pow": return Power(Arg(0), Arg(1));
            case "qvec": return new(Put(new Node(Op.Make, RealArg(3), RealArg(0), RealArg(1), RealArg(2))), Kind.Quat);
            case "vec": return new(Put(new Node(Op.Make, Real(0).Id, RealArg(0), RealArg(1), RealArg(2))), Kind.Vec);
            case "norm":
            {
                var a = Arg(0);
                return a.K == Kind.Real ? Mul(a, a) : new(Put(new Node(Op.RDot, a.Id, a.Id)), Kind.Real);
            }
            default: throw new NotPolynomial($"'{c.Name}'");
        }
    }

    // SbxVal3.Add / Sub: beside a vector or quaternion a number is (r, 0, 0).
    private Val AddSub(Val a, Val b, bool sub)
    {
        if (a.K == Kind.Real && b.K == Kind.Real)
            return IsConst(a.Id, out double x) && IsConst(b.Id, out double y) ? Real(sub ? x - y : x + y)
                : new(Put(new Node(sub ? Op.RSub : Op.RAdd, a.Id, b.Id)), Kind.Real);
        int Wide(Val v) => v.K != Kind.Real ? v.Id : Put(new Node(Op.Make, Real(0).Id, v.Id, Real(0).Id, Real(0).Id));
        return new(Put(new Node(sub ? Op.Sub : Op.Add, Wide(a), Wide(b))), a.K == Kind.Quat || b.K == Kind.Quat ? Kind.Quat : Kind.Vec);
    }

    private Val Mul(Val a, Val b)
    {
        if (a.K == Kind.Real && b.K == Kind.Real)
            return IsConst(a.Id, out double x) && IsConst(b.Id, out double y) ? Real(x * y) : new(Put(new Node(Op.RMul, a.Id, b.Id)), Kind.Real);
        if (a.K == Kind.Real) return new(Put(new Node(Op.Scale, b.Id, a.Id)), b.K);
        if (b.K == Kind.Real) return new(Put(new Node(Op.Scale, a.Id, b.Id)), a.K);
        if (a.K != Kind.Quat || b.K != Kind.Quat) throw new NotPolynomial("a product with a vector");
        // z*z and z*z*z are powers.
        var (pa, na) = AsPower(a.Id);
        var (pb, nb) = AsPower(b.Id);
        if (pa == pb && na + nb <= MaxPower) return new(PowerOf(pa, na + nb), Kind.Quat);
        return new(Put(new Node(Op.Mul, a.Id, b.Id)), Kind.Quat);
    }

    private (int Base, int N) AsPower(int id)
        => _nodes[id] is { Op: Op.JetValue } v ? (v.B, _nodes[v.A].N) : (id, 1);

    private int PowerOf(int q, int n) => n == 1 ? q : Put(new Node(Op.JetValue, Put(new Node(Op.Jet, q, N: n)), q));

    private Val Power(Val a, Val e)
    {
        if (e.K != Kind.Real || !IsConst(e.Id, out double x) || x != Math.Floor(x) || x < 0 || x > MaxPower)
            throw new NotPolynomial($"a power that is not a whole number from 0 to {MaxPower}");
        int n = (int)x;
        if (a.K == Kind.Vec) throw new NotPolynomial("a triplex power");
        if (a.K == Kind.Quat)
        {
            if (n == 0) return new(Put(new Node(Op.Const, Q: Quat.Identity)), Kind.Quat);
            var (q, m) = AsPower(a.Id);
            return new(m * n <= MaxPower ? PowerOf(q, m * n) : PowerOf(a.Id, n), Kind.Quat);
        }
        var r = Real(1.0);
        for (int i = 0; i < n; i++) r = i == 0 ? a : Mul(r, a);
        return r;
    }

    // SbxVal3.AsQuat: as a factor a number is (r; 0, 0, 0).
    private int AsQuat(Val v) => v.K != Kind.Real ? v.Id : Put(new Node(Op.Make, v.Id, Real(0).Id, Real(0).Id, Real(0).Id));

    // ── The derivative ────────────────────────────────────────────────────────

    private readonly Dictionary<int, bool> _moves = new();

    private bool Moves(int id)
    {
        if (_moves.TryGetValue(id, out bool m)) return m;
        var n = _nodes[id];
        m = n.Op is Op.Z or Op.C || (n.A >= 0 && Moves(n.A)) || (n.B >= 0 && Moves(n.B)) || (n.C >= 0 && Moves(n.C)) || (n.D >= 0 && Moves(n.D));
        return _moves[id] = m;
    }

    private readonly Dictionary<(int, int), int> _derivatives = new();

    /// <summary>The change of a result along one axis; −1 = none.</summary>
    private int Derivative(int id, int axis)
    {
        if (!Moves(id)) return -1;
        if (_derivatives.TryGetValue((id, axis), out int known)) return known;
        var n = _nodes[id];
        int D(int of) => of < 0 ? -1 : Derivative(of, axis);
        int d = n.Op switch
        {
            Op.Z => Put(new Node(Op.Dz, N: axis)),
            Op.C => Put(new Node(Op.Dc, N: axis)),
            Op.Add or Op.RAdd => Sum(D(n.A), D(n.B), n.IsReal),
            Op.Sub or Op.RSub => Difference(D(n.A), D(n.B), n.IsReal),
            Op.Neg or Op.Conj or Op.RNeg or Op.RPart => Put(n with { A = D(n.A) }),
            Op.Mul or Op.Scale or Op.RMul => Sum(With(n, D(n.A), n.B), With(n, n.A, D(n.B)), n.IsReal),
            Op.RDiv => Put(n with { A = D(n.A) }),
            Op.RDot => n.A == n.B ? Put(new Node(Op.RMul, Real(2).Id, Put(new Node(Op.RDot, n.A, D(n.A))))) : Sum(With(n, D(n.A), n.B), With(n, n.A, D(n.B)), true),
            Op.Make => Put(new Node(Op.Make, OrZero(D(n.A)), OrZero(D(n.B)), OrZero(D(n.C)), OrZero(D(n.D)))),
            Op.JetValue => Put(new Node(Op.JetDerivative, n.A, n.B, D(n.B))),
            _ => throw new InvalidOperationException(n.Op.ToString()),
        };
        return _derivatives[(id, axis)] = d;
    }

    private int With(Node n, int a, int b) => a < 0 || b < 0 ? -1 : Put(n with { A = a, B = b });
    private int OrZero(int id) => id < 0 ? Real(0).Id : id;
    private int Sum(int a, int b, bool real) => a < 0 ? b : b < 0 ? a : Put(new Node(real ? Op.RAdd : Op.Add, a, b));
    private int Difference(int a, int b, bool real)
        => b < 0 ? a : a < 0 ? Put(new Node(real ? Op.RNeg : Op.Neg, b)) : Put(new Node(real ? Op.RSub : Op.Sub, a, b));

    /// <summary>The operations that lead to the four results, in order.</summary>
    private List<int> Live()
    {
        var used = new HashSet<int>();
        void Visit(int id)
        {
            if (id < 0 || !used.Add(id)) return;
            var n = _nodes[id];
            Visit(n.A); Visit(n.B); Visit(n.C); Visit(n.D);
        }
        foreach (int id in _out) Visit(id);
        var order = new List<int>(used);
        order.Sort();   // an operation only reads earlier ones
        return order;
    }

    // ── CPU ───────────────────────────────────────────────────────────────────

    private QuatPolynomialStep? _step;

    /// <summary>One iteration, compiled.</summary>
    public QuatPolynomialStep Step => _step ??= Compile();

    private QuatPolynomialStep Compile()
    {
        var quatRef = typeof(Quat).MakeByRefType();
        var z = Expression.Parameter(quatRef, "z");
        var d = new[] { Expression.Parameter(quatRef, "dx"), Expression.Parameter(quatRef, "dy"), Expression.Parameter(quatRef, "dz") };
        var c = Expression.Parameter(typeof(Quat), "c");
        var dc = Expression.Parameter(typeof(double), "dc");
        var p = Expression.Parameter(typeof(double[]), "p");
        var var = new Dictionary<int, ParameterExpression>();
        var body = new List<Expression>();
        Expression Q(double w, Expression x, Expression y, Expression v) => Expression.New(s_newQuat, Expression.Constant(w), x, y, v);
        var zero = Expression.Constant(0.0);
        foreach (int id in Live())
        {
            var n = _nodes[id];
            Expression A() => var[n.A];
            Expression B() => var[n.B];
            Expression e = n.Op switch
            {
                Op.Z => z,
                Op.C => c,
                Op.Dz => d[n.N],
                Op.Dc => Q(0, n.N == 0 ? dc : zero, n.N == 1 ? dc : zero, n.N == 2 ? dc : zero),
                Op.Const => Q(n.Q.W, Expression.Constant(n.Q.X), Expression.Constant(n.Q.Y), Expression.Constant(n.Q.Z)),
                Op.Add or Op.RAdd => Expression.Add(A(), B()),
                Op.Sub or Op.RSub => Expression.Subtract(A(), B()),
                Op.Neg or Op.RNeg => Expression.Negate(A()),
                Op.Mul or Op.Scale or Op.RMul => Expression.Multiply(A(), B()),
                Op.RDiv => Expression.Divide(A(), B()),
                Op.Conj => Expression.Call(A(), nameof(Quat.Conjugate), null),
                Op.Make => Expression.New(s_newQuat, A(), B(), var[n.C], var[n.D]),
                Op.Jet => Expression.Call(typeof(QuatPowerJet), nameof(QuatPowerJet.Of), null, A(), Expression.Constant(n.N)),
                Op.JetValue => Expression.Call(A(), nameof(QuatPowerJet.Value), null, B()),
                Op.JetDerivative => Expression.Call(A(), nameof(QuatPowerJet.Derivative), null, B(), var[n.C]),
                Op.RConst => Expression.Constant(n.V),
                Op.RParam => Expression.ArrayIndex(p, Expression.Constant(n.N)),
                Op.RPart => Expression.Property(A(), Part(n.N)),
                Op.RDot => Expression.Call(typeof(Quat), nameof(Quat.Dot), null, A(), B()),
                _ => throw new InvalidOperationException(n.Op.ToString()),
            };
            body.Add(Expression.Assign(var[id] = Expression.Variable(e.Type, "v" + id), e));
        }
        for (int i = 0; i < 4; i++)
            body.Add(Expression.Assign(i == 0 ? z : d[i - 1], _out[i] < 0 ? Q(0, zero, zero, zero) : var[_out[i]]));
        return Expression.Lambda<QuatPolynomialStep>(Expression.Block(typeof(void), var.Values, body), z, d[0], d[1], d[2], c, dc, p).Compile();
    }

    private static readonly System.Reflection.ConstructorInfo s_newQuat =
        typeof(Quat).GetConstructor([typeof(double), typeof(double), typeof(double), typeof(double)])!;

    private static string Part(int n) => n switch { 0 => "W", 1 => "X", 2 => "Y", _ => "Z" };

    // ── The distance ──────────────────────────────────────────────────────────

    private const int Directions = 48;

    // Evenly spread unit quaternions: two circles, their sizes and angles by the plastic number's steps.
    private static Quat Direction(int i)
    {
        double u = (i + 0.5) / Directions, a = 2 * Math.PI * (i * 0.7548776662466927 % 1.0), b = 2 * Math.PI * (i * 0.5698402909980532 % 1.0);
        double r = Math.Sqrt(1 - u), s = Math.Sqrt(u);
        return new Quat(r * Math.Cos(a), r * Math.Sin(a), s * Math.Cos(b), s * Math.Sin(b));
    }

    /// <summary>The map's growth for large |z|, measured. False when the estimate would be wrong: the map
    /// grows no faster than linearly, or by different powers in different directions, its leading term
    /// depends on the point, or points beyond the bailout need not leave.</summary>
    /// <param name="c">The constant in Julia mode; null when c is the point.</param>
    /// <param name="cMax">How far out the point can lie then.</param>
    public bool TryEscape(double[] p, Quat? c, double cMax, double bailout, out QuatEscape escape)
    {
        escape = default;
        Quat Next(Quat z, Quat at)
        {
            Quat a = default, b = default, d = default;
            Step(ref z, ref a, ref b, ref d, at, 0, p);
            return z;
        }
        // |next z| from a point at this radius. A free c is put where it holds the point back most.
        double Size(double radius, int i, double cSize)
        {
            Quat z = Direction(i) * radius;
            if (c is { } fixedC) return Next(z, fixedC).Length;
            Quat free = Next(z, Quat.Zero);
            return cSize == 0 ? free.Length : Next(z, free * (-cSize / Math.Max(free.Length, 1e-300))).Length;
        }

        // The direction in which the leading term is smallest decides. For z² − |z|²·i it vanishes in one,
        // and orbits stay near there however far out they start: the gain below is then too low for any
        // bailout. From the three lowest directions tried, downhill to the lowest.
        double Lowest(double radius)
        {
            Span<int> best = [0, 0, 0];
            Span<double> size = [double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity];
            for (int i = 0; i < Directions; i++)
            {
                double s = Next(Direction(i) * radius, c ?? Quat.Zero).Length;
                int at = s < size[0] ? 0 : s < size[1] ? 1 : s < size[2] ? 2 : 3;
                for (int k = 2; k > at; k--) (best[k], size[k]) = (best[k - 1], size[k - 1]);
                if (at < 3) (best[at], size[at]) = (i, s);
            }
            double low = double.PositiveInfinity;
            for (int k = 0; k < 3; k++)
            {
                Quat u = Direction(best[k]);
                double here = size[k];
                for (double h = 0.3; h > 1e-3;)
                {
                    bool lower = false;
                    for (int axis = 0; axis < 8; axis++)
                    {
                        double by = (axis & 1) == 0 ? h : -h;
                        var v = u + new Quat(axis < 2 ? by : 0, axis is 2 or 3 ? by : 0, axis is 4 or 5 ? by : 0, axis > 5 ? by : 0);
                        v *= 1 / v.Length;
                        double s = Next(v * radius, c ?? Quat.Zero).Length;
                        if (s < here) { here = s; u = v; lower = true; }
                    }
                    if (!lower) h *= 0.5;
                }
                low = Math.Min(low, here);
            }
            return low;
        }

        const double Far = 1e4;
        const double Leaving = 1.25;   // the directions tried can miss the worst one by a little
        int degree = 0;
        for (int i = 0; i < Directions; i++)
        {
            double near = Size(Far, i, 0), grow = Math.Log(Size(3 * Far, i, 0) / near) / Math.Log(3);
            int whole = (int)Math.Round(grow);
            if (!(Math.Abs(grow - whole) < 0.02) || whole < 2 || (i > 0 && whole != degree)) return false;
            degree = whole;
            if (c is null && !(Math.Abs(Size(Far, i, 1) / near - 1) < 0.01)) return false;
        }
        double lead = Lowest(Far) / Math.Pow(Far, degree);

        // ln|z| + ln(a)/(n − 1) is the potential where the leading term a·z^n rules. Nearer the bailout
        // the lower terms take some away: one step of the map tells how much.
        double far = Math.Log(lead) / (degree - 1), gain = far;
        foreach (double times in (ReadOnlySpan<double>)[1, 1.25, 1.5, 2, 3, 5, 10])
            for (int i = 0; i < Directions; i++)
            {
                double r = times * bailout, next = Size(r, i, cMax);
                if (!(next >= Leaving * r) || !(next < 1e140)) return false;
                gain = Math.Min(gain, (Math.Log(next) + far) / degree - Math.Log(r));
            }
        if (!(Math.Log(bailout) + gain > 0.1)) return false;

        double radius = bailout;
        for (bool leaves = true; leaves && radius > 1e-3;)
        {
            double r = radius * 0.9;
            for (int i = 0; i < Directions && leaves; i++) leaves = Size(r, i, cMax) >= Leaving * r;
            if (leaves) radius = r;
        }
        escape = new QuatEscape(gain, Math.Max(0.05, Math.Log(radius) + gain), degree);
        return true;
    }

    /// <summary>The distance from a point of the picture to the set of a finite number of iterations: the
    /// points whose potential after the last one is below the level. That set is a little larger than
    /// the limit set, and a distance to the limit set would let a ray's last step end inside it, where
    /// there is no normal. 0 inside.</summary>
    /// <param name="skin">Added to the distance, so that the value still falls on the way through the
    /// surface: half of what the picture takes for a hit, or 0 for a mesh.</param>
    public double Distance(in QuatEscape escape, double sliceW, double x, double y, double zz, int iterations, double bailout, double skin,
        bool julia, Quat jc, double[] p)
    {
        var point = new Quat(sliceW, x, y, zz);
        Quat z = julia ? point : default, c = julia ? jc : point;
        double one = julia ? 1.0 : 0.0;
        Quat dx = new(0, one, 0, 0), dy = new(0, 0, one, 0), dz = new(0, 0, 0, one);
        double bail2 = bailout * bailout, r2 = 0;
        int n = 0;
        var step = Step;
        while (n < iterations)
        {
            step(ref z, ref dx, ref dy, ref dz, c, 1.0 - one, p);
            n++;
            r2 = z.LengthSquared;
            if (!(r2 <= bail2)) break;
        }
        // The level, seen from the iteration at which the orbit left.
        double level = escape.Level * Math.Pow(escape.Degree, n - iterations);
        double r = Math.Sqrt(r2), growth = Math.Sqrt(dx.LengthSquared + dy.LengthSquared + dz.LengthSquared);
        double d = 0.5 * r * (Math.Log(r) + escape.Gain - level) / growth + skin;
        return d > 0 && d < double.PositiveInfinity ? d : 0.0;
    }

    // ── GPU ───────────────────────────────────────────────────────────────────

    /// <summary>The same iteration as C# statements over Quat z, dx, dy, dz, c, double dc and the view
    /// __p, for the kernel source.</summary>
    public string StepSource(string indent)
    {
        var sb = new StringBuilder();
        static string R(double v) => double.IsFinite(v) ? v.ToString("R", CultureInfo.InvariantCulture) + "d" : v > 0 ? "double.PositiveInfinity" : v < 0 ? "double.NegativeInfinity" : "double.NaN";
        foreach (int id in Live())
        {
            var n = _nodes[id];
            string a = "v" + n.A, b = "v" + n.B;
            string e = n.Op switch
            {
                Op.Z => "z",
                Op.C => "c",
                Op.Dz => n.N == 0 ? "dx" : n.N == 1 ? "dy" : "dz",
                Op.Dc => n.N == 0 ? "new Quat(0.0, dc, 0.0, 0.0)" : n.N == 1 ? "new Quat(0.0, 0.0, dc, 0.0)" : "new Quat(0.0, 0.0, 0.0, dc)",
                Op.Const => $"new Quat({R(n.Q.W)}, {R(n.Q.X)}, {R(n.Q.Y)}, {R(n.Q.Z)})",
                Op.Add or Op.RAdd => $"{a} + {b}",
                Op.Sub or Op.RSub => $"{a} - {b}",
                Op.Neg or Op.RNeg => $"-{a}",
                Op.Mul or Op.Scale or Op.RMul => $"{a} * {b}",
                Op.RDiv => $"{a} / {b}",
                Op.Conj => $"{a}.Conjugate()",
                Op.Make => $"new Quat({a}, {b}, v{n.C}, v{n.D})",
                Op.Jet => $"QuatPowerJet.Of({a}, {n.N})",
                Op.JetValue => $"{a}.Value({b})",
                Op.JetDerivative => $"{a}.Derivative({b}, v{n.C})",
                Op.RConst => R(n.V),
                Op.RParam => $"__p[{n.N}]",
                Op.RPart => $"{a}.{Part(n.N)}",
                Op.RDot => $"Quat.Dot({a}, {b})",
                _ => throw new InvalidOperationException(n.Op.ToString()),
            };
            sb.Append(indent).Append(n.IsReal ? "double" : n.Op == Op.Jet ? "QuatPowerJet" : "Quat").Append(" v").Append(id).Append(" = ").Append(e).AppendLine(";");
        }
        string[] names = ["z", "dx", "dy", "dz"];
        for (int i = 0; i < 4; i++)
            sb.Append(indent).Append(names[i]).Append(" = ").Append(_out[i] < 0 ? "new Quat(0.0, 0.0, 0.0, 0.0)" : "v" + _out[i]).AppendLine(";");
        return sb.ToString();
    }
}
