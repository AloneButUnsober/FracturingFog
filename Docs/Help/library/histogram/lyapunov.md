---
id: library/histogram/lyapunov
title: Lyapunov
aliases: [Lyapunov]
category: library/histogram
contexts: [type.Lyapunov]
related: [Help/library/histogram/logistic.md]
types: [Lyapunov]
order: 3
---

# Lyapunov
## Overview

The Markus–Lyapunov fractal. A periodic string of A and B schedules the growth
rate of the logistic map:

```text
    xₙ₊₁ = rₙ · xₙ · (1 − xₙ)      rₙ = a for A, b for B, cycling through the string
```

Each pixel is a point (a, b) with both values in (0, 4]. The pixel shows the
Lyapunov exponent of that forced orbit:

```text
    λ = (1 / N) · Σ ln | rₙ · (1 − 2 xₙ) |
```

λ < 0 means the orbit settles onto a stable cycle (the smooth, ridged solids,
"Zircon Zity" in Dewdney's article); λ > 0 means it is chaotic. This is a picture of
parameter space, not of a dynamical plane, and it is not escape-time.

## Rendering

The horizontal axis is a, the vertical axis b. The default frame centres the
classic a, b ∈ about [2, 4] window. After **Warm-up** steps (to let the orbit
settle) the exponent is averaged and mapped linearly from its range onto the
colour range, so every 2D theme and Relief 3D can colour it; points outside
(0, 4] are drawn in the in-set colour.

## Parameters

```text
  LyapunovSequence  The A/B string.     Default "AB". Try "AABAB",
                                         "BBBBBBAAAAAA" or "AABB".
  LyapunovWarmup    Steps discarded before averaging. Default 200.
```

## As a User Equation

Not expressible: the value is an average over a forced orbit, not an escape count.

## Sources

- [Markus & Hess, *Lyapunov exponents of the logistic map with periodic forcing*,
  1989, and Dewdney, *Leaping into Lyapunov space*, 1991](../../../Resources-Bibliography.md#markus-hess-lyapunov)
- [Logistic](logistic.md), the unforced map
