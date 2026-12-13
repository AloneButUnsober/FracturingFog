---
id: library/2d-escape-time/mandelbrot
title: Mandelbrot
aliases: [MathMandelbrotText, Mandelbrot]
category: library/2d-escape-time
contexts: [type.Mandelbrot]
related: []
types: [Mandelbrot]
order: 1
---

# Mandelbrot

## The Mandelbrot Set

The Mandelbrot set M is the set of complex numbers c for which the
quadratic iteration

```text
        z₀ = 0
        zₙ₊₁ = zₙ² + c
```

remains bounded (|zₙ| ≤ 2 for all n). Points outside M escape to
infinity at a finite rate; that escape rate, colored by a palette,
produces the familiar fractal imagery.

## Historical Timeline

```text
  1905   Pierre Fatou & Gaston Julia study iteration of rational
         maps on the complex plane. Julia describes connected /
         disconnected behaviour but cannot visualize it.
  1978   Robert W. Brooks and Peter Matelski publish the first
         crude computer-generated picture of the set in their
         paper on Kleinian groups.
  1980   Benoit B. Mandelbrot, working at IBM's Yorktown Heights
         lab, produces high-resolution renders that reveal the
         set's astonishing self-similar structure. He coins the
         name in 1982.
  1985   Adrien Douady & John H. Hubbard prove M is connected and
         introduce the parameter ray theory.
  1991   Mitsuhiro Shishikura proves the boundary of M has
         Hausdorff dimension 2.
  2000s  Perturbation methods (K. I. Martin) make zooms past 1e50
         tractable on consumer hardware.
```

## Mathematical Properties

- Connected: every point in M is path-connected (Douady-Hubbard).
- Boundary has fractal (Hausdorff) dimension 2.
- Area ≈ 1.50659177 (numerical; closed form unknown).
- Locally — but not globally — self-similar. Tiny copies of M ("mini-brots") appear at every scale, embedded in spirals, filaments, and dendrites.
- The Mandelbrot set is the bifurcation locus of the family fₐ(z) = z² + c — it indexes all quadratic Julia sets.
- Cardioid: the main body is the image of the unit disk under w → w/2 − w²/4. Its cusp lies at c = 1/4.
- Period-2 bulb: the circle of radius 1/4 centered at c = −1.
- Conjecture (MLC): M is locally connected — open since 1985, one of the deepest open problems in complex dynamics.

## Escape-Time Algorithm

```text
  function mandelbrot(c, maxIter):
      z = 0
      for n in 0 … maxIter:
          if |z| > 2: return n            # escaped
          z = z * z + c
      return maxIter                      # inside (treated as)
```

The bailout |z| > 2 follows from the fact that once |z| exceeds 2
the orbit must diverge. Smoothing tricks (continuous escape time,
distance estimation, orbit traps) extract sub-pixel detail.

## Why Deep Zoom is Hard

At zoom 10ⁿ the pixel spacing is ~4·10⁻ⁿ. IEEE-754 double has
~15 decimal digits, so beyond zoom 10¹³ the pixel grid stops
resolving distinct complex numbers — banding and "solid-color"
artifacts appear. Solutions:

- Extended precision (DD, QD, MPFR). Slow per-pixel but exact.
- Perturbation theory: iterate ONE reference orbit in high precision, then iterate per-pixel deltas in double. Series approximation + bilinear approximation (BLA) skip thousands of inner iterations at a time.

Fracturing Fog uses double / DD / QD auto-promotion combined with
perturbation + SA + BLA for zooms past 1e45.

## Adaptive anti-aliasing: skip by distance estimate

```text
  AdaptiveAaDistanceSkip : bool   Off (default).  With Adaptive
                              anti-aliasing on: a pixel the
                              neighbour test marks takes no extra
                              samples when the distance estimate
                              guarantees no set boundary within it.
                              Outside the set the guarantee is the
                              lower bound D·(1 − e^(−2G))/(4G) ≈ D/2
                              on the true distance (D = the usual
                              |z| ln|z| / |dz/dc|).  Also Julia and
                              Multibrot; rotation domains use a
                              quarter of their estimate when
                              rotation-domain colouring is on.
  AdaptiveAaDistanceMinPx : double  The distance in pixels beyond
                              which a pixel is skipped.  Default
                              0.707 (centre to corner).

  At 4x4 it took 12-34% fewer samples on the test views; colour
  bands far from the set are then not smoothed.
  Batch: --param AdaptiveAaDistanceSkip=true.
  Idea: pauldelbrot on fractalforums.org.
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
