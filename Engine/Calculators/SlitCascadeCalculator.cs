// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SlitCascadeCalculator.cs
//
// Slit cascade (#1569, double-slit epic #1565 S3; design:
// Docs/Technical/DoubleSlit-Fractal-RnD.md §4). A recursive aperture: every
// slit is replaced by N smaller children at scale r, and each child transmits
// the share of power that the parent's two-slit fringe pattern puts at its
// position — "the fringe becomes the next slit". The image is the far-field
// (Fraunhofer) diffraction pattern of that aperture, or the aperture itself.
//
// Aperture (units: the level-0 aperture is the square [−1, 1]²). Level-n
// children of a slit centred at 0 sit at offsets rⁿ·bᵢ, with
//
//     bᵢ = (1 − r)·eᵢ,  eᵢ = Line: ((2i/(N−1)) − 1, 0)
//                            Ring: (cos 2πi/N, sin 2πi/N)
//
// and carry amplitude √pᵢ, where pᵢ is the parent's two-slit intensity at the
// child's x position (fringes run along x), normalised to Σ pᵢ = 1:
//
//     I₀(x) = sinc²(π·w·x/λ) · cos²(π·d·x/λ)       (sinc t = sin t / t)
//
// d = slit separation, w = slit width, λ = wavelength (the screen distance is
// folded into λ: only λ·L appears). A child on a dark fringe gets pᵢ = 0 and
// drops out — dark fringes delete branches. With a symmetric slit pair (N = 2)
// both weights are equal and the cascade is a plain Cantor set; N ≥ 3 is needed
// for the weights to differ (design §4.1).
//
// Far field. Because every level is a scaled copy, the Fourier transform
// factorises exactly into one array factor per level times the transform of
// the leaf square (half-size r^D) — the structure-factor result for Cantor
// gratings (Bak, Kim, Kim, Soh & Yee, arXiv:physics/9802007; Allain & Cloitre,
// Phys. Rev. B 33, 1986):
//
//     A(u) = S(r^D·u) · Π_{n=0}^{D−1} F(rⁿ·u),   F(u) = Σᵢ √pᵢ·e^{−2πi·bᵢ·u}
//     S(u) = sinc(2π·u_x) · sinc(2π·u_y)
//
// O(D·N) per pixel — no aperture sampling, no FFT. The image is normalised by
// I(0) = (Σ√pᵢ)^{2D}, so I(u)/I(0) ∈ [0, 1] (every coefficient is positive), and
// shown on a log scale over SlitCascadeDynamicRange decades.
//
// Views (SlitCascadeView): Intensity (log I/I₀), Phase (arg A in turns), and
// Aperture — the weighted measure itself: a point's address is found by
// walking the levels, and its brightness is Π pᵢ/max p over the levels (log
// scale), 0 outside the aperture.
//
// Angular momentum sets the filament (#1572, epic S5; design §6). Light with
// phase e^{iℓφ} carries orbital angular momentum and has a dark phase
// singularity on its axis (Allen, Beijersbergen, Spreeuw & Woerdman, Phys.
// Rev. A 45, 1992). On the Ring layout each level-n child at angle φᵢ = 2πi/N
// gets the constant phase e^{iℓₙφᵢ}, so the level's array factor becomes
//
//     F(u) = Σᵢ √pᵢ · e^{iℓₙφᵢ} · e^{−2πi·bᵢ·u}
//
// and the exact product of §4.2 still holds. With ℓₙ = SlitCascadeCharge and
// SlitCascadeChargePattern: Constant ℓₙ = ℓ, Alternating ℓₙ = (−1)ⁿℓ, Ramp
// ℓₙ = (n + 1)ℓ. Near u = 0 the Jacobi–Anger expansion of F keeps only the
// Bessel orders m ≡ −ℓₙ (mod N), so with equal shares each level has a vortex
// of charge ℓₙ reduced into (−N/2, N/2] at the centre (none when the reduced
// charge is exactly N/2: two orders tie), and the windings add over levels.
// Unequal shares move the vortices off centre but keep their charges. A slit
// pair cannot carry a vortex (e^{iℓφ} = ±1), and the Line layout has no angle,
// so the charge applies to Ring only. Closest prior art: the devil's vortex
// lens (Furlan, Giménez, Calatayud & Monsoriu, Opt. Express 17, 2009), a
// Cantor-function phase plus a spiral phase making a self-similar chain of
// vortices along the axis; the cascade nests them in the transverse plane.
//
// Probability sets the dimension (#1571, epic S4; design §5). The aperture
// measure is self-similar with equal ratios r, so its generalized (Rényi)
// dimensions (Hentschel & Procaccia, Physica D 8, 1983) and f(α) spectrum
// (Halsey, Jensen, Kadanoff, Procaccia & Shraiman, Phys. Rev. A 33, 1986) are
// closed form:
//
//     D_q = log Σ pᵢ^q / ((q − 1)·log r),   D₁ = Σ pᵢ log pᵢ / log r,
//     D₀ = log N_eff / log(1/r)             (N_eff = children with pᵢ > 0)
//
// so λ, d and w set the fringes, the fringes set pᵢ, and pᵢ sets D_q. The
// status bar shows D₀, D₁, D₂ and D_q (q = SlitCascadeQ). The formulas assume
// the children don't overlap (the open set condition); when they do, the
// label says so, since the numbers are then only similarity dimensions.
//
// Two more aperture views colour each point by its address i₁…i_D:
//   HolderAlpha: α = log(p_{i₁}⋯p_{i_D}) / log(r^D), mapped from [α_min, α_max]
//                (α_min = log p_max / log r, α_max = log p_min / log r);
//   Spectrum:    f(α) = log(D! / Π kᵢ!) / (D·log(1/r)), kᵢ = how often child i
//                occurs in the address — the exact depth-D count of leaves that
//                share this point's α, as a dimension; mapped over [0, D₀].
//
// Domain view (#1592): amplitude and phase in one image, as in the phase portraits
// of complex functions (Wegert, Visual Complex Functions, 2012). Hue = arg A on the
// colour-blind-safe Phase Wheel (PhaseWheelBlueAmberMap), brightness = the log
// intensity t above (so vortex cores go dark). The SmoothBuffer keeps t for Relief;
// the colour theme is not used.
//
// Per-level which-path (#1600). The which-path rule of the dual-orbit views (#1567;
// Feynman Lectures III §1-6: watching which slit removes the cross terms) applied to
// one level of the cascade: mark level n with a which-path state of overlap 1 − ηₙ
// between different children. Every leaf amplitude is a product of per-level terms,
// so the intensity is a double sum over leaf pairs whose cross terms pick up a factor
// (1 − ηₙ) at every level where the two addresses differ, and that sum factorises
// level by level exactly as the amplitude does:
//
//     I(u) = |S(r^D·u)|² · Π_n [ (1 − ηₙ)·|F(rⁿu)|² + ηₙ·Σᵢ pᵢ ]      (Σᵢ pᵢ = 1)
//
// ηₙ = 0 keeps the level's fringes, ηₙ = 1 adds its children as intensities, so that
// level's factor is flat and its fringes wash out while the other levels keep theirs.
// Normalised by the same bound as the coherent image, Π_n [(1 − ηₙ)(Σ√pᵢ)² + ηₙ].
// ηₙ = SlitCascadeWhichPath at the levels picked by SlitCascadeWhichPathPattern
// (Constant, Ramp ηₙ = η(n+1)/D, DeepOnly n ≥ L, ShallowOnly n < L, Chosen bit mask).
// When every ηₙ is 0 the plain amplitude path runs (byte-identical). A mixed state
// has no single phase: the Phase and Domain views show the phase of the coherent part,
// S · Π_{ηₙ<1} F(rⁿu) (each partly coherent level's cross terms keep arg F; a fully
// marked level contributes no phase). The aperture views are unchanged.
//
// Pixel ↔ plane: the standard (4/W)/Zoom pitch round (CenterX, CenterY); the
// screen view's plane is the spatial frequency u, the aperture view's is x.

using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog;

public sealed class SlitCascadeCalculator : IFractalCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, FracturingFog.Render.IFrameReadoutSource, IHeightFieldSource
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    /// <summary>The view's value mapped onto [0, MaxIterations] (log intensity,
    /// phase turns or log aperture mass); 0 = dark / outside. Drives every
    /// SmoothBuffer theme and the Relief-3D height path.</summary>
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();

    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public double Zoom { get; set; } = 0.25;
    public int MaxIterations { get; set; } = 400;
    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();
    public bool SupportsZoomPan => true;

    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>#1814 — adaptive anti-aliasing (Supersampling.AccumulateAlt): with a mask
    /// (Width × Height bytes) Calculate computes only the pixels whose byte is non-zero; the
    /// others keep their buffer contents.</summary>
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    /// <summary>Each pixel is its own far-field sum; the detections and the contour lines are drawn from the whole frame.</summary>
    public bool MaskExact => FractalParameters.SlitCascadeView != SlitCascadeView.Detections
        && !(FractalParameters.SlitCascadeView == SlitCascadeView.Domain && FractalParameters.SlitCascadeDomainContours != DomainContourMode.Off);

    public const int MinChildren = 2, MaxChildren = 16, MinDepth = 1, MaxDepth = 12;

    public SlitCascadeCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        ColorBuffer = new uint[width * height];
        SmoothBuffer = new float[width * height];
    }

    /// <summary>The resolved cascade: child offsets bᵢ and power shares pᵢ (Σ = 1).</summary>
    public readonly record struct Cascade(double Ratio, int Depth, double[] Bx, double[] By, double[] P,
        double[] Phi, int[] Charges);

    /// <summary>The per-level charges ℓₙ for a charge ℓ and pattern (#1572).</summary>
    public static int[] LevelCharges(int ell, SlitCascadeChargePattern pattern, int depth)
    {
        var q = new int[depth];
        for (int n = 0; n < depth; n++)
            q[n] = pattern switch
            {
                SlitCascadeChargePattern.Alternating => (n % 2 == 0) ? ell : -ell,
                SlitCascadeChargePattern.Ramp => (n + 1) * ell,
                _ => ell,
            };
        return q;
    }

    /// <summary>A charge ℓ reduced into (−N/2, N/2]: the vortex an N-child ring
    /// with phases e^{iℓφᵢ} actually carries (#1572).</summary>
    public static int ReducedCharge(int ell, int n)
    {
        int m = ((ell % n) + n) % n;
        return 2 * m > n ? m - n : m;
    }

    /// <summary>Two-slit fringe intensity I₀(x) = sinc²(πwx/λ)·cos²(πdx/λ) (header).</summary>
    public static double FringeIntensity(double x, double separation, double width, double wavelength)
    {
        double s = Sinc(Math.PI * width * x / wavelength);
        double c = Math.Cos(Math.PI * separation * x / wavelength);
        return s * s * c * c;
    }

    /// <summary>Builds the cascade from the parameters (clamped to their ranges).</summary>
    public static Cascade Build(FractalParameters p)
    {
        int n = Math.Clamp(p.SlitCascadeChildren, MinChildren, MaxChildren);
        int depth = Math.Clamp(p.SlitCascadeDepth, MinDepth, MaxDepth);
        double r = Math.Clamp(Finite(p.SlitCascadeRatio, 0.3), 0.01, 0.5);
        double lambda = Math.Max(1e-6, Finite(p.SlitCascadeWavelength, 0.6));
        double d = Finite(p.SlitCascadeSeparation, 1.0), w = Math.Max(0.0, Finite(p.SlitCascadeWidth, 0.2));
        var bx = new double[n]; var by = new double[n]; var pw = new double[n];
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            double ex, ey;
            if (p.SlitCascadeLayout == SlitCascadeLayout.Ring) { double a = 2.0 * Math.PI * i / n; ex = Math.Cos(a); ey = Math.Sin(a); }
            else { ex = 2.0 * i / (n - 1) - 1.0; ey = 0.0; }
            bx[i] = (1.0 - r) * ex; by[i] = (1.0 - r) * ey;
            pw[i] = FringeIntensity(bx[i], d, w, lambda);
            sum += pw[i];
        }
        // A share below 1e-12 of the brightest is a dark fringe: cos(π/2) evaluates
        // to ~6e-17, not 0, and would otherwise keep a dead branch in N_eff (#1571).
        double pPeak = 0;
        foreach (double v in pw) pPeak = Math.Max(pPeak, v);
        for (int i = 0; i < n; i++) if (pw[i] < 1e-12 * pPeak) { sum -= pw[i]; pw[i] = 0.0; }
        // Every child on a dark fringe: no light gets through; fall back to equal
        // shares so the image stays defined (a plain Cantor set).
        for (int i = 0; i < n; i++) pw[i] = sum > 1e-300 ? pw[i] / sum : 1.0 / n;
        // #1572 — vortex phases need an angle per child: Ring only.
        bool ring = p.SlitCascadeLayout == SlitCascadeLayout.Ring;
        var phi = new double[n];
        if (ring) for (int i = 0; i < n; i++) phi[i] = 2.0 * Math.PI * i / n;
        int ell = Math.Clamp(p.SlitCascadeCharge, -64, 64);
        var charges = ring ? LevelCharges(ell, p.SlitCascadeChargePattern, depth) : new int[depth];
        return new Cascade(r, depth, bx, by, pw, phi, charges);
    }

    /// <summary>Far-field amplitude A(u) (header), unnormalised: A(0) = (Σ√pᵢ)^D.</summary>
    public static Complex Amplitude(in Cascade c, double ux, double uy)
    {
        double re = 1.0, im = 0.0, scale = 1.0;
        int n = c.P.Length;
        for (int level = 0; level < c.Depth; level++)
        {
            double fr = 0.0, fi = 0.0;
            int charge = c.Charges[level];
            for (int i = 0; i < n; i++)
            {
                double a = c.P[i];
                if (a <= 0.0) continue;
                double amp = Math.Sqrt(a);
                double ph = -2.0 * Math.PI * scale * (c.Bx[i] * ux + c.By[i] * uy);
                if (charge != 0) ph += charge * c.Phi[i];   // #1572 vortex phase
                fr += amp * Math.Cos(ph); fi += amp * Math.Sin(ph);
            }
            double nr = re * fr - im * fi; im = re * fi + im * fr; re = nr;
            scale *= c.Ratio;
        }
        double leaf = Sinc(2.0 * Math.PI * scale * ux) * Sinc(2.0 * Math.PI * scale * uy);
        return new Complex(re * leaf, im * leaf);
    }

    /// <summary>The per-level which-path strengths ηₙ (#1600, header), or null when every
    /// level is fully coherent (the plain amplitude path then runs).</summary>
    public static double[]? LevelWhichPath(FractalParameters p, int depth)
    {
        double eta = double.IsFinite(p.SlitCascadeWhichPath) ? Math.Clamp(p.SlitCascadeWhichPath, 0.0, 1.0) : 0.0;
        if (eta <= 0.0 || depth < 1) return null;
        int cut = p.SlitCascadeWhichPathLevel, mask = p.SlitCascadeWhichPathMask;
        var e = new double[depth];
        bool any = false;
        for (int n = 0; n < depth; n++)
        {
            e[n] = p.SlitCascadeWhichPathPattern switch
            {
                SlitCascadeWhichPathPattern.Ramp => eta * (n + 1) / depth,
                SlitCascadeWhichPathPattern.DeepOnly => n >= cut ? eta : 0.0,
                SlitCascadeWhichPathPattern.ShallowOnly => n < cut ? eta : 0.0,
                SlitCascadeWhichPathPattern.Chosen => n < 31 && ((mask >> n) & 1) != 0 ? eta : 0.0,
                _ => eta,
            };
            any |= e[n] > 0.0;
        }
        return any ? e : null;
    }

    /// <summary>Far-field intensity with per-level which-path ηₙ (#1600, header),
    /// unnormalised; <paramref name="coherent"/> = the coherent part S·Π_{ηₙ&lt;1} F,
    /// whose phase the Phase / Domain views show.</summary>
    public static double MixedIntensity(in Cascade c, double[] eta, double ux, double uy, out Complex coherent)
    {
        double intensity = 1.0, re = 1.0, im = 0.0, scale = 1.0;
        int n = c.P.Length;
        for (int level = 0; level < c.Depth; level++)
        {
            double fr = 0.0, fi = 0.0, sumP = 0.0;
            int charge = c.Charges[level];
            for (int i = 0; i < n; i++)
            {
                double a = c.P[i];
                if (a <= 0.0) continue;
                sumP += a;
                double amp = Math.Sqrt(a);
                double ph = -2.0 * Math.PI * scale * (c.Bx[i] * ux + c.By[i] * uy);
                if (charge != 0) ph += charge * c.Phi[i];
                fr += amp * Math.Cos(ph); fi += amp * Math.Sin(ph);
            }
            double e = eta[level];
            intensity *= (1.0 - e) * (fr * fr + fi * fi) + e * sumP;
            if (e < 1.0) { double nr = re * fr - im * fi; im = re * fi + im * fr; re = nr; }
            scale *= c.Ratio;
        }
        double leaf = Sinc(2.0 * Math.PI * scale * ux) * Sinc(2.0 * Math.PI * scale * uy);
        coherent = new Complex(re * leaf, im * leaf);
        return intensity * leaf * leaf;
    }

    /// <summary>log₁₀ of the normalising peak Π_n [(1 − ηₙ)(Σ√pᵢ)² + ηₙ] (#1600); with
    /// every ηₙ = 0 it is the coherent 2D·log₁₀ Σ√pᵢ.</summary>
    public static double LogPeak(in Cascade c, double[]? eta)
    {
        double sumSqrt = 0.0;
        foreach (double q in c.P) sumSqrt += Math.Sqrt(q);
        if (eta == null) return 2.0 * c.Depth * Math.Log10(sumSqrt);
        double s = 0.0;
        for (int n = 0; n < c.Depth; n++) s += Math.Log10((1.0 - eta[n]) * sumSqrt * sumSqrt + eta[n]);
        return s;
    }

    /// <summary>The intensity the views use: |A|² when coherent (byte-identical to the
    /// plain path), else <see cref="MixedIntensity"/>; <paramref name="a"/> carries the phase.</summary>
    private static double FarField(in Cascade c, double[]? eta, double ux, double uy, out Complex a)
    {
        if (eta == null)
        {
            a = Amplitude(c, ux, uy);
            return a.Real * a.Real + a.Imaginary * a.Imaginary;
        }
        return MixedIntensity(c, eta, ux, uy, out a);
    }

    /// <summary>Aperture mass at x relative to the brightest leaf, in (0, 1]; 0 outside.</summary>
    public static double ApertureMass(in Cascade c, double x, double y)
    {
        double pMax = 0.0;
        foreach (double q in c.P) pMax = Math.Max(pMax, q);
        if (pMax <= 0.0) return 0.0;
        var counts = new int[c.P.Length];
        if (!Address(c, x, y, counts)) return 0.0;
        double mass = 1.0;
        for (int i = 0; i < counts.Length; i++)
            for (int k = 0; k < counts[i]; k++) mass *= c.P[i] / pMax;
        return mass;
    }

    /// <summary>Walks the levels from (x, y): true when the point lies in a leaf,
    /// with <paramref name="counts"/>[i] = how many levels chose child i (#1571).</summary>
    public static bool Address(in Cascade c, double x, double y, int[] counts)
        => Address(c, x, y, counts, out _, out _);

    /// <summary>As above, with the child chosen at the first and the last level
    /// (−1 when the point is off the set) (#1593).</summary>
    public static bool Address(in Cascade c, double x, double y, int[] counts, out int first, out int last)
    {
        first = last = -1;
        Array.Clear(counts);
        for (int level = 0; level < c.Depth; level++)
        {
            // Child squares have half-size r in the parent's frame [−1, 1]².
            int hit = -1;
            for (int i = 0; i < c.P.Length; i++)
                if (Math.Abs(x - c.Bx[i]) <= c.Ratio && Math.Abs(y - c.By[i]) <= c.Ratio && c.P[i] > 0.0) { hit = i; break; }
            if (hit < 0) { first = last = -1; return false; }
            if (level == 0) first = hit;
            last = hit;
            counts[hit]++;
            x = (x - c.Bx[hit]) / c.Ratio; y = (y - c.By[hit]) / c.Ratio;
        }
        return true;
    }

    /// <summary>Generalized dimension D_q of the cascade measure (header); q = 1
    /// is the information dimension, q = 0 the box dimension of the support.</summary>
    public static double GeneralizedDimension(in Cascade c, double q)
    {
        double logR = Math.Log(c.Ratio);
        if (Math.Abs(q - 1.0) < 1e-12)
        {
            double s = 0.0;
            foreach (double p in c.P) if (p > 0.0) s += p * Math.Log(p);
            return s / logR;
        }
        double sum = 0.0;
        foreach (double p in c.P) if (p > 0.0) sum += Math.Pow(p, q);
        return Math.Log(sum) / ((q - 1.0) * logR);
    }

    /// <summary>Coarse Hölder exponent α of an address (header).</summary>
    public static double Alpha(in Cascade c, int[] counts)
    {
        double logMass = 0.0;
        for (int i = 0; i < counts.Length; i++) if (counts[i] > 0) logMass += counts[i] * Math.Log(c.P[i]);
        return logMass / (c.Depth * Math.Log(c.Ratio));
    }

    /// <summary>Depth-D spectrum f(α) of an address: log of the number of leaves
    /// with the same child counts, as a dimension (header).</summary>
    public static double Spectrum(in Cascade c, int[] counts)
    {
        double logMultinomial = LogFactorial(c.Depth);
        foreach (int k in counts) logMultinomial -= LogFactorial(k);
        return logMultinomial / (c.Depth * Math.Log(1.0 / c.Ratio));
    }

    /// <summary>True when two children's squares overlap (the D_q formulas then
    /// give only similarity dimensions).</summary>
    public static bool ChildrenOverlap(in Cascade c)
    {
        for (int i = 0; i < c.P.Length; i++)
            for (int j = i + 1; j < c.P.Length; j++)
                if (c.P[i] > 0 && c.P[j] > 0 && Math.Abs(c.Bx[i] - c.Bx[j]) < 2 * c.Ratio && Math.Abs(c.By[i] - c.By[j]) < 2 * c.Ratio)
                    return true;
        return false;
    }

    /// <summary>Status-bar text: D₀, D₁, D₂ and D_q for the current cascade (#1571).</summary>
    public string? LastPrecisionLabel { get; private set; }
    string? FracturingFog.Render.IFrameReadoutSource.LastReadout => LastPrecisionLabel;   // #2272

    private static double LogFactorial(int n)
    {
        double s = 0.0;
        for (int k = 2; k <= n; k++) s += Math.Log(k);
        return s;
    }

    public void Calculate(CancellationToken ct)
    {
        int width = Width, height = Height;
        if (width < 1 || height < 1) return;
        var fp = FractalParameters;
        var cascade = Build(fp);
        var view = fp.SlitCascadeView;
        double decades = Math.Clamp(Finite(fp.SlitCascadeDynamicRange, 6.0), 0.5, 30.0);
        double sumSqrt = 0.0;
        foreach (double q in cascade.P) sumSqrt += Math.Sqrt(q);
        double logI0 = 2.0 * cascade.Depth * Math.Log10(sumSqrt);
        // #1600 — per-level which-path: null = fully coherent (the plain path, unchanged).
        double[]? eta = LevelWhichPath(fp, cascade.Depth);
        if (eta != null) logI0 = LogPeak(cascade, eta);

        // #1571 — the dimension readout, and the α / f(α) colour ranges.
        double qOrder = Finite(fp.SlitCascadeQ, 3.0);
        double d0 = GeneralizedDimension(cascade, 0), d1 = GeneralizedDimension(cascade, 1), d2 = GeneralizedDimension(cascade, 2);
        LastPrecisionLabel = FormattableString.Invariant(
            $"D0 {d0:F3}  D1 {d1:F3}  D2 {d2:F3}  Dq(q={qOrder:G3}) {GeneralizedDimension(cascade, qOrder):F3}")
            + (ChildrenOverlap(cascade) ? "  (children overlap: similarity dimensions)" : "");
        double pMaxAll = 0.0, pMinAll = double.MaxValue;
        foreach (double p in cascade.P) if (p > 0.0) { pMaxAll = Math.Max(pMaxAll, p); pMinAll = Math.Min(pMinAll, p); }
        double alphaMin = Math.Log(pMaxAll) / Math.Log(cascade.Ratio), alphaMax = Math.Log(pMinAll) / Math.Log(cascade.Ratio);
        double alphaSpan = alphaMax - alphaMin;

        double pitch = FracturingFog.ViewState.ViewCamera.PixelPitch(width, height, Zoom);   // #1974: the camera's scale
        double cx = CenterX, cy = CenterY;
        int maxIt = Math.Max(16, MaxIterations);
        var cm = ColorMap;
        cm.MaxIterations = maxIt;
        uint inSet = cm.InSetColor;
        var wave = cm as IWaveColorMap;   // #1593 — colours the theme-coloured views
        float[] smooth = SmoothBuffer; uint[] color = ColorBuffer;
        // #1598 — contour lines over the Domain view: side buffers, then DomainContours.
        var contours = view == SlitCascadeView.Domain ? fp.SlitCascadeDomainContours : DomainContourMode.Off;
        if (contours != DomainContourMode.Off) DomainContours.Ensure(ref _ctTurns, ref _ctK, ref _ctLog2, width * height);
        float[] ctTurns = _ctTurns, ctK = _ctK, ctLog2 = _ctLog2;
        double log2A0 = 0.5 * logI0 * Log2Of10;   // log₂ of the peak amplitude, the modulus reference
        // #1597 — white light: the Intensity view summed over K wavelengths. Wavelength
        // λ_k = λ·r_k (r_k = nm/550) re-weights the children AND scales the far field:
        // I_k(s) = |A_k(s / r_k)|² / r_k² (each wavelength carries the same power).
        var wlMode = view == SlitCascadeView.Intensity ? fp.SlitCascadeWhiteLight : WhiteLightMode.Off;
        WhiteLight? wl = null; Cascade[]? wlCascades = null;
        if (wlMode != WhiteLightMode.Off)
        {
            wl = new WhiteLight(fp.WhiteLightSamples);
            wlCascades = new Cascade[wl.Count];
            for (int k = 0; k < wl.Count; k++)
            {
                var pk = fp.Clone();
                pk.SlitCascadeWavelength = Finite(fp.SlitCascadeWavelength, 0.6) * wl.Ratio[k];
                wlCascades[k] = wl.Count == 1 ? cascade : Build(pk);
            }
        }
        // #1599 — Detections: the far-field intensity is the detection probability.
        bool detections = view == SlitCascadeView.Detections;
        if (detections && _detWeights.Length != width * height) { _detWeights = new double[width * height]; DetectionCounts = new int[width * height]; }
        double[] detW = _detWeights;
        byte[]? aaMask = PixelMask is { } aaPm && aaPm.Length == width * height ? aaPm : null;   // #1814

        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            var counts = new int[cascade.P.Length];
            var wlI = wl != null ? new double[wl.Count] : null;
            double py = cy + (y - height * 0.5) * pitch;
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                if (aaMask != null && aaMask[row + x] == 0) continue;   // #1814
                double px = cx + (x - width * 0.5) * pitch;
                double t;   // value in [0, 1]; ≤ 0 = dark
                if (view == SlitCascadeView.Aperture)
                {
                    double m = ApertureMass(cascade, px, py);
                    t = m > 0.0 ? 1.0 + Math.Log10(m) / decades : 0.0;
                }
                else if (view is SlitCascadeView.HolderAlpha or SlitCascadeView.Spectrum)
                {
                    if (!Address(cascade, px, py, counts)) t = 0.0;
                    else if (view == SlitCascadeView.HolderAlpha)
                        t = Math.Max(1e-9, alphaSpan > 1e-12 ? (Alpha(cascade, counts) - alphaMin) / alphaSpan : 0.5);
                    else
                        t = Math.Max(1e-9, d0 > 1e-12 ? Spectrum(cascade, counts) / d0 : 1.0);
                }
                else if (wl != null)
                {
                    for (int k = 0; k < wl.Count; k++)
                    {
                        double r = wl.Ratio[k];
                        wlI![k] = FarField(wlCascades![k], eta, px / r, py / r, out _) / (r * r);
                    }
                    double ieff = wl.EffectiveIntensity(wlI);
                    double tw = ieff > 0.0 ? 1.0 + (Math.Log10(ieff) - logI0) / decades : 0.0;
                    int wi = row + x;
                    if (!(tw > 0.0)) { smooth[wi] = 0f; color[wi] = inSet; continue; }
                    smooth[wi] = (float)(Math.Min(1.0, tw) * maxIt);
                    color[wi] = wl.Colour(wlI, tw, wlMode);
                    continue;
                }
                else if (detections)
                {
                    detW[row + x] = FarField(cascade, eta, px, py, out _);
                    continue;
                }
                else if (view == SlitCascadeView.Domain)
                {
                    double mag2 = FarField(cascade, eta, px, py, out var a);
                    double ti = mag2 > 0.0 ? Math.Clamp(1.0 + (Math.Log10(mag2) - logI0) / decades, 0.0, 1.0) : 0.0;
                    int di = row + x;
                    smooth[di] = (float)(ti * maxIt);
                    color[di] = PhaseWheelBlueAmberMap.ColorAt(a.Phase / (2.0 * Math.PI), ti);
                    if (contours != DomainContourMode.Off)
                    {
                        ctTurns[di] = mag2 > 0.0 ? (float)(a.Phase / (2.0 * Math.PI)) : float.NaN;
                        ctK[di] = (float)ti;
                        ctLog2[di] = ti > 0.0 ? (float)(0.5 * Math.Log2(mag2) - log2A0) : float.NaN;
                    }
                    continue;
                }
                else
                {
                    double mag2 = FarField(cascade, eta, px, py, out var a);
                    if (view == SlitCascadeView.Phase)
                    {
                        t = a.Phase / (2.0 * Math.PI);
                        t -= Math.Floor(t);
                        t = Math.Max(t, 1e-9);   // phase 0 is a colour, not "dark"
                    }
                    else
                    {
                        t = mag2 > 0.0 ? 1.0 + (Math.Log10(mag2) - logI0) / decades : 0.0;
                    }
                }
                int idx = row + x;
                if (wave != null)   // #1593 — the theme sees every pixel, dark ones too
                {
                    float sw = t > 0.0 ? (float)(Math.Min(1.0, t) * maxIt) : 0f;
                    if (view == SlitCascadeView.Phase && sw >= maxIt) sw = (float)(1e-9 * maxIt);
                    smooth[idx] = sw;
                    color[idx] = (uint)wave.MapWave(WaveAt(cascade, eta, px, py, counts, wave.Needs, logI0, decades, alphaMin, alphaMax));
                    continue;
                }
                if (!(t > 0.0)) { smooth[idx] = 0f; color[idx] = inSet; continue; }
                float s = (float)(Math.Min(1.0, t) * maxIt);
                // #1591 — a phase a hair below 1 (≡ 0) rounds up to maxIt, which themes
                // read as "in the set" (black): wrap it to the bottom of the wheel.
                if (view == SlitCascadeView.Phase && s >= maxIt) s = (float)(1e-9 * maxIt);
                smooth[idx] = s;
                color[idx] = (uint)cm.Map(s, 0f, maxIt);
            }
        });
        if (contours != DomainContourMode.Off)
            DomainContours.Apply(color, ctTurns, ctK, ctLog2, width, height, contours, fp.SlitCascadeContourCount, ct);
        if (detections)
        {
            DetectionBuildUp.Sample(detW, fp.DetectionCount, fp.DetectionSeed, DetectionCounts, ct);
            DetectionBuildUp.Paint(DetectionCounts, width, height, fp.DetectionDotRadius, fp.DetectionGain, color, smooth, maxIt, ct);
        }
    }

    /// <summary>#1593 — the wave sample at (x, y): the far field (intensity as a fraction
    /// of the peak, the Intensity view's level, the phase) and the aperture address
    /// (α, f(α), the α range, on-set, first / last child), each only when the theme
    /// reads it. Both use the pixel's coordinates, as the views do.</summary>
    public static WaveSample WaveAt(in Cascade c, double[]? eta, double x, double y, int[] counts, WaveInputs needs,
        double logI0, double decades, double alphaMin, double alphaMax)
    {
        var w = new WaveSample { Children = c.P.Length, AlphaMin = alphaMin, AlphaMax = alphaMax, FirstChild = -1, LastChild = -1 };
        if ((needs & WaveInputs.Field) != 0)
        {
            double mag2 = FarField(c, eta, x, y, out var a);
            if (mag2 > 0.0)
            {
                double lg = Math.Log10(mag2) - logI0;
                w.Intensity = Math.Min(1.0, Math.Pow(10.0, lg));
                w.Level = Math.Clamp(1.0 + lg / decades, 0.0, 1.0);
                double turns = a.Phase / (2.0 * Math.PI);
                turns -= Math.Floor(turns);
                w.Phase = turns >= 1.0 ? 0.0 : turns;
            }
        }
        if ((needs & WaveInputs.Address) != 0 && Address(c, x, y, counts, out int first, out int last))
        {
            w.OnSet = 1.0;
            w.Alpha = Alpha(c, counts);
            w.FAlpha = Spectrum(c, counts);
            w.FirstChild = first; w.LastChild = last;
        }
        return w;
    }

    // #1599 — detection weights (|A|² per pixel) and the last build-up's per-pixel counts.
    private double[] _detWeights = Array.Empty<double>();
    /// <summary>Detections view: how many detections landed on each pixel in the last render (#1599).</summary>
    public int[] DetectionCounts { get; private set; } = Array.Empty<int>();

    private const double Log2Of10 = 3.321928094887362;
    private float[] _ctTurns = Array.Empty<float>(), _ctK = Array.Empty<float>(), _ctLog2 = Array.Empty<float>();   // #1598

    private static double Sinc(double t) => Math.Abs(t) < 1e-8 ? 1.0 - t * t / 6.0 : Math.Sin(t) / t;
    private static double Finite(double v, double fallback) => double.IsFinite(v) ? v : fallback;
}
