---
id: library/2d-escape-time/multibrot
title: Multibrot
aliases: [MathMultibrotText, Multibrot]
category: library/2d-escape-time
contexts: [type.Multibrot]
related: []
types: [Multibrot]
order: 5
---

# Multibrot

## Multibrot Sets

Generalize Mandelbrot by raising z to an integer power d ≥ 2:

```text
        zₙ₊₁ = zₙ^d + c                d ∈ ℤ, d ≥ 2

  d = 2   Standard Mandelbrot
  d = 3   "Tribrot" — twofold symmetric, two cardioids
  d = 4   Threefold symmetric, three cardioids
  d = n   (n−1)-fold rotational symmetry
```

The bulb structure rotates by 2π/(d−1) around the origin.  Each
multibrot has the same self-similarity properties as Mandelbrot
but with more arms.

## Implementation Note

Repeated complex multiplication for d > 4 accumulates floating-
point error.  The kernel uses polar form:

```text
        r     = |z|,  θ = arg(z)
        z^d   = r^d · (cos(d·θ) + i·sin(d·θ))
```

Derivative tracking (for distance estimation / normals) uses
d·z^(d−1) similarly converted through polar form.

## Parameters

```text
  MultibrotExponent : int   Power d.  Default 3.  Clamped to ≥ 2.
```

## Fractional d

Real (non-integer) exponents are mathematically defined via
z^d = exp(d·log z), but produce branch-cut artifacts.  Fracturing
Fog uses integer d to avoid this.

## As a User Equation

```text
  --- Multibrot (d = 3) ---
  // any power works, e.g. z^2.5 + c
  z^3 + c
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
