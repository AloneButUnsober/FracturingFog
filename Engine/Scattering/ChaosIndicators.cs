// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ChaosIndicators.cs (#2149, orbital chaos epic #2148; Physics DSL P2, epic #2159)
//
// How fast do two launches that start next to each other move apart? For an ODE y' = f(y) the
// answer to first order is the tangent (deviation) vector v, which obeys the variational equation
// v' = J(y) v, J = ∂f/∂y, integrated along with the orbit; for a map y -> f(y) it is v -> J(y) v
// (Skokos 2010, eqs. 8 and 11). With L(t) = ln(|v(t)| / |v(0)|) this file accumulates three
// indicators of the same vector:
//
//   • FTLE, the finite-time Lyapunov exponent L(T)/T (Skokos 2010, eq. 54; Benettin et al. 1980 is
//     the standard source for the exponents). It is the growth of ONE launched vector: the largest
//     growth over all directions, and the other exponents, are in LyapunovSpectrum.cs (#2234), which adds
//     re-orthonormalised columns on top of this file.
//   • FLI, the fast Lyapunov indicator: the largest L reached so far, starting at 0 (Froeschlé, Lega
//     & Gonczi 1997, in the later form sup ln|v| with |v(0)| = 1 that Skokos 2010 gives). Roughly
//     ln T on a regular orbit, λT on a chaotic one.
//   • MEGNO, the mean exponential growth factor of nearby orbits (Cincotta & Simó 2000):
//     Y(t) = (2/t) ∫ (|v|'/|v|) s ds and its running mean <Y>(t) = (1/t) ∫ Y ds, the value shown.
//     <Y> tends to 2 on a quasi-periodic orbit and grows like λt/2 on a chaotic one. FF took the
//     definition and limits from two open papers: Maffione, Giordano & Cincotta (arXiv:1108.5481)
//     and Hinse, Christou & Alvarellos (arXiv:0907.4886). Integrating by parts, Y = 2 (L − mean of L
//     over [0, t]), which is the form accumulated here.
//     For a map, the recursion Y(j) = ((j−1)/j) Y(j−1) + 2 ln(|v_j|/|v_j−1|), <Y>(j) = mean of the
//     Y(i): Hubaux, Libert & Carletti (arXiv:1011.6207, eq. 17), who credit Breiter et al. 2005 and,
//     for maps, Cincotta, Giordano & Simó 2003.
//
// Numerics (FF's own choices):
//   • The tangent vector rides through the same Runge-Kutta stages as the orbit but takes no part in
//     the error control. The orbit, its steps, its fate and its final state are therefore the plain
//     trace's bit for bit, and v is the exact derivative of the numerical step map (at fixed step
//     sizes). Because v' = J v is linear, v can be rescaled to length 1 after every step, with its
//     stored derivative, without changing anything but the bookkeeping: L adds up the logs.
//     Integrating the unit direction instead (its equation is nonlinear) goes wrong on straight
//     stretches, where the orbit's error is zero and the steps grow without limit.
//   • The integrals of L and Y over a step use the corrected trapezoid rule,
//     h (a + b)/2 + h² (a' − b')/12, since both ends' slopes are at hand (L' = v·Jv / v·v).
//   • Every launch starts from the same vector (Maffione et al., arXiv:1108.2196, use one set of
//     deviation vectors for a whole sample): a fixed one with no special direction. Values depend on
//     the coordinates and the norm (Skokos 2010), here the Euclidean norm of the family's own state.
//   • A tangent vector that vanishes or is not finite (J undefined at a point) freezes the indicators
//     at their last values; the orbit goes on.

using System;

namespace FracturingFog.Scattering;

/// <summary>#2149 — the chaos indicators of one launch (see the file header).</summary>
/// <param name="Megno">The mean MEGNO: 2 on a regular orbit, growing like λT/2 on a chaotic one.</param>
/// <param name="Fli">The largest ln(|v|/|v0|) reached (0 or more).</param>
/// <param name="Ftle">ln(|v|/|v0|) / T.</param>
public readonly record struct ChaosValues(double Megno, double Fli, double Ftle)
{
    /// <summary>#2234 — Lyapunov exponents measured (0: the frame did not ask for them), and the first eight.</summary>
    public int ExponentCount { get; init; }
    public FracturingFog.Interefaces.OutcomeVector Exponents { get; init; }
    /// <summary>#2234 — the sum of the measured exponents (all of them, past the eighth too).</summary>
    public double ExponentSum { get; init; }
    /// <summary>#2234 — the largest FTLE over the launch plane (NaN: not measured, or no derivative there).</summary>
    public double FtlePlane { get; init; } = double.NaN;
    /// <summary>#2263 — the frame carried the tangent vector, so the indicators above are measured (false: only a
    /// Lagrangian descriptor was asked for).</summary>
    public bool HasIndicators { get; init; } = true;
    /// <summary>#2263 — the Lagrangian descriptor of the launch's future and of its past (NaN: not measured).</summary>
    public double LagrangianForward { get; init; } = double.NaN;
    public double LagrangianBackward { get; init; } = double.NaN;

    /// <summary>#2234 — exponent <paramref name="k"/>, from 1 (the first is <see cref="Ftle"/>, measured or not), or
    /// 0 for their sum; NaN past the ones measured.</summary>
    public double Exponent(int k)
        => k == 1 ? Ftle : k == 0 ? (ExponentCount > 0 ? ExponentSum : double.NaN) : k > 1 && k <= Math.Min(ExponentCount, FracturingFog.Interefaces.OutcomeVector.Length) ? Exponents[k - 1] : double.NaN;

    /// <summary>From the accumulators (the GPU kernel returns the same four).</summary>
    public static ChaosValues From(double log, double max, double sumY, double time)
        => time > 0 ? new(sumY / time, max, log / time) : new(0, 0, 0);
}

/// <summary>#2149 — the running tangent vector of one trace, its accumulators and its scratch. One per
/// thread; <see cref="Begin"/> resets it. The values survive a trace made of several segments.</summary>
public sealed class ChaosTrace
{
    [ThreadStatic] private static ChaosTrace? t_instance;
    /// <summary>This thread's instance.</summary>
    public static ChaosTrace ForThread => t_instance ??= new ChaosTrace();

    private TangentField _field = null!;
    private int _n;
    internal readonly double[] V = new double[ScatteringIntegrator.MaxDimension];
    private double[] _vars = Array.Empty<double>(), _out = Array.Empty<double>();
    private double _log, _max, _sumL, _sumY;

    /// <summary>The tangent vector, scaled to length 1 (all 0 once frozen).</summary>
    public ReadOnlySpan<double> Vector => V.AsSpan(0, _n);
    /// <summary>Time (iterations) the indicators cover.</summary>
    public double Time { get; private set; }
    /// <summary>L = ln(|v| / |v0|).</summary>
    public double Log => _log;
    /// <summary>The unaveraged MEGNO, Y(T).</summary>
    public double RawMegno { get; private set; }
    public ChaosValues Values
    {
        get
        {
            var v = ChaosValues.From(_log, _max, _sumY, Time) with
            {
                HasIndicators = CarriesTangent, LagrangianForward = _lagForward, LagrangianBackward = _lagBackward,   // #2263
            };
            if (_exponents == 0 && !_planeOn) return v;
            FracturingFog.Interefaces.OutcomeVector e = default;
            for (int k = 1; k <= Math.Min(ExponentCount, FracturingFog.Interefaces.OutcomeVector.Length); k++) e[k - 1] = Exponent(k);
            double sum = 0;
            for (int k = 1; k <= ExponentCount; k++) sum += Exponent(k);
            return v with { ExponentCount = ExponentCount, Exponents = e, ExponentSum = sum, FtlePlane = !_planeOn ? double.NaN : Time > 0 ? _frame.PlaneLog / Time : 0.0 };
        }
    }

    // #2234 — more columns beside the first vector.
    private readonly TangentFrame _frame = new();
    private int _exponents;      // how many exponents to measure: 0 = only the indicators
    private bool _planeWanted, _planeOn;
    /// <summary>#2234 — the columns beside the first vector, or null when there are none.</summary>
    internal TangentFrame? Frame => _frame.Columns > 0 ? _frame : null;
    /// <summary>#2234 — exponents this trace measures (at most the system's free directions).</summary>
    public int ExponentCount => _exponents == 0 || _n == 0 ? 0 : 1 + _frame.SpectrumColumns;
    /// <summary>#2234 — exponent <paramref name="k"/>, from 1, of any system size.</summary>
    public double Exponent(int k) => Time > 0 ? (k == 1 ? _log : _frame.LogOf(k - 1)) / Time : 0.0;

    /// <summary>#2234 — ask for the first <paramref name="exponents"/> Lyapunov exponents and, with
    /// <paramref name="launchPlane"/>, the largest FTLE over the launch plane. Holds until <see cref="Clear"/>.</summary>
    public ChaosTrace Want(int exponents, bool launchPlane)
    {
        _exponents = Math.Clamp(exponents, 0, ScatteringIntegrator.MaxDimension);
        _planeWanted = launchPlane;
        return this;
    }

    /// <summary>#2234 — after <see cref="Begin"/>: start the launch plane's columns at view point (a, b), when
    /// they were asked for. <paramref name="field"/>: the equations with the launch's constants as tangents (null: it has none).</summary>
    public void BeginPlane(ILaunchMap launch, double a, double b, TangentField? field = null)
    {
        if (!_planeWanted) return;
        _frame.BeginPlane(launch, a, b, _field, field);
        _planeOn = true;
    }

    // #2263 — the Lagrangian descriptor: a sum beside the orbit, with or without the tangent vector.
    private LagrangianSettings? _lagWanted;
    private readonly double[] _lagLaunch = new double[ScatteringIntegrator.MaxDimension];
    private int _lagN;              // state variables that count
    private double _lagWindow, _lagTime, _lagSum, _lagForward = double.NaN, _lagBackward = double.NaN;

    /// <summary>#2263 — false when only a Lagrangian descriptor is wanted: there is no tangent vector to begin.</summary>
    public bool CarriesTangent { get; private set; } = true;
    /// <summary>#2263 — the running sum has reached <see cref="LagrangianDescriptor.MaxValue"/>.</summary>
    internal bool LagrangianFull => _lagSum >= LagrangianDescriptor.MaxValue;

    /// <summary>#2263 — ask for a Lagrangian descriptor, and with <paramref name="tangent"/> false for nothing
    /// else. Holds until <see cref="Clear"/>.</summary>
    public ChaosTrace WantLagrangian(in LagrangianSettings settings, bool tangent)
    {
        _lagWanted = settings;
        CarriesTangent = tangent;
        return this;
    }

    /// <summary>#2263 — start the descriptor, when one is wanted, at launch state <paramref name="launch"/>, whose
    /// first <paramref name="variables"/> components count. No longer than <paramref name="timeLimit"/>. A map has
    /// no past (<paramref name="hasPast"/> false).</summary>
    public void BeginLagrangian(ReadOnlySpan<double> launch, int variables, double timeLimit, bool hasPast = true)
    {
        if (_lagWanted is not { } want) return;
        launch.CopyTo(_lagLaunch);
        _lagN = variables;
        _lagWindow = Math.Min(want.Window, timeLimit);
        _lagTime = _lagSum = 0;
        _lagForward = 0;
        _lagBackward = want.Backward && hasPast ? 0 : double.NaN;
    }

    /// <summary>#2263 — an accepted step of the orbit (the states' first components).</summary>
    internal void LagrangianStep(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, ReadOnlySpan<double> y1, ReadOnlySpan<double> k1, double h)
    {
        if (_lagN == 0) return;
        double rest = _lagWindow - _lagTime;
        _lagTime += h;
        _last.Part = 0;
        if (!(rest > 0)) return;
        int n = _lagN;
        _last.Keep(y0, k0, y1, k1, h, rest < h ? rest / h : 1.0, _lagSum);
        Add(LagrangianDescriptor.Step(y0[..n], k0[..n], y1[..n], k1[..n], h, _last.Part, _lagWanted!.Value.Power));
    }

    private readonly LagrangianStepData _last = new();

    /// <summary>#2263 — the orbit ended in its last step, by the exit rules of <paramref name="sys"/> (as it is after them): that
    /// step counts only up to where it met them, found by bisection on the interpolated orbit. Without it the
    /// sum would jump from pixel to pixel with the length of the step that happened to cross the exit.</summary>
    internal void CutAtExit<TSystem>(TSystem sys, int dimension) where TSystem : struct, IScatteringSystem
    {
        if (_lagN == 0 || !(_last.Part > 0) || LagrangianFull) return;
        Span<double> y = stackalloc double[dimension];
        double lo = 0, hi = 1;
        for (int i = 0; i < LagrangianDescriptor.Bisections; i++)
        {
            double at = 0.5 * (lo + hi);
            _last.At(at, y);
            var probe = sys;
            probe.Observe(y, -(1 - at) * _last.H);   // its clock at that point
            if (probe.Classify(y, out _) != ScatterFate.Running) hi = at; else lo = at;
        }
        if (hi >= _last.Part) return;
        int n = _lagN;
        _lagSum = _last.Before;
        Add(LagrangianDescriptor.Step(_last.Y0.AsSpan(0, n), _last.K0.AsSpan(0, n), _last.Y1.AsSpan(0, n), _last.K1.AsSpan(0, n), _last.H, hi, _lagWanted!.Value.Power));
    }

    /// <summary>#2263 — one iteration of a map.</summary>
    public void LagrangianMapStep(ReadOnlySpan<double> old, ReadOnlySpan<double> next)
    {
        if (_lagN == 0 || !(_lagTime + 1 <= _lagWindow)) return;   // whole iterations inside the window
        _lagTime += 1;
        Add(LagrangianDescriptor.MapStep(old[.._lagN], next[.._lagN], _lagWanted!.Value.Power));
    }

    private void Add(double v) => _lagForward = _lagSum = Math.Min(_lagSum + v, LagrangianDescriptor.MaxValue);

    /// <summary>#2263 — the past, when it is wanted: <paramref name="fresh"/> (the system as it is at the launch,
    /// without rules about the future) run backward over the window. After the forward trace.</summary>
    internal bool BeginPast<TSystem>(TSystem fresh, out ReversedSystem<TSystem> past, Span<double> y) where TSystem : struct, IScatteringSystem
    {
        past = default;
        if (_lagN == 0 || double.IsNaN(_lagBackward)) return false;
        past = new ReversedSystem<TSystem> { Inner = fresh, Trace = this, Window = _lagWindow };
        _lagLaunch.AsSpan(0, y.Length).CopyTo(y);
        (_lagTime, _lagSum) = (0, 0);
        _pastOf = _lagForward;
        return true;
    }
    internal void EndPast() => (_lagForward, _lagBackward) = (_pastOf, _lagSum);
    private double _pastOf;   // the forward value while the past is measured

    /// <summary>Round orbit and tangent to float after every accepted step: what a kernel that keeps its
    /// state in single precision loses at the least. For measuring (<c>--odegpuprobe chaos</c>); false in
    /// every render.</summary>
    public bool SingleState { get; set; }

    /// <summary>Start a trace of <paramref name="field"/> from launch state <paramref name="y"/>, with the
    /// field's own first vector or <paramref name="seed"/> (scaled to length 1).</summary>
    public void Begin(TangentField field, ReadOnlySpan<double> y, ReadOnlySpan<double> seed = default)
    {
        _field = field; _n = field.Dimension;
        if (_vars.Length < field.Constants.Length) _vars = new double[Math.Max(64, field.Constants.Length)];
        if (_out.Length < _n) _out = new double[32];
        Array.Copy(field.Constants, _vars, field.Constants.Length);
        for (int k = 0; k < _n; k++) V[k] = seed.IsEmpty ? field.Model.Seed[k] : seed[k];
        field.Model.Constrain?.Invoke(y, V);
        double s = 0;
        for (int k = 0; k < _n; k++) s += V[k] * V[k];
        s = 1.0 / Math.Sqrt(s);
        for (int k = 0; k < _n; k++) V[k] *= s;
        _log = _max = _sumL = _sumY = 0; Time = 0; RawMegno = 0;
        _planeOn = false;
        _frame.Begin(field, y, V.AsSpan(0, _n), _exponents);
    }

    /// <summary>Forget the last launch: every value 0 until <see cref="Begin"/> and a step (a launch that ends
    /// before it is traced has no growth).</summary>
    public ChaosTrace Clear()
    {
        _n = 0; _log = _max = _sumL = _sumY = 0; Time = 0; RawMegno = 0;
        _exponents = 0; _planeWanted = _planeOn = false; _frame.Clear();   // #2234
        _lagWanted = null; CarriesTangent = true; _lagN = 0; _lagTime = _lagSum = 0; _lagForward = _lagBackward = double.NaN;   // #2263
        return this;
    }

    /// <summary>Set a constant that belongs to the launch (variable <paramref name="index"/> of the model).</summary>
    public void SetConstant(int index, double value) => _vars[index] = value;

    /// <summary>dv = J(y) v (a map: at iteration <paramref name="t"/>).</summary>
    public void Apply(ReadOnlySpan<double> y, ReadOnlySpan<double> v, Span<double> dv, double t = 0)
    {
        var m = _field.Model;
        var a = _vars;
        for (int k = 0; k < _n; k++)
        {
            a[m.StateVariable[k]] = y[k];
            if (m.TangentVariable[k] >= 0) a[m.TangentVariable[k]] = v[k];
        }
        if (m.IterationVariable >= 0) a[m.IterationVariable] = t;
        m.Auxiliary?.Invoke(a);
        m.Function.Evaluate(a, _out);
        for (int k = 0; k < _n; k++) dv[k] = _out[k];
    }

    /// <summary>The tangent of a constraint correction of the state, between two segments.</summary>
    public void Constrain(ReadOnlySpan<double> y)
    {
        _field.Model.Constrain?.Invoke(y, V);
        _frame.Constrain(_field.Model.Constrain, y);
    }

    /// <summary>One accepted step: v0 (derivative d0) → v1 (derivative d1). Adds to the indicators and
    /// rescales v1 and d1 to |v1| = 1.</summary>
    internal void Step(ReadOnlySpan<double> v0, ReadOnlySpan<double> d0, Span<double> v1, Span<double> d1, double h)
    {
        double n0 = 0, n1 = 0, p0 = 0, p1 = 0;
        for (int k = 0; k < v0.Length; k++)
        {
            n0 += v0[k] * v0[k]; p0 += v0[k] * d0[k];
            n1 += v1[k] * v1[k]; p1 += v1[k] * d1[k];
        }
        if (!(n0 > 0) || !(n1 > 0) || !double.IsFinite(n1) || !double.IsFinite(p1))
        {
            v1.Clear(); d1.Clear();   // frozen from here on
            return;
        }
        double s0 = p0 / n0, s1 = p1 / n1;                       // L' at both ends
        double l0 = _log, l1 = l0 + 0.5 * Math.Log(n1 / n0);
        double t0 = Time, t1 = t0 + h;
        double y0 = RawMegno, r0 = t0 > 0 ? 2 * s0 - y0 / t0 : s0;   // Y' = 2 L' − Y / t; at t = 0, Y = L' t
        _sumL += h * (0.5 * (l0 + l1) + h * (s0 - s1) / 12.0);
        double y1 = 2 * (l1 - _sumL / t1), r1 = 2 * s1 - y1 / t1;
        _sumY += h * (0.5 * (y0 + y1) + h * (r0 - r1) / 12.0);
        _log = l1; Time = t1; RawMegno = y1;
        if (l1 > _max) _max = l1;
        double inv = 1.0 / Math.Sqrt(n1);
        for (int k = 0; k < v1.Length; k++) { v1[k] *= inv; d1[k] *= inv; }
    }

    /// <summary>One iteration of a map: v → J(y) v at the old state <paramref name="y"/>.</summary>
    public void MapStep(ReadOnlySpan<double> y, double t)
    {
        Span<double> w = stackalloc double[ScatteringIntegrator.MaxDimension];
        double n0 = 0, n1 = 0;
        for (int k = 0; k < _n; k++) n0 += V[k] * V[k];
        if (!(n0 > 0)) return;
        Apply(y, V, w, t);
        for (int k = 0; k < _n; k++) n1 += w[k] * w[k];
        if (!(n1 > 0) || !double.IsFinite(n1)) { Array.Clear(V, 0, _n); return; }
        if (_frame.Columns > 0)   // #2234: from the old state, before V changes
        {
            Span<double> dw = stackalloc double[_frame.Columns * _n];
            _frame.Apply(this, y, _frame.W, dw, t);
            dw.CopyTo(_frame.W);
        }
        double g = 0.5 * Math.Log(n1 / n0), j = Time + 1;
        _log += g; Time = j;
        RawMegno = (j - 1) / j * RawMegno + 2 * g;
        _sumY += RawMegno;
        if (_log > _max) _max = _log;
        double inv = 1.0 / Math.Sqrt(n1);
        for (int k = 0; k < _n; k++) V[k] = w[k] * inv;
        if (_frame.Columns > 0) _frame.Fold(V.AsSpan(0, _n), default, _frame.W, default);
    }
}

/// <summary>#2149 — a system and its tangent vector as one system of twice the dimension. Exits, step
/// caps and channels are the inner system's, on the inner state.</summary>
internal struct VariationalSystem<TSys> : IScatteringSystem where TSys : struct, IScatteringSystem
{
    public TSys Inner;
    public ChaosTrace Chaos;
    public int N;

    public readonly int Dimension => 2 * N;

    public void Derivative(ReadOnlySpan<double> y, Span<double> dy)
    {
        Inner.Derivative(y[..N], dy[..N]);
        Chaos.Apply(y[..N], y[N..], dy[N..]);
    }

    public void Part(ReadOnlySpan<double> y, Span<double> dy, bool kick)   // #2235
    {
        Inner.Part(y[..N], dy[..N], kick);
        Chaos.Apply(y[..N], y[N..], dy[N..]);
    }

    public ScatterFate Classify(ReadOnlySpan<double> y, out int body) => Inner.Classify(y[..N], out body);
    public double MaxStep(ReadOnlySpan<double> y) => Inner.MaxStep(y[..N]);
    public void Observe(ReadOnlySpan<double> y, double h) => Inner.Observe(y[..N], h);
}

internal struct ChaosHook : IStepHook
{
    public ChaosTrace Chaos;
    public int N;
    public readonly int Controlled(int dimension) => N;
    public readonly void Accepted(ReadOnlySpan<double> y0, ReadOnlySpan<double> k0, Span<double> y1, Span<double> k1, double h)
    {
        Chaos.LagrangianStep(y0, k0, y1, k1, h);   // #2263
        Chaos.Step(y0[N..], k0[N..], y1[N..], k1[N..], h);
        if (!Chaos.SingleState) return;
        for (int k = 0; k < y1.Length; k++) { y1[k] = (float)y1[k]; k1[k] = (float)k1[k]; }
    }
}

/// <summary>#2149 — <see cref="ScatteringIntegrator"/> with the chaos indicators.</summary>
public static class ChaosIntegrator
{
    /// <summary>Trace <paramref name="y"/> as <see cref="ScatteringIntegrator.Trace{TSystem}"/> does (same
    /// steps, same fate, same final state) and, with <paramref name="chaos"/> (begun on this launch), carry
    /// its tangent vector along.</summary>
    public static ScatterOutcome Trace<TSystem>(ref TSystem sys, Span<double> y, in ScatterSettings s, ChaosTrace? chaos)
        where TSystem : struct, IScatteringSystem
    {
        if (chaos == null) return ScatteringIntegrator.Trace(ref sys, y, in s);
        if (!chaos.CarriesTangent)   // #2263
        {
            return LagrangianDescriptor.Trace(ref sys, y, in s, chaos);
        }
        if (chaos.Frame is { } frame) return Trace(ref sys, y, in s, chaos, frame);   // #2234
        int n = sys.Dimension;
        Span<double> z = stackalloc double[2 * ScatteringIntegrator.MaxDimension];
        y[..n].CopyTo(z);
        chaos.V.AsSpan(0, n).CopyTo(z[n..]);
        var both = new VariationalSystem<TSystem> { Inner = sys, Chaos = chaos, N = n };
        var hook = new ChaosHook { Chaos = chaos, N = n };
        var o = ScatteringIntegrator.Trace(ref both, ref hook, z, in s);
        sys = both.Inner;
        if (o.Fate is ScatterFate.Captured or ScatterFate.Escaped) chaos.CutAtExit(sys, n);   // #2263
        z[..n].CopyTo(y);
        z.Slice(n, n).CopyTo(chaos.V);
        return o;
    }

    /// <summary>#2263 — after the orbit's own trace: the descriptor of the launch's past, when it is wanted.
    /// <paramref name="fresh"/> is the system as it is at the launch, without rules about the future (attractors,
    /// sections, a classify rule).</summary>
    public static void TracePast<TSystem>(TSystem fresh, in ScatterSettings s, ChaosTrace? chaos) where TSystem : struct, IScatteringSystem
    {
        Span<double> y = stackalloc double[fresh.Dimension];
        if (chaos == null || !chaos.BeginPast(fresh, out var past, y)) return;
        LagrangianDescriptor.Trace(ref past, y, in s, chaos);
        chaos.EndPast();
    }

    /// <summary>#2234 — with more columns than the first vector.</summary>
    private static ScatterOutcome Trace<TSystem>(ref TSystem sys, Span<double> y, in ScatterSettings s, ChaosTrace chaos, TangentFrame frame)
        where TSystem : struct, IScatteringSystem
    {
        int n = sys.Dimension;
        Span<double> z = stackalloc double[n * (2 + frame.Columns)];
        y[..n].CopyTo(z);
        chaos.V.AsSpan(0, n).CopyTo(z[n..]);
        frame.W.CopyTo(z[(2 * n)..]);
        var all = new FrameSystem<TSystem> { Inner = sys, Chaos = chaos, Frame = frame, N = n };
        var hook = new FrameHook { Chaos = chaos, Frame = frame, N = n };
        var o = ScatteringIntegrator.Trace(ref all, ref hook, z, in s);
        sys = all.Inner;
        if (o.Fate is ScatterFate.Captured or ScatterFate.Escaped) chaos.CutAtExit(sys, n);   // #2263
        z[..n].CopyTo(y);
        z.Slice(n, n).CopyTo(chaos.V);
        z[(2 * n)..].CopyTo(frame.W);
        return o;
    }
}
