// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// TangentFields.cs (#2149, orbital chaos epic #2148; Physics DSL P2, epic #2159)
//
// The right-hand side of the variational equation, dv/dt = J(y) v, for every ODE family. It is not
// written by hand: a family's equations are given as real expressions (a user system already is one;
// a built-in family has the short system text below), RealExpression.Tangent differentiates them in
// the direction v, and the result is compiled for the CPU (RealSystemFunction, shared parts computed
// once) or emitted as HLSL for the GPU kernel (RealExpressionHlsl). S2149ChaosIndicatorTests holds each
// built-in text to the family's hand-written Derivative, and each tangent to finite differences of that
// Derivative, on random states.
//
// Not every state component is a coordinate of the motion. A carried time, a launch constant and the
// spinning binary's orbit angle (a counter that no equation reads) have no tangent of their own: they
// start at 0 and stay there. The black hole + ring carries λ, a function of position: its tangent is
// ∇λ · (δρ, δz), computed where it is needed.
//
// Black hole + ring: the ring's potential ν (Bach-Weyl, see BlackHoleRing.cs for its sources) uses a
// complete elliptic integral, which the expression language does not have, so ν's ring part and its
// gradient enter as auxiliary variables and their tangents come from ν's second derivatives, written
// out here. With A = 1/l2 and m = 4ρbA², ν = c K(m) A; K″ follows from the differential equation of
// K (NIST DLMF eq. 19.4.8 at φ = π/2, where its right-hand side is 0), which in m = k² reads
// m(1 − m)K″ + (1 − 2m)K′ − K/4 = 0.
//
// Mixmaster: the orbit obeys the constraint H = 0, and a tangent vector that does not keep it
// (δH ≠ 0) is not a nearby vacuum solution: like the drift MixmasterScene.Project removes from the
// state, its share grows at every bounce until it swamps the rest. So the first vector is shifted to
// δH = 0, and again at each correction of the state, by the linearised form of the same correction:
// (ln x)′ all by ε = −δH / (2Σ(ln x)′).

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Models;

namespace FracturingFog.Scattering;

/// <summary>#2149 — changes a tangent vector <paramref name="v"/> at state <paramref name="y"/>.</summary>
public delegate void TangentConstraint(ReadOnlySpan<double> y, Span<double> v);

/// <summary>#2149 — J(y) v of one set of equations: symbolic, and compiled.</summary>
public sealed class TangentModel
{
    /// <summary>State components, as the integrator has them.</summary>
    public int Dimension { get; }
    /// <summary>Expression variables: the family's (state, t, params), then one tangent per moving variable.</summary>
    public IReadOnlyList<string> Variables { get; }
    /// <summary>dv/dt per component (a component without a tangent of its own: 0).</summary>
    public IReadOnlyList<RealExpression> Tangent { get; }
    /// <summary>The equations themselves, over the first variables (tests).</summary>
    public IReadOnlyList<RealExpression> Rates { get; }
    /// <summary>Variable index of state component k; and of its tangent (-1: none).</summary>
    public int[] StateVariable { get; }
    public int[] TangentVariable { get; }
    /// <summary>A map's iteration number, or -1.</summary>
    public int IterationVariable { get; init; } = -1;
    /// <summary>#2234 — variables that hold a launch's own constants and move with the launch (Magnetised Black
    /// Hole: ℰ and ℓ), and the variables of their tangents. Empty for the models the renders' vector uses.</summary>
    public int[] ConstantVariables { get; init; } = Array.Empty<int>();
    public int[] ConstantTangents { get; init; } = Array.Empty<int>();
    /// <summary>The first tangent vector, before scaling to length 1.</summary>
    public double[] Seed { get; }
    /// <summary>Fills variables the expressions read but the state does not hold.</summary>
    public Action<double[]>? Auxiliary { get; init; }
    /// <summary>Puts a tangent vector back on the family's constraint.</summary>
    public TangentConstraint? Constrain { get; init; }

    private readonly Lazy<RealSystemFunction> _function;
    public RealSystemFunction Function => _function.Value;

    /// <param name="rates">dy/dt (a map: the next state), all over the same variables.</param>
    /// <param name="stateVariable">Variable index of each state component.</param>
    /// <param name="fixedComponents">Components without a tangent of their own.</param>
    /// <param name="auxiliary">Further variables that move, with tangents <see cref="Auxiliary"/> supplies.</param>
    public TangentModel(IReadOnlyList<RealExpression> rates, int[] stateVariable, IReadOnlyList<int>? fixedComponents = null,
                        IReadOnlyList<int>? auxiliary = null)
    {
        Rates = rates;
        Dimension = stateVariable.Length;
        StateVariable = stateVariable;
        int vars = rates[0].Variables.Count;
        TangentVariable = new int[Dimension];
        Seed = new double[Dimension];
        var moving = new List<int>();
        for (int k = 0; k < Dimension; k++)
        {
            bool still = fixedComponents != null && fixedComponents.Contains(k);
            TangentVariable[k] = still ? -1 : vars + moving.Count;
            if (still) continue;
            moving.Add(stateVariable[k]);
            // Fractional parts of multiples of the golden ratio: no zero, no two equal.
            double g = (k + 1) * 0.6180339887498949;
            Seed[k] = 0.5 + (g - Math.Floor(g));
        }
        if (auxiliary != null) moving.AddRange(auxiliary);
        var t = RealExpression.Tangent(rates, moving);
        Variables = t[0].Variables;
        var zero = RealExpression.Variable(Variables, 0).Scale(0.0);
        for (int k = 0; k < Dimension; k++) if (TangentVariable[k] < 0) t[k] = zero;
        Tangent = t;
        _function = new Lazy<RealSystemFunction>(() => RealSystemFunction.Compile(t));
    }

    /// <summary>The tangent of a system text's equations. <paramref name="fixedNames"/>: state variables
    /// without a tangent of their own; <paramref name="movingParams"/>: params that move (auxiliary).</summary>
    public static TangentModel Of(RealSystem sys, Action<double[]>? auxiliary = null, TangentConstraint? constrain = null,
                                  string[]? fixedNames = null, string[]? movingParams = null)
    {
        int n = sys.State.Count, dim = sys.IntegratedDimension;
        var rates = sys.Rates.ToList();
        var state = Enumerable.Range(0, dim).ToArray();   // a carried t is variable n, right after the state
        var still = new List<int>();
        if (dim > n) { still.Add(n); rates.Add(RealExpression.Variable(sys.Variables, 0).Scale(0.0)); }
        foreach (var f in fixedNames ?? Array.Empty<string>()) still.Add(IndexOf(sys.State, f));
        var aux = (movingParams ?? Array.Empty<string>()).Select(p => IndexOf(sys.Variables, p)).ToList();
        int own = sys.Variables.Count + dim - still.Count;   // the auxiliaries' tangents follow the state's
        return new TangentModel(rates, state, still, aux)
        {
            Auxiliary = auxiliary, Constrain = constrain, IterationVariable = sys.IsMap ? sys.TimeIndex : -1,
            ConstantVariables = auxiliary == null ? aux.ToArray() : Array.Empty<int>(),
            ConstantTangents = auxiliary == null ? Enumerable.Range(own, aux.Count).ToArray() : Array.Empty<int>(),
        };
    }

    /// <summary>Index of variable <paramref name="name"/>.</summary>
    public int Index(string name) => IndexOf(Variables, name);

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++) if (names[i] == name) return i;
        throw new ArgumentException("Unknown variable " + name);
    }
}

/// <summary>#2149 — a <see cref="TangentModel"/> with a scene's constants.</summary>
public sealed class TangentField
{
    public TangentModel Model { get; }
    public int Dimension => Model.Dimension;
    /// <summary>The variable vector with the constants filled in.</summary>
    internal double[] Constants { get; }

    public TangentField(TangentModel model, params (string Name, double Value)[] constants)
    {
        Model = model;
        Constants = new double[model.Variables.Count];
        foreach (var (name, value) in constants) Constants[model.Index(name)] = value;
    }

    /// <summary>A copy of the variable vector (constants filled in, the rest 0) with a launch's own constants.</summary>
    public double[] Variables(params (string Name, double Value)[] launch)
    {
        var v = (double[])Constants.Clone();
        foreach (var (name, value) in launch) v[Model.Index(name)] = value;
        return v;
    }

    /// <summary>A user system's params, in declaration order.</summary>
    public TangentField(TangentModel model, RealSystem sys, double[] parameters)
    {
        Model = model;
        Constants = new double[model.Variables.Count];
        for (int k = 0; k < parameters.Length; k++) Constants[sys.ParamIndex(k)] = parameters[k];
    }
}

/// <summary>#2149 — the built-in families' equations as system texts, and their tangent models.</summary>
public static class FamilyTangents
{
    /// <summary>HenonHeilesSystem.Derivative.</summary>
    public const string HenonHeilesText = """
        state x y px py
        x' = px
        y' = py
        px' = -x - 2*x*y
        py' = -y - x^2 + y^2
        """;

    /// <summary>ThreeBodySystem.Derivative (rotating frame).</summary>
    public const string ThreeBodyText = """
        state x y vx vy
        param mu = 0.5
        let r1 = sqrt((x + mu)^2 + y^2)
        let r2 = sqrt((x - 1 + mu)^2 + y^2)
        let a = (1 - mu)/r1^3
        let b = mu/r2^3
        x' = vx
        y' = vy
        vx' = x - a*(x + mu) - b*(x - 1 + mu) + 2*vy
        vy' = y - a*y - b*y - 2*vx
        """;

    /// <summary>SpinningBinarySystem.Derivative (Kidder 1995's equations, see SpinningBinary.cs). The switches
    /// p1, so, p2, ss, rr are 1 or 0.</summary>
    public const string SpinningBinaryText = """
        state x y z vx vy vz ax ay az bx by bz phi
        param m1 = 0.5
        param m2 = 0.5
        param p1 = 1
        param so = 1
        param p2 = 1
        param ss = 1
        param rr = 1
        let m = m1 + m2
        let mu = m1*m2/m
        let eta = mu/m
        let dmm = (m1 - m2)/m
        let r2 = x^2 + y^2 + z^2
        let r = sqrt(r2)
        let nx = x/r
        let ny = y/r
        let nz = z/r
        let v2 = vx^2 + vy^2 + vz^2
        let rd = nx*vx + ny*vy + nz*vz
        let mr = m/r
        let q = -m/r2
        let k5 = rr*1.6*eta*m*m/(r2*r)
        let cn = q*(1 + p1*((1 + 3*eta)*v2 - 2*(2 + eta)*mr - 1.5*eta*rd^2) + p2*(0.75*(12 + 29*eta)*mr^2 + eta*(3 - 4*eta)*v2^2 + 1.875*eta*(1 - 3*eta)*rd^4 - 1.5*eta*(3 - 4*eta)*v2*rd^2 - 0.5*eta*(13 - 4*eta)*mr*v2 - (2 + 25*eta + 2*eta^2)*mr*rd^2)) + k5*rd*(18*v2 + 2/3*mr - 25*rd^2)
        let cv = q*(p1*(-2*(2 - eta)*rd) + p2*(-0.5*rd*(eta*(15 + 4*eta)*v2 - (4 + 41*eta + 8*eta^2)*mr - 3*eta*(3 + 2*eta)*rd^2))) - k5*(6*v2 - 2*mr - 15*rd^2)
        let r3 = r2*r
        let sx = ax + bx
        let sy = ay + by
        let sz = az + bz
        let dx = dmm*m*(bx/m2 - ax/m1)
        let dy = dmm*m*(by/m2 - ay/m1)
        let dz = dmm*m*(bz/m2 - az/m1)
        let cx = ny*vz - nz*vy
        let cy = nz*vx - nx*vz
        let cz = nx*vy - ny*vx
        let t1 = cx*(2*sx + dx) + cy*(2*sy + dy) + cz*(2*sz + dz)
        let ux = 7*sx + 3*dx
        let uy = 7*sy + 3*dy
        let uz = 7*sz + 3*dz
        let wx = 3*sx + dx
        let wy = 3*sy + dy
        let wz = 3*sz + dz
        let na = nx*ax + ny*ay + nz*az
        let nb = nx*bx + ny*by + nz*bz
        let ab = ax*bx + ay*by + az*bz
        let k4 = -3*ss/(mu*r3*r)
        let lx = mu*(y*vz - z*vy)
        let ly = mu*(z*vx - x*vz)
        let lz = mu*(x*vy - y*vx)
        let c1 = so*(2 + 1.5*m2/m1)
        let c2 = so*(2 + 1.5*m1/m2)
        let o1x = c1*lx + ss*(3*nb*nx - bx)
        let o1y = c1*ly + ss*(3*nb*ny - by)
        let o1z = c1*lz + ss*(3*nb*nz - bz)
        let o2x = c2*lx + ss*(3*na*nx - ax)
        let o2y = c2*ly + ss*(3*na*ny - ay)
        let o2z = c2*lz + ss*(3*na*nz - az)
        x' = vx
        y' = vy
        z' = vz
        vx' = cn*nx + cv*vx + so*(6*nx*t1 - (vy*uz - vz*uy) + 3*rd*(ny*wz - nz*wy))/r3 + k4*(nx*ab + ax*nb + bx*na - 5*nx*na*nb)
        vy' = cn*ny + cv*vy + so*(6*ny*t1 - (vz*ux - vx*uz) + 3*rd*(nz*wx - nx*wz))/r3 + k4*(ny*ab + ay*nb + by*na - 5*ny*na*nb)
        vz' = cn*nz + cv*vz + so*(6*nz*t1 - (vx*uy - vy*ux) + 3*rd*(nx*wy - ny*wx))/r3 + k4*(nz*ab + az*nb + bz*na - 5*nz*na*nb)
        ax' = (o1y*az - o1z*ay)/r3
        ay' = (o1z*ax - o1x*az)/r3
        az' = (o1x*ay - o1y*ax)/r3
        bx' = (o2y*bz - o2z*by)/r3
        by' = (o2z*bx - o2x*bz)/r3
        bz' = (o2x*by - o2y*bx)/r3
        phi' = sqrt((y*vz - z*vy)^2 + (z*vx - x*vz)^2 + (x*vy - y*vx)^2)/r2
        """;

    /// <summary>MagnetisedBhSystem.Derivative; en and l belong to the launch.</summary>
    public const string MagnetisedBhText = """
        state rho theta pr pt
        param en = 1
        param l = 0
        param b = 0
        let s = sin(theta)
        let c = cos(theta)
        let f = 1 - 1/rho
        let w = l/(rho*s) - b*rho*s
        rho' = f*pr
        theta' = pt/rho^2
        pr' = -(0.5*pr^2/rho^2 - pt^2/rho^3 + 0.5*en^2/(rho*f)^2 + w*(-l/(rho^2*s) - b*s))
        pt' = -(w*(-l*c/(rho*s^2) - b*rho*c))
        """;

    /// <summary>MixmasterSystem.Derivative (arc length).</summary>
    public const string MixmasterText = """
        state la lb lc da db dc
        let a2 = exp(2*la)
        let b2 = exp(2*lb)
        let c2 = exp(2*lc)
        let inv = 1/sqrt(da*da + db*db + dc*dc)
        la' = da*inv
        lb' = db*inv
        lc' = dc*inv
        da' = 0.5*((b2 - c2)*(b2 - c2) - a2*a2)*inv
        db' = 0.5*((c2 - a2)*(c2 - a2) - b2*b2)*inv
        dc' = 0.5*((a2 - b2)*(a2 - b2) - c2*c2)*inv
        """;

    /// <summary>BhRingSystem.Derivative. nuR, nrR, nzR: the ring's ν and gradient; lm = λ, as a value that
    /// moves with the position.</summary>
    public const string BlackHoleRingText = """
        state rho z ur uz lam
        param en = 1
        param l = 0
        param nuR = 0
        param nrR = 0
        param nzR = 0
        param lm = 0
        let d1 = sqrt(rho^2 + (z - 1)^2)
        let d2 = sqrt(rho^2 + (z + 1)^2)
        let s = d1 + d2
        let f = 2/(s^2 - 4)
        let nr = (rho/d1 + rho/d2)*f + nrR
        let nz = ((z - 1)/d1 + (z + 1)/d2)*f + nzR
        let nu = 0.5*log((s - 2)/(s + 2)) + nuR
        let lr = rho*(nr^2 - nz^2)
        let lz = 2*rho*nr*nz
        let e2l = exp(-2*lm)
        let p = l^2*exp(4*nu)/rho^2
        let q = ur^2 - uz^2
        rho' = ur
        z' = uz
        ur' = e2l*(p/rho*(1 - rho*nr) - en^2*nr) + (nr - lr)*q + 2*(nz - lz)*ur*uz
        uz' = -e2l*nz*(en^2 + p) - (nz - lz)*q + 2*(nr - lr)*ur*uz
        lam' = lr*ur + lz*uz
        """;

    public static TangentModel HenonHeiles => s_hh.Value;
    public static TangentModel ThreeBody => s_tb.Value;
    public static TangentModel SpinningBinary => s_sb.Value;
    public static TangentModel MagnetisedBh => s_mb.Value;
    public static TangentModel Mixmaster => s_mm.Value;
    /// <summary>#2234 — <see cref="MagnetisedBh"/> with ℰ and ℓ moving: a launch sets them (the FTLE of the launch plane).</summary>
    public static TangentModel MagnetisedBhLaunch => s_mbl.Value;
    private static readonly Lazy<TangentModel> s_mbl = new(() => TangentModel.Of(Parse(MagnetisedBhText), movingParams: new[] { "en", "l" }));

    private static readonly Lazy<TangentModel> s_hh = new(() => TangentModel.Of(Parse(HenonHeilesText)));
    private static readonly Lazy<TangentModel> s_tb = new(() => TangentModel.Of(Parse(ThreeBodyText)));
    private static readonly Lazy<TangentModel> s_sb = new(() => TangentModel.Of(Parse(SpinningBinaryText), fixedNames: new[] { "phi" }));
    private static readonly Lazy<TangentModel> s_mb = new(() => TangentModel.Of(Parse(MagnetisedBhText)));
    private static readonly Lazy<TangentModel> s_mm = new(() => TangentModel.Of(Parse(MixmasterText), constrain: ConstrainMixmaster));

    internal static RealSystem Parse(string text)
        => RealSystem.TryParse(text, out var sys, out var err) ? sys! : throw new InvalidOperationException(err);

    /// <summary>The black hole + ring's model for one field (its auxiliary variables read the ring).</summary>
    public static TangentModel BlackHoleRing(WeylBhRing field)
    {
        var sys = s_ringSystem.Value;
        int V(string name) { for (int i = 0; i < sys.Variables.Count; i++) if (sys.Variables[i] == name) return i; return -1; }
        int nu = V("nuR"), nr = V("nrR"), nz = V("nzR"), lm = V("lm");
        // The tangents follow the variables: d_rho, d_z, d_ur, d_uz, then the four auxiliaries.
        int d = sys.Variables.Count, dRho = d, dZ = d + 1, dNu = d + 4, dNr = d + 5, dNz = d + 6, dLm = d + 7;
        void Aux(double[] a)
        {
            double rho = a[0], z = a[1], vr = a[dRho], vz = a[dZ];
            double n0 = 0, n1 = 0, n2 = 0, rr = 0, rz = 0, zz = 0;
            if (field.Mring > 0) RingField(rho, z, field.Mring, field.B, out n0, out n1, out n2, out rr, out rz, out zz);
            WeylBhRing.SchwGrad(rho, z, out double tr, out double tz);   // the whole gradient, for ∇λ
            tr += n1; tz += n2;
            a[lm] = a[4];
            a[dLm] = rho * ((tr * tr - tz * tz) * vr + 2 * tr * tz * vz);
            a[nu] = n0; a[nr] = n1; a[nz] = n2;
            a[dNu] = n1 * vr + n2 * vz;
            a[dNr] = rr * vr + rz * vz;
            a[dNz] = rz * vr + zz * vz;
        }
        return TangentModel.Of(sys, Aux, fixedNames: new[] { "lam" }, movingParams: new[] { "nuR", "nrR", "nzR", "lm" });
    }

    private static readonly Lazy<RealSystem> s_ringSystem = new(() => Parse(BlackHoleRingText));

    /// <summary>Terms of K's series, and where it takes over.</summary>
    internal const int KSeriesTerms = 12;
    internal const double KSeriesBelow = 0.02;

    /// <summary>K(m) and its first two derivatives in m. K′ from DLMF 19.4.1 and K″ from the differential
    /// equation (file header) divide small differences by m and m²; below m = 0.02 the power series
    /// K = (π/2) Σ ((½)_n / n!)² m^n (DLMF 19.5.1), differentiated term by term, keeps the digits.</summary>
    public static (double K, double K1, double K2) EllipticK(double m)
    {
        if (m < KSeriesBelow)
        {
            double c = 0.25, p = 1, k = 1 + 0.25 * m, k1 = 0.25, k2 = 0;   // the terms n = 0, 1; p = m^(n-2)
            for (int n = 2; n <= KSeriesTerms; n++)
            {
                double q = (n - 0.5) / n;
                c *= q * q;
                k2 += n * (n - 1) * c * p;
                k1 += n * c * p * m;
                k += c * p * m * m;
                p *= m;
            }
            return (Math.PI / 2 * k, Math.PI / 2 * k1, Math.PI / 2 * k2);
        }
        var (kk, ee) = EllipticAgm.KE(m);
        double d = EllipticAgm.DKdm(m, kk, ee);
        return (kk, d, (0.25 * kk - (1 - 2 * m) * d) / (m * (1 - m)));
    }

    /// <summary>The ring's ν, its gradient (as WeylBhRing.AddRing) and ν_,ρρ, ν_,ρz, ν_,zz (file header), with
    /// the elliptic integrals evaluated once.</summary>
    public static void RingField(double rho, double z, double mass, double b, out double nu, out double nr, out double nz,
                                 out double rr, out double rz, out double zz)
    {
        double p = rho + b, a = 1.0 / Math.Sqrt(p * p + z * z), a2 = a * a, a3 = a2 * a, a5 = a3 * a2;
        double m = 4 * rho * b * a2;
        var (k, k1, k2) = EllipticK(m);
        double c = -2 * mass / Math.PI, f = 8 * b;
        double ar = -p * a3, az = -z * a3;
        double arr = -a3 + 3 * p * p * a5, arz = 3 * p * z * a5, azz = -a3 + 3 * z * z * a5;
        double mr = 0.5 * f * a2 + f * rho * a * ar, mz = f * rho * a * az;
        double mrr = 2 * f * a * ar + f * rho * (ar * ar + a * arr);
        double mrz = f * a * az + f * rho * (ar * az + a * arz);
        double mzz = f * rho * (az * az + a * azz);
        nu = c * k * a;
        nr = c * (k1 * mr * a + k * ar);
        nz = c * (k1 * mz * a + k * az);
        rr = c * (k2 * mr * mr * a + k1 * (mrr * a + 2 * mr * ar) + k * arr);
        rz = c * (k2 * mr * mz * a + k1 * (mrz * a + mr * az + mz * ar) + k * arz);
        zz = c * (k2 * mz * mz * a + k1 * (mzz * a + 2 * mz * az) + k * azz);
    }

    /// <summary>δH = 0 for a Mixmaster tangent vector (file header).</summary>
    public static void ConstrainMixmaster(ReadOnlySpan<double> y, Span<double> v)
    {
        double sum = y[3] + y[4] + y[5];
        if (Math.Abs(sum) < 1e-300) return;
        double eps = -MixmasterConstraintChange(y, v) / (2 * sum);
        if (!double.IsFinite(eps)) return;
        v[3] += eps; v[4] += eps; v[5] += eps;
    }

    /// <summary>δH along <paramref name="v"/>, from H = α̇β̇ + β̇γ̇ + γ̇α̇ − ¼P: ∂H/∂(ln a) = a²(b² + c² − a²)
    /// and ∂H/∂α̇ = β̇ + γ̇, and so on round the three axes.</summary>
    public static double MixmasterConstraintChange(ReadOnlySpan<double> y, ReadOnlySpan<double> v)
    {
        double a2 = Math.Exp(2 * y[0]), b2 = Math.Exp(2 * y[1]), c2 = Math.Exp(2 * y[2]);
        return a2 * (b2 + c2 - a2) * v[0] + b2 * (c2 + a2 - b2) * v[1] + c2 * (a2 + b2 - c2) * v[2]
             + (y[4] + y[5]) * v[3] + (y[5] + y[3]) * v[4] + (y[3] + y[4]) * v[5];
    }
}
