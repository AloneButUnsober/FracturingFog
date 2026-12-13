---
id: library/histogram/logistic
title: Logistic
aliases: [MathLogisticText, Logistic]
category: library/histogram
contexts: [type.Logistic]
related: []
types: [Logistic]
order: 2
---

# Logistic

## Logistic Bifurcation

The one-dimensional iterated map

```text
        xₙ₊₁ = r · xₙ · (1 − xₙ)             r ∈ (0, 4]
```

studied since May (1976) as the simplest model of period-doubling
route to chaos.  Not an escape-time fractal — every pixel column
in Fracturing Fog corresponds to one value of r and accumulates
the visited x values into a per-column density histogram.

## Rendering Pipeline

```text
  1. Map screen pixel (px, py) to (r, x) using the standard
     view-state mapping (CenterX = r, CenterY = x).
  2. For each r-column:
       • Seed x = LogisticSeed (default 0.5)
       • Burn in LogisticBurnIn steps (default 1000) to settle
         onto the attractor.
       • Plot next (MaxIterations − BurnIn) steps; each visited
         x maps to a y-pixel and increments that pixel's hit
         counter.
  3. Log-normalise the hit map and feed (1 − norm)·MaxIter
     into the active IColorMap; alpha-blend toward InSetColor
     for sparse / empty pixels (matches Buddhabrot tone-map).
```

Cost is O(W · MaxIter) — Width controls density resolution, not
sample budget.  4000 iterations is a comfortable default at
1920×1080.

## Geometry

```text
  • r < 1            x → 0  (extinction)
  • 1 ≤ r ≤ 3        single stable fixed point
  • 3 < r ≤ 3.449    period-2 cycle
  • 3.449 < r ≤ 3.544 period-4
  • 3.544 < r ≤ 3.564 period-8
  • δ ≈ 4.669…       Feigenbaum constant — ratio of successive
                     bifurcation intervals.  Limit point ≈ 3.5699.
  • r > 3.5699       chaotic regime interspersed with periodic
                     windows (period-3 at r ≈ 3.8284 is famous).
```

Default frame: CenterX = 3.5, CenterY = 0.5, Zoom = 2.0 frames
r ∈ ~[2.6, 4.4], x ∈ ~[0, 1].

## Parameters

```text
  LogisticBurnIn : int     Iterations to discard before density
                           accumulation.  Default 1000.  Raise
                           for slowly-converging chaotic windows
                           where transient orbits leak speckle
                           into the histogram.
  LogisticSeed   : double  x₀ ∈ (0, 1).  Default 0.5.  All
                           non-fixed-point seeds converge to the
                           same attractor; extreme values
                           (close to 0 or 1) just lengthen the
                           transient.
```

## Themes

Density-histogram themes work.  Interior-cycle themes are
meaningless (no iter count per pixel) and should be hidden by
the theme picker's family gating.

## References

```text
  May, R. M. (1976) "Simple mathematical models with very
  complicated dynamics." Nature 261, 459–467.
  Feigenbaum, M. J. (1978) "Quantitative universality for a
  class of nonlinear transformations." J. Stat. Phys. 19, 25–52.
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
