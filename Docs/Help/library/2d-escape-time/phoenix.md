---
id: library/2d-escape-time/phoenix
title: Phoenix
aliases: [MathPhoenixText, Phoenix]
category: library/2d-escape-time
contexts: [type.Phoenix]
related: []
types: [Phoenix]
order: 6
---

# Phoenix

## The Phoenix Fractal

Introduced by Shigehiro Ushiki (1988).  Second-order recurrence:

```text
        zₙ₊₁ = zₙ² + c + p · zₙ₋₁
```

Carries TWO-STEP memory.  The extra p·z_(n−1) term couples the
current iterate to its predecessor, allowing dynamics that pure
first-order maps cannot produce.

## Properties

- For p = 0 it collapses to the standard Mandelbrot (or Julia) family.
- For p real and small (|p| < 0.1) the resulting set looks like a deformed Julia set with phoenix-feather plumes.
- The set lies in the dynamical plane (z₀ = pixel) — c is the parameter, but in Fracturing Fog the pixel coordinate plays the role of c and the iterate z starts at 0, mirroring the Mandelbrot convention.
- A famous orientation (p ≈ 0.5667, c ≈ 0) produces an iconic flame-bird outline — the namesake "phoenix".

## Implementation

```text
  zr', zi'   = zr² − zi² + cx + Re(p·prev),  2·zr·zi + cy + Im(p·prev)
  prev       ← (zr, zi)                     before the new value lands
```

State carried per pixel: (zr, zi, prevZr, prevZi).

## Parameters

```text
  PhoenixP : Complex   Coupling constant p.  Default (0.56667, 0).
```

## As a User Equation

```text
  --- Phoenix (p = 0.56667) ---
  // prev is the previous iterate z_(n−1): the same recurrence
  z*z + c + 0.56667*prev
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
