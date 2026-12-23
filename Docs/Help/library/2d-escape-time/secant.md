---
id: library/2d-escape-time/secant
title: Secant
aliases: [MathSecantText, Secant]
category: library/2d-escape-time
contexts: [type.Secant]
related: []
types: [Secant]
order: 13
---

# Secant

## Secant Basins

The secant method is the derivative-free cousin of Newton's
iteration — instead of f'(z), it approximates the slope by the
chord through the previous two iterates:

```text
        zₙ₊₁ = zₙ − R · f(zₙ) · (zₙ − zₙ₋₁) / (f(zₙ) − f(zₙ₋₁))
```

Order of convergence ≈ φ ≈ 1.618 (slower than Newton's 2 but
still superlinear).  Fracturing Fog renders the basins of
attraction of f(z) = z^d − 1, mirroring the Newton / Halley
basin maps so the three families render at the same scale and
colour with the same theme.

## Two-Point State

Per-pixel state is (z, prev_z) instead of just z — the kernel
must carry the previous iterate to compute the next chord.
Mathematically equivalent to PhoenixKernel's prev-z slot but
applied to root-finding instead of escape-time.

```text
The recurrence is undefined when prev_z = z (zero chord
denominator).  Pixel initialisation:
    z      = pixel
    prev_z = pixel + SecantInitialOffset    (default 0.5 + 0i)
```

A non-zero offset is required.  The offset only seeds the first
chord; once iteration starts the chord direction tracks the
local function shape and the asymptotic basins are independent
of small offset changes.  Large offsets can land iterates in
different convergence basins than Newton on the same pixel —
this is a feature, not a bug.

## Newton vs Halley vs Secant

```text
  • Newton:  uses f, f'        (quadratic convergence)
  • Halley:  uses f, f', f''   (cubic convergence)
  • Secant:  uses f only       (superlinear, ≈ 1.618)
```

Secant needs MORE iterations than Newton for the same epsilon
but each iteration is CHEAPER (no derivative evaluation), so on
high-degree polynomials Secant can beat Newton overall.  For
the z^d − 1 family the difference is small; the visual interest
is the chord-step pattern showing through the basin filaments.

## Parameters

```text
  NewtonExponent      : int      Polynomial degree d.  Default 3.
                                 Shared with Newton / Halley.
  NewtonRelaxation    : double   Relaxation factor R.  Default 1.0.
  SecantInitialOffset : Complex  Initial prev_z displacement.
                                 Default (0.5, 0).  Magnitude
                                 floored at 1e-6 to avoid degenerate
                                 first-step chord.
```

## As a User Equation

```text
  --- Secant step (z³ − 1) ---
  // the chord through prev and z; set z₀ seed = c.  FractalType =
  // Secant seeds its two starting points differently.
  var f = z^3 - 1;
  var g = prev^3 - 1;
  z - f*(z - prev) / (f - g)
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)

Each root's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
