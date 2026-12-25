// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SandboxCalculator.cs
//
// Escape-time renderer driven by SandboxExpression — a restricted expression
// DSL that has no access to the BCL (no File.IO, no reflection, no P/Invoke).
// Mirrors UserEquationCalculator's pixel loop but swaps the Roslyn script
// delegate for an interpreter walking a parsed AST.

using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog;

public sealed class SandboxCalculator : IFractalCalculator, FracturingFog.Rendering.IAdaptiveAaCalculator, ISupportsHistogramEq
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] ColorBuffer { get; private set; } = Array.Empty<uint>();

    // #845 — histogram-equalization buffers. SmoothBuffer holds the per-pixel
    // smooth (continuous) iteration count of escaped pixels (0 for in-set);
    // IterationBuffer stamps escaped pixels with their iter and in-set pixels
    // with MaxIterations so HE recolors only the escaped population. Sandbox
    // colours escaped pixels via the five-parameter ColorMap.Map (no final-Z /
    // derivative), so the equalizer is fed null final-Z buffers.
    public float[] SmoothBuffer { get; private set; } = Array.Empty<float>();
    public int[] IterationBuffer { get; private set; } = Array.Empty<int>();

    // Phase 11 — surface normals via numerical Jacobian. Same pattern as
    // UserEquationCalculator (parallel-perturbation trajectory + Hubbard-
    // Douady at escape). Empty/zero for in-set pixels; 3D Phong themes
    // pick them up via the five-parameter ColorMap.Map overload.
    public float[] NormalXBuffer { get; private set; } = Array.Empty<float>();
    public float[] NormalYBuffer { get; private set; } = Array.Empty<float>();

    public double CenterX { get; set; } = 0.0;
    public double CenterY { get; set; } = 0.0;
    public double Zoom { get; set; } = 1.0;
    public int MaxIterations { get; set; } = 256;

    /// <summary>#96/#382 — global interior alpha (0..255). Scales the alpha of
    /// the in-set colour so the interior can composite over the chosen
    /// <c>Interior2DBackground</c>. 255 = opaque (bit-identical to before). Set
    /// from <c>FractalParameters.InteriorAlpha</c> by the render host / poster
    /// builder, mirroring the Mandelbrot canonical path.</summary>
    public int InteriorAlpha { get; set; } = 255;

    public QualityPreset Quality { get; set; } = QualityPreset.Standard;
    public IColorMap ColorMap { get; set; } = new HsvPalette();

    public bool SupportsZoomPan => true;

    public FractalParameters FractalParameters { get; set; } = new();

    /// <summary>#1814 — adaptive anti-aliasing (Supersampling.AccumulateAlt): with a mask
    /// (Width × Height bytes) Calculate computes only the pixels whose byte is non-zero; the
    /// others keep their buffer contents.</summary>
    public byte[]? PixelMask { get; set; }
    public FracturingFog.Rendering.AdaptiveAa AdaptiveAa => FracturingFog.Rendering.AdaptiveAa.From(FractalParameters);
    /// <summary>Each pixel is computed from its own coordinate alone.</summary>
    public bool MaskExact => true;
    int[]? FracturingFog.Rendering.IAdaptiveAaCalculator.AdaptiveAaIterations => IterationBuffer;

    /// <summary>Most recent compile error, or empty string when last compile succeeded.</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>True if last compile produced a usable expression.</summary>
    public bool IsCompiled => _compiled != null;

    private SandboxExpression? _compiled;
    private string _compiledSource = string.Empty;

    // #859 — optional non-modulus bailout condition (shared FractalParameters
    // field with the User Equation path). Parsed/cached lazily.
    private SandboxExpression? _condSbx;
    private string _condSource = string.Empty;

    public SandboxCalculator(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        Width = width;
        Height = height;
        int n = width * height;
        ColorBuffer = new uint[n];
        NormalXBuffer = new float[n];
        NormalYBuffer = new float[n];
        SmoothBuffer = new float[n];     // #845 — HE smooth source
        IterationBuffer = new int[n];    // #845 — HE escaped-pixel classifier
    }

    public void Compile(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            _compiled = null;
            LastError = "Source is empty";
            return;
        }

        try
        {
            _compiled = SandboxExpression.Parse(source);
            _compiledSource = source;
            LastError = string.Empty;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _compiled = null;
        }
    }

    /// <summary>#1979 — stop a pixel whose orbit repeats its state bit for bit (<see cref="OrbitRepeat"/>): it
    /// is in set at any cap. On by default; every buffer is byte-identical either way.</summary>
    public bool Periodicity { get; set; } = true;

    private long _periodicPixels;

    /// <summary>#1979 — the pixels of the last frame that the check stopped.</summary>
    public long LastPeriodicPixels => Interlocked.Read(ref _periodicPixels);

    public void Calculate(CancellationToken ct = default)
    {
        Interlocked.Exchange(ref _periodicPixels, 0);
        if (_compiled == null)
        {
            if (!string.IsNullOrWhiteSpace(FractalParameters.SandboxSource)
                && FractalParameters.SandboxSource != _compiledSource)
            {
                Compile(FractalParameters.SandboxSource!);
            }
        }

        var expr = _compiled;
        if (expr == null)
        {
            Array.Clear(ColorBuffer);
            uint bg = ColorMap.InSetColor;
            for (int i = 0; i < ColorBuffer.Length; i++) ColorBuffer[i] = bg;
            Array.Fill(IterationBuffer, MaxIterations);   // #845 — nothing escaped
            return;
        }

        ColorMap.MaxIterations = MaxIterations;
        double scale = (3.5 / Math.Max(Width, Height)) / Zoom;
        int maxIt = MaxIterations;
        double centerX = CenterX;
        double centerY = CenterY;
        int width = Width;
        int height = Height;
        // #541 — escape radius from FractalParameters (0 = legacy |z|² = 1024).
        double bailout2 = FractalParameters.EscapeRadius > 0.0
            ? FractalParameters.EscapeRadius * FractalParameters.EscapeRadius
            : 1024.0;

        // #859 — non-modulus bailout condition (parity with the User Equation
        // path). Parsed lazily from the shared FractalParameters field. When
        // "replaces modulus" is set the condition is the SOLE escape test.
        string condSrc = FractalParameters.UserEquationBailoutCondition?.Trim() ?? string.Empty;
        if (condSrc != _condSource)
        {
            _condSource = condSrc;
            if (condSrc.Length == 0) _condSbx = null;
            else { try { _condSbx = SandboxExpression.Parse(condSrc); } catch { _condSbx = null; } }
        }
        var cond = _condSbx;
        bool replacesModulus = FractalParameters.UserEquationBailoutReplacesModulus && cond != null;
        double effBailout2 = replacesModulus ? double.PositiveInfinity : bailout2;

        // P5: gate orbit sampling once. Non-orbit themes pay nothing.
        var orbitMap = ColorMap as IOrbitAwareColorMap;

        // #382: pre-scale the in-set colour's alpha by the global InteriorAlpha
        // knob once (multiplies any alpha the theme's InSetColor already carries),
        // then write it at every in-set pixel. InteriorAlpha == 255 leaves the
        // colour bit-identical.
        uint inSet = ColorMap.InSetColor;
        if (InteriorAlpha < 255)
        {
            uint a = (inSet >> 24) & 0xFFu;
            uint na = (a * (uint)InteriorAlpha) / 255u;
            inSet = (inSet & 0x00FFFFFFu) | (na << 24);
        }

        // #1979 — the state is z, or (z, prev); a formula that reads the iteration number has none.
        bool cycles = Periodicity && !expr.ReadsIteration && cond?.ReadsIteration != true;
        bool stateHasPrev = expr.ReadsPrev || cond?.ReadsPrev == true;
        byte[]? aaMask = PixelMask is { } aaPm && aaPm.Length == width * height ? aaPm : null;   // #1814
        // #2127 — maps with no fixed degree, and steps that leave double range (see UserEquationCalculator).
        var escape = new EquationEscape(expr, null, effBailout2, FractalParameters.UserEquationSmoothing, replacesModulus);

        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, () => expr.NewEnv(),
            (y, _, env) =>
            {
                if (ct.IsCancellationRequested) return env;
                double cy = centerY + (y - height * 0.5) * scale;
                int rowBase = y * width;
                long stopped = 0;   // #1979
                // #859 — per-row scratch env for the bailout condition (only
                // allocated when a condition is set).
                var condEnv = cond?.NewEnv();
                bool Cond(Complex zz, Complex cc, int it, Complex pv)
                {
                    var r = cond!.EvalStep(zz, cc, it, condEnv!, pv);
                    return r.Real != 0.0 || r.Imaginary != 0.0;
                }
                // #2127 — the last iterates, as EquationEscape takes them (this calculator differences the values).
                static EscapeOrbit End(int n, Complex cc, Complex z0, Complex z1, Complex z2, double step, Complex p0, Complex p1, Complex p2)
                    => new() { Iter = n, C = cc, Z = z0, Z1 = z1, Z2 = z2, HasDerivative = true, Step = step, ZP = p0, ZP1 = p1, ZP2 = p2 };
                for (int x = 0; x < width; x++)
                {
                    if (aaMask != null && aaMask[rowBase + x] == 0) continue;   // #1814
                    double cx = centerX + (x - width * 0.5) * scale;
                    var c = new Complex(cx, cy);
                    double h = UserEquationCalculator.JacobianStep(scale, cx, cy);   // #1931 — pixel-scaled step
                    var cP = new Complex(cx + h, cy);
                    var z = Complex.Zero;
                    var zP = Complex.Zero;
                    Complex prevZ = Complex.Zero, prevZP = Complex.Zero;   // #543 z_{n-1}
                    Complex prev2Z = Complex.Zero, prev2ZP = Complex.Zero;   // #2127 z_{n-2}
                    bool lost = false;                                     // #2127: an iterate that could not be put right
                    OrbitAccumulator acc = default;
                    if (orbitMap != null) orbitMap.InitOrbit(out acc);
                    var rep = OrbitRepeat4.Start();   // #1979
                    int iter;
                    for (iter = 0; iter < maxIt; iter++)
                    {
                        double r2 = z.Real * z.Real + z.Imaginary * z.Imaginary;
                        if (r2 >= effBailout2 || (replacesModulus && double.IsNaN(r2))) break;
                        if (!lost && EquationEscape.Broken(r2, zP))   // #2127
                        {
                            var o = End(iter, c, z, prevZ, prev2Z, h, zP, prevZP, prev2ZP);
                            if (escape.Mend(ref o, out lost)) break;
                            z = o.Z; zP = o.ZP;
                        }
                        // Sample BEFORE update; skip iter==0 (z_0 = 0 has no arg).
                        if (orbitMap != null && iter > 0)
                            orbitMap.Sample(ref acc, z.Real, z.Imaginary, cx, cy, iter);
                        // #859 — non-modulus/convergence bailout condition. Sandbox
                        // has no interior path, so a trigger is an exterior escape.
                        if (cond != null && Cond(z, c, iter, prevZ)) break;
                        try
                        {
                            // #543 — pass z_{n-1} to the `prev` slot; advance prev
                            // to the current z before overwriting (CalcGen order).
                            var zn = expr.EvalStep(z, c, iter, env, prevZ);
                            var zpn = expr.EvalStep(zP, cP, iter, env, prevZP);
                            prev2Z = prevZ; prev2ZP = prevZP;
                            prevZ = z; prevZP = zP;
                            z = zn; zP = zpn;
                        }
                        catch { iter = maxIt; break; }
                        if (cycles && (iter & OrbitRepeat.StrideMask) == OrbitRepeat.StrideMask
                            && (stateHasPrev ? rep.Hit(z.Real, z.Imaginary, prevZ.Real, prevZ.Imaginary) : rep.Hit(z.Real, z.Imaginary, 0, 0)))
                        { iter = maxIt; stopped++; break; }
                    }
                    int idx = rowBase + x;
                    if (iter >= maxIt)
                    {
                        ColorBuffer[idx] = inSet;   // #382: alpha pre-scaled above
                        IterationBuffer[idx] = maxIt;   // #845 — in-set: HE skips
                        SmoothBuffer[idx] = 0f;
                        NormalXBuffer[idx] = 0f;
                        NormalYBuffer[idx] = 0f;
                    }
                    else
                    {
                        double mag = Math.Sqrt(z.Real * z.Real + z.Imaginary * z.Imaginary);
                        float smooth = (float)(iter + 1.0 - Math.Log2(Math.Max(1e-10, Math.Log2(Math.Max(mag, 1.0 + 1e-10)))));

                        // Hubbard-Douady normal from numerical dz/dc.
                        double dzdcR = (zP.Real - z.Real) / h;
                        double dzdcI = (zP.Imaginary - z.Imaginary) / h;
                        double u = z.Real * dzdcR + z.Imaginary * dzdcI;
                        double v = -(z.Real * dzdcI - z.Imaginary * dzdcR);
                        double m = Math.Sqrt(u * u + v * v);
                        float nx, ny;
                        if (m > 1e-12) { nx = (float)(u / m); ny = (float)(v / m); }
                        else { nx = 0f; ny = 0f; }
                        if (escape.Needed(z, new Complex(dzdcR, dzdcI), m))   // #2127
                        {
                            var r = escape.Read(End(iter, c, z, prevZ, prev2Z, h, zP, prevZP, prev2ZP),
                                new EscapeReading { Smooth = smooth, Nx = nx, Ny = ny }, m);
                            (smooth, nx, ny) = (r.Smooth, r.Nx, r.Ny);
                        }
                        NormalXBuffer[idx] = nx;
                        NormalYBuffer[idx] = ny;
                        IterationBuffer[idx] = iter;      // #845 — escaped: HE-eligible
                        SmoothBuffer[idx] = smooth;

                        ColorBuffer[idx] = orbitMap != null
                            ? (uint)orbitMap.MapWithOrbit(smooth, 0f, maxIt, nx, ny, in acc)
                            : (uint)ColorMap.Map(smooth, 0f, maxIt, nx, ny);
                    }
                }
                if (stopped != 0) Interlocked.Add(ref _periodicPixels, stopped);
                return env;
            },
            _ => { });
    }

    // ── #845 histogram equalization (DSL escape-time) — see UserEquationCalculator ──
    // Recolours only plain smooth-escaped pixels; inert under orbit-trap themes.

    public bool BuildHistogramCdf(out double[]? cdf, out int bins, out int sourceMaxIter)
    {
        sourceMaxIter = MaxIterations;
        if (ColorMap is IOrbitAwareColorMap) { cdf = null; bins = 0; return false; }
        return HistogramEqualizer.BuildCdf(
            Width, Height, MaxIterations, IterationBuffer, SmoothBuffer, out cdf, out bins);
    }

    public void ApplyHistogramEqualization(double strength)
    {
        if (!BuildHistogramCdf(out double[]? cdf, out int bins, out int sourceMaxIter)) return;
        ApplyHistogramEqualizationWithCdf(cdf!, bins, sourceMaxIter, strength);
    }

    public void ApplyHistogramEqualizationWithCdf(double[] cdf, int bins, int sourceMaxIter, double strength)
        => ApplyHistogramEqualizationWithCdf(cdf, bins, sourceMaxIter, strength, 0.0, out _, out _);

    public void ApplyHistogramEqualizationWithCdf(
        double[] cdf, int bins, int sourceMaxIter, double strength, double ditherIterStrength,
        out long escapedCount, out long saturatedCount)
    {
        if (ColorMap is IOrbitAwareColorMap) { escapedCount = 0; saturatedCount = 0; return; }
        DslHistogramEqualizer.ApplyWithCdf(
            ColorBuffer, Width, Height, MaxIterations, ColorMap,
            IterationBuffer, SmoothBuffer, NormalXBuffer, NormalYBuffer,
            null, null, null, null,
            cdf, bins, sourceMaxIter, strength, ditherIterStrength,
            out escapedCount, out saturatedCount);
    }
}
