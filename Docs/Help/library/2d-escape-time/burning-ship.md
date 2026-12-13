---
id: library/2d-escape-time/burning-ship
title: Burning Ship
aliases: [MathBurningShipText, Burning Ship]
category: library/2d-escape-time
contexts: [type.BurningShip]
related: []
types: [BurningShip]
order: 3
---

# Burning Ship

## The Burning Ship

Discovered by Michael Michelitsch & Otto E. Rössler (1992).  Same
escape-time framework as Mandelbrot, but each iteration takes the
ABSOLUTE VALUE of both components before squaring:

```text
        zₙ₊₁ = ( |Re(zₙ)| + i·|Im(zₙ)| )² + c
```

Expanding:

```text
        zr' = zr² − zi² + cx          (after |zr|, |zi|)
        zi' = 2·|zr|·|zi| + cy
```

The map is NOT analytic — the derivative is discontinuous along
the real and imaginary axes.  This sharp cusp behaviour creates
the characteristic "flames" and "mast" structures.

## Why "Burning Ship"?

Rendered conventionally with the imaginary axis inverted, the main
body resembles a three-masted galleon engulfed in flames.

## Set Location

Re ∈ [−2.5, 1.5],  Im ∈ [−2, 1.5] (with axis convention above).
Notable features:

- Main hull around c ≈ (−1.75, 0)
- Antenna spike along the negative real axis past −1.94
- Mini-ship at c ≈ (−1.7568, −0.0381)

## As a User Equation

```text
  --- Burning Ship ---
  // fold(z) = |Re z| + i|Im z|; square it, then + c
  fold(z)^2 + c
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
