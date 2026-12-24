// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LyapunovSpectrum.cs (#2234, dynamical systems epic #2233, O1)
//
// More than one tangent vector beside the orbit. ChaosIndicators.cs (#2149) carries one vector v' = J(y) v and
// reads its growth. This file adds columns to it, on the same right-hand side (TangentFields.cs) and the
// same Runge-Kutta stages, for two measurements:
//
//   • The Lyapunov spectrum λ1, λ2, ...: one vector per exponent, brought back to an orthonormal set
//     after every step, so that column k reads the growth the first k − 1 do not explain. λk = (sum of the
//     logs of its lengths before rescaling) / T. This is the method of Benettin, Galgani, Giorgilli &
//     Strelcyn (Meccanica 15, 1980); see also Skokos 2010 (arXiv:0811.0882). Column 1 IS #2149's vector,
//     so λ1 is that file's FTLE, bit for bit. The sum of all of them is the mean of the divergence tr J
//     along the orbit (Liouville's formula), and for a Hamiltonian flow λk = −λ(n+1−k) in the limit: the
//     tests hold both.
//   • The FTLE of the launch plane: the largest stretching over every direction in which a launch can be
//     moved, ln(σ1) / T with σ1 the largest singular value of the flow map's gradient (Shadden, Lekien &
//     Marsden, Physica D 212, 2005; Haller 2015). Its ridges are the candidates for the Lagrangian coherent
//     structures. Two columns start as the derivative of the launch state in the two launch variables.
//     They are kept orthonormal too, and the triangular factors R are multiplied up, since
//     (gradient) = Q R and Q does not change singular values. Left alone, both columns would turn into the
//     fastest direction and their difference be lost to rounding.
//
// FF's own choices:
//   • Gram-Schmidt (modified) after EVERY accepted step rather than now and then: it costs less than one
//     evaluation of J v, and it leaves no period to tune.
//   • The columns take no part in the error control (as in #2149): orbit, steps, fate and final state
//     are the plain trace's. The stored last stage of each column goes through the same column operations
//     as the column, since J is linear.
//   • The exponents are finite-time values in the order the columns have them. They are not sorted.
//   • The starting set is #2149's vector, then the coordinate directions, each orthogonal to the ones
//     before. Components without a tangent of their own are left out, and a family's constraint is applied
//     (Mixmaster), so a system has as many exponents as it has free directions.
//   • The derivative of the launch state is a fourth-order central difference of the launch function (it may
//     hold an energy solve). The step shrinks until the second- and fourth-order values agree.
//   • A launch may set constants of the motion too (Magnetised Black Hole: ℰ and ℓ). Their tangents go along
//     with the column, but are no part of its length, which is the length in the state.

using System;

using FracturingFog.Interefaces;

namespace FracturingFog.Scattering;

/// <summary>#2234 — a family's launch as a function of the view point, for its derivative.</summary>
public interface ILaunchMap
{
    /// <summary>The launch state at (a, b), then the launch's own constants (if the family has them); false
    /// where (a, b) is not a launch.</summary>
    bool Launch(double a, double b, Span<double> s);
}

/// <summary>#2234 — the tangent columns beside <see cref="ChaosTrace"/>'s own vector (file header).</summary>
internal sealed class TangentFrame
{
    private const int MaxN = ScatteringIntegrator.MaxDimension, MaxConstants = 4;
    /// <summary>Most columns: every exponent after the first, and the two of the launch plane.</summary>
    public const int MaxColumns = MaxN + 1;

    private int _n, _spectrum, _plane, _constants;
    private readonly double[] _w = new double[MaxColumns * MaxN];
    private readonly double[] _log = new double[MaxN];
    private readonly double[] _c = new double[2 * MaxConstants];
    private double _r00, _r01, _r11, _rLog;
    private TangentField? _planeField;
    private double[] _vars = Array.Empty<double>(), _out = Array.Empty<double>();

    public int Columns => _spectrum + _plane;
    public int SpectrumColumns => _spectrum;
    /// <summary>The columns, n values each: the spectrum's, then the launch plane's.</summary>
    public Span<double> W => _w.AsSpan(0, Columns * _n);

    public void Clear() { _n = _spectrum = _plane = _constants = 0; }

    /// <summary>The spectrum's columns for a trace whose first vector is <paramref name="v"/> (length 1).</summary>
    public void Begin(TangentField field, ReadOnlySpan<double> y, ReadOnlySpan<double> v, int exponents)
    {
        _n = field.Dimension; _spectrum = _plane = _constants = 0;
        Span<double> none = default;
        for (int k = 0; k < _n && _spectrum < Math.Min(exponents, MaxN) - 1; k++)
        {
            if (field.Model.TangentVariable[k] < 0) continue;
            var c = _w.AsSpan(_spectrum * _n, _n);
            c.Clear(); c[k] = 1;
            field.Model.Constrain?.Invoke(y, c);
            double full = Length(c);
            for (int pass = 0; pass < 2; pass++)   // twice: the last directions keep little of themselves
            {
                Project(c, none, v, none);
                for (int i = 0; i < _spectrum; i++) Project(c, none, _w.AsSpan(i * _n, _n), none);
            }
            double r = Length(c);
            if (!(r > 1e-6 * full)) continue;   // nothing new: the constraint or the first vector took it
            Scale(c, 1 / r);
            _log[_spectrum++] = 0;
        }
    }

    /// <summary>The launch plane's two columns at view point (a, b). <paramref name="field"/>: the equations with the
    /// launch's constants as further tangents, or null when the launch sets none.</summary>
    public void BeginPlane(ILaunchMap launch, double a, double b, TangentField basis, TangentField? field)
    {
        _planeField = field;
        _constants = field?.Model.ConstantVariables.Length ?? 0;
        _plane = 2;
        _r00 = _r11 = 1; _r01 = 0; _rLog = 0;
        Span<double> d = stackalloc double[MaxN + MaxConstants];
        int m = _n + _constants;
        for (int col = 0; col < 2; col++)
        {
            var c = Plane(col);
            if (!LaunchDerivative(launch, a, b, col, d[..m])) { Fail(); return; }
            for (int k = 0; k < _n; k++) c[k] = basis.Model.TangentVariable[k] < 0 ? 0 : d[k];
            for (int k = 0; k < _constants; k++) _c[col * MaxConstants + k] = d[_n + k];
        }
        if (field != null)
        {
            if (!launch.Launch(a, b, d)) { Fail(); return; }
            if (_vars.Length < field.Constants.Length) _vars = new double[Math.Max(64, field.Constants.Length)];
            if (_out.Length < _n) _out = new double[32];
            Array.Copy(field.Constants, _vars, field.Constants.Length);
            for (int k = 0; k < _constants; k++) _vars[field.Model.ConstantVariables[k]] = d[_n + k];
        }
        FoldPlane(default, start: true);
    }

    private void Fail() { _r00 = _r01 = _r11 = double.NaN; Plane(0).Clear(); Plane(1).Clear(); }

    private Span<double> Plane(int col) => _w.AsSpan((_spectrum + col) * _n, _n);

    /// <summary>d(launch state) / d(a or b) by central differences (file header).</summary>
    internal static bool LaunchDerivative(ILaunchMap launch, double a, double b, int which, Span<double> d)
    {
        int m = d.Length;
        Span<double> p1 = stackalloc double[MaxN + MaxConstants], m1 = stackalloc double[MaxN + MaxConstants],
                     p2 = stackalloc double[MaxN + MaxConstants], m2 = stackalloc double[MaxN + MaxConstants],
                     t = stackalloc double[MaxN + MaxConstants];   // outside the loop: a stackalloc is only given back on return
        double x = which == 0 ? a : b, size = Math.Max(1.0, Math.ScaleB(1.0, Math.ILogB(Math.Max(Math.Abs(x), 1e-300))));
        bool any = false;
        for (int e = 10; e <= 30; e += 5)
        {
            double h = Math.ScaleB(size, -e);
            if (!At(x + h, p1) || !At(x - h, m1) || !At(x + 2 * h, p2) || !At(x - 2 * h, m2)) continue;
            double worst = 0, big = 0;
            bool finite = true;
            for (int k = 0; k < m; k++)
            {
                double two = (p1[k] - m1[k]) / (2 * h);
                t[k] = (8 * (p1[k] - m1[k]) - (p2[k] - m2[k])) / (12 * h);
                finite &= double.IsFinite(t[k]);
                worst = Math.Max(worst, Math.Abs(t[k] - two));
                big = Math.Max(big, Math.Abs(t[k]));
            }
            if (!finite) continue;
            t[..m].CopyTo(d);
            any = true;
            if (worst <= 1e-5 * big) break;
        }
        return any;

        bool At(double v, Span<double> s) => which == 0 ? launch.Launch(v, b, s) : launch.Launch(a, v, s);
    }

    /// <summary>dw = J(y) w for every column.</summary>
    public void Apply(ChaosTrace chaos, ReadOnlySpan<double> y, ReadOnlySpan<double> w, Span<double> dw, double t = 0)
    {
        int n = _n, own = _planeField == null ? Columns : _spectrum;
        for (int j = 0; j < own; j++) chaos.Apply(y, w.Slice(j * n, n), dw.Slice(j * n, n), t);
        if (_planeField == null) return;
        var m = _planeField.Model;
        for (int col = 0; col < _plane; col++)
        {
            int at = (_spectrum + col) * n;
            for (int k = 0; k < n; k++)
            {
                _vars[m.StateVariable[k]] = y[k];
                if (m.TangentVariable[k] >= 0) _vars[m.TangentVariable[k]] = w[at + k];
            }
            for (int k = 0; k < _constants; k++) _vars[m.ConstantTangents[k]] = _c[col * MaxConstants + k];
            m.Function.Evaluate(_vars, _out);
            for (int k = 0; k < n; k++) dw[at + k] = _out[k];
        }
    }

    /// <summary>After a step: the columns <paramref name="w"/> (and their stored derivatives <paramref name="dw"/>, empty for
    /// a map) become orthonormal again, and their lengths join the sums. <paramref name="v"/>, <paramref name="dv"/>: the
    /// first vector, already rescaled; all 0 = the trace is frozen, and so are the columns.</summary>
    public void Fold(ReadOnlySpan<double> v, ReadOnlySpan<double> dv, Span<double> w, Span<double> dw)
    {
        int n = _n;
        if (!(Length(v) > 0)) { w.Clear(); dw.Clear(); return; }
        for (int j = 0; j < _spectrum; j++)
        {
            var c = w.Slice(j * n, n);
            var dc = dw.IsEmpty ? dw : dw.Slice(j * n, n);
            if (!double.IsFinite(_log[j])) { c.Clear(); dc.Clear(); continue; }
            double before = Length(c);
            Project(c, dc, v, dv);
            for (int i = 0; i < j; i++) Project(c, dc, w.Slice(i * n, n), dw.IsEmpty ? dw : dw.Slice(i * n, n));
            double r = Length(c);
            // What the projections leave of a direction the others explain is rounding: a map that folds the
            // direction away has the exponent -infinity there, and keeps it.
            if (r <= 1e-14 * before) r = 0;
            _log[j] = double.IsFinite(r) ? _log[j] + Math.Log(r) : double.NaN;
            if (!(r > 0) || !double.IsFinite(r)) { c.Clear(); dc.Clear(); continue; }
            Scale(c, 1 / r); Scale(dc, 1 / r);
        }
        if (_plane == 0) return;
        w.Slice(_spectrum * n, 2 * n).CopyTo(_w.AsSpan(_spectrum * n));
        FoldPlane(dw.IsEmpty ? dw : dw.Slice(_spectrum * n, 2 * n), start: false);
        _w.AsSpan(_spectrum * n, 2 * n).CopyTo(w[(_spectrum * n)..]);
    }

    /// <summary>The launch plane's columns in <see cref="_w"/> → orthonormal, R ← (this step's factor) R. At the
    /// start the factor is dropped: the growth is measured per unit of launch displacement in the state.</summary>
    private void FoldPlane(Span<double> dw, bool start)
    {
        int n = _n;
        if (!double.IsFinite(_r00)) return;
        var a = Plane(0); var b = Plane(1);
        var da = dw.IsEmpty ? dw : dw[..n];
        var db = dw.IsEmpty ? dw : dw.Slice(n, n);
        var ca = _c.AsSpan(0, _constants); var cb = _c.AsSpan(MaxConstants, _constants);
        double ra = Length(a), ia = ra > 0 ? 1 / ra : 0;
        Scale(a, ia); Scale(da, ia); Scale(ca, ia);
        double rab = Dot(a, b);
        for (int k = 0; k < n; k++) b[k] -= rab * a[k];
        for (int k = 0; k < da.Length; k++) db[k] -= rab * da[k];
        for (int k = 0; k < _constants; k++) cb[k] -= rab * ca[k];
        double rb = Length(b), ib = rb > 0 ? 1 / rb : 0;
        if (start && !(rb > 1e-9 * Math.Abs(rab))) { rb = ib = 0; _r11 = 0; }   // the launch only moves along one line
        Scale(b, ib); Scale(db, ib); Scale(cb, ib);
        if (!double.IsFinite(ra) || !double.IsFinite(rab) || !double.IsFinite(rb) || (start && ra == 0)) { Fail(); dw.Clear(); return; }
        if (start) return;
        double p = ra * _r00, q = ra * _r01 + rab * _r11, s = rb * _r11;
        double big = Math.Max(Math.Abs(p), Math.Max(Math.Abs(q), Math.Abs(s)));
        if (big > 0) { _rLog += Math.Log(big); p /= big; q /= big; s /= big; }
        _r00 = p; _r01 = q; _r11 = s;
    }

    /// <summary>The state was corrected onto its constraint: the columns too.</summary>
    public void Constrain(TangentConstraint? constrain, ReadOnlySpan<double> y)
    {
        if (constrain == null) return;
        for (int j = 0; j < Columns; j++) constrain(y, _w.AsSpan(j * _n, _n));
    }

    /// <summary>ln(|column|) summed, of exponent <paramref name="k"/> (from 1: the first is the trace's own vector).</summary>
    public double LogOf(int k) => _log[k - 1];

    /// <summary>ln σ1 of the launch plane's gradient (NaN: no derivative at this launch).</summary>
    public double PlaneLog
    {
        get
        {
            double s = LargestSingular(_r00, _r01, _r11);
            return double.IsNaN(s) ? double.NaN : _rLog + Math.Log(s);
        }
    }

    /// <summary>The largest singular value of [p q; 0 s].</summary>
    internal static double LargestSingular(double p, double q, double s)
        => 0.5 * (Math.Sqrt((p + s) * (p + s) + q * q) + Math.Sqrt((p - s) * (p - s) + q * q));

    private static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        double s = 0;
        for (int k = 0; k < a.Length; k++) s += a[k] * b[k];
        return s;
    }

    private static double Length(ReadOnlySpan<double> a) => Math.Sqrt(Dot(a, a));

    private static void Scale(Span<double> a, double f)
    {
        for (int k = 0; k < a.Length; k++) a[k] *= f;
    }

    /// <summary>c ← c − (q · c) q, and the same operation on the derivatives.</summary>
    private static void Project(Span<double> c, Span<double> dc, ReadOnlySpan<double> q, ReadOnlySpan<double> dq)
    {
        double r = Dot(q, c);
        for (int k = 0; k < c.Length; k++) c[k] -= r * q[k];
        for (int k = 0; k < dc.Length; k++) dc[k] -= r * dq[k];
    }
}

/// <summary>#2234 — a system, its first tangent vector and the frame's columns as one system.</summary>
internal struct FrameSystem<TSys> : IScatteringSystem where TSys : struct, IScatteringSystem
{
    public TSys Inner;
    public ChaosTrace Chaos;
    public TangentFrame Frame;
    public int N;

    public readonly int Dimension => N * (2 + Frame.Columns);

    public void Derivative(ReadOnlySpan<double> y, Span<double> dy)
    {
        Inner.Derivative(y[..N], dy[..N]);
        Chaos.Apply(y[..N], y.Slice(N, N), dy.Slice(N, N));
        Frame.Apply(Chaos, y[..N], y[(2 * N)..], dy[(2 * N)..]);
    }

    public void Part(ReadOnlySpan<double> y, Span<double> dy, bool kick)   // #2235
    {
        Inner.Part(y[..N], dy[..N], kick);
        Chaos.Apply(y[..N], y.Slice(N, N), dy.Slice(N, N));
        Frame.Apply(Chaos, y[..N], y[(2 * N)..], dy[(2 * N)..]);
    }

    public ScatterFate Classify(ReadOnlySpan<double> y, out int body) => Inner.Classify(y[..N], out body);
    public double MaxStep(ReadOnlySpan<double> y) => Inner.MaxStep(y[..N]);
    public void Observe(ReadOnlySpan<double> y, double h) => Inner.Observe(y[..N], h);
}

internal struct FrameHook : IStepHook
{
    public ChaosTrace Chaos;
    public TangentFrame Frame;
    public int N;
    public readonly int Controlled(int dimension) => N;
    public readonly void Accepted(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, Span<double> y1, Span<double> k1, double h)
    {
        Chaos.LagrangianStep(y0, k0, y1, k1, h);   // #2263
        Chaos.Step(y0.Slice(N, N), k0.Slice(N, N), y1.Slice(N, N), k1.Slice(N, N), h);
        Frame.Fold(y1.Slice(N, N), k1.Slice(N, N), y1[(2 * N)..], k1[(2 * N)..]);
    }
}
