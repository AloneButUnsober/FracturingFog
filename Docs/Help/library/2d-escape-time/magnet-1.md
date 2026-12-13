---
id: library/2d-escape-time/magnet-1
title: Magnet 1
aliases: [MathMagnetOneText, Magnet 1]
category: library/2d-escape-time
contexts: [type.Magnet1]
related: []
types: [Magnet1]
order: 9
---

# Magnet 1

## Magnet 1

Clifford A. Pickover (1980s).  A rational escape-time map inspired
by the magnetic-susceptibility partition function from statistical
physics:

```text
        zₙ₊₁ = ( (zₙ² + c − 1) / (2zₙ + c − 2) )²
```

z₀ = 0, c = pixel.  Unlike the polynomial Mandelbrot family the
orbit can converge to TWO finite attractors — infinity (escape)
AND the fixed point z = 1.  Fracturing Fog treats only the escape
basin visually; the converged-to-one basin colours as "in set".

## Pole

The denominator vanishes along the curve 2z + c − 2 = 0.  Pixels
whose orbit passes near this curve would blow up to NaN under
naive evaluation.  The kernel floors |den|² ≥ 1e-12 so the
quotient stays finite — the resulting cell may still escape on
the next iteration, but never poisons the buffer.

## Bailout

10² (= 100), not the standard Mandelbrot 2².  The rational map
grows more slowly than z² + c near the unit circle so a small
bailout would trap many true escape paths inside the iteration
budget.

## Geometry

Two main lobes: a heart-shaped main body around c ≈ (1.5, 0) and
a small companion below.  Filament structure resembles the
Mandelbrot dendrites but tilts inward toward the z = 1 attractor.
Default frame: centre (1.5, 0), Zoom 0.6.

## Parameters

None beyond the pixel coordinate.  No tunables in the Params
dialog.

## As a User Equation

```text
  --- Magnet 1 ---
  ((z*z + c - 1) / (2*z + c - 2))^2
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
