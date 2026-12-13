---
id: library/2d-escape-time/julibrot-pair
title: Julibrot Pair
aliases: [Julibrot Pair]
category: library/2d-escape-time
contexts: [type.JulibrotPair]
related: [Help/library/double-slit/path-interference.md]
types: [JulibrotPair]
order: 18
---

# Julibrot Pair
## Overview

The Mandelbrot set and the Julia sets are two slices of one four-dimensional
space, the Julibrot space of points (z₀, c). Julibrot Pair takes two points of that
space that share their parameter and colours their **relation**:

```text
    u₀ = 0  (the critical orbit)      u₀ = c  (a fixed second seed)
    uₙ₊₁ = uₙ² + s                    uₙ₊₁ = uₙ² + s
```

Each pixel is the shared parameter s. The first orbit's escape set is the
Mandelbrot set; the second one's is the Mandelbrot set seen from another seed. The
sets themselves are known; what Fracturing Fog adds is a family of fields read
from the pair: how far apart the two orbits escape, the angle between their escape
points, the difference of their escape counts, how fast they separate, and more.

## Fields

**Field** picks what is drawn:

- **Escape separation**, **Midpoint residual**, **Dual-orbit angle**: geometry of
  the two escape points (these depend on the bailout radius).
- **Delta N**, **Escape time z**, **Escape time c**: the escape counts.
- **Green ratio** and **External angle delta**: bailout-independent, from the
  orbits' Green's functions and Böttcher angles.
- **Secant Lyapunov**, **Divergence time**, **Closest approach** (and its
  index), **Pair winding**, **Midpoint perturbation**, **Itinerary agreement**:
  how the two orbits move relative to each other.

Colour modes add more on top, among them per-orbit layers, orbit traps and the
N-path interference that the double-slit pages use. Each has its own controls;
the Params form shows only the ones in use.

## Parameters

```text
  DualOrbitField        What to draw (default Escape separation).
  DualOrbitCSeedX / Y   The second seed c.       Default 0.5 + 0i.
  DualOrbitCEqualsS     Use c = s (the classic Mandelbrot pairing).
  DualOrbitBailout      Escape radius.           Default 128.
```

Everything is also a batch `--param Key=Value`.

## As a User Equation

Not expressible: two orbits are iterated in lockstep and compared.

## Sources

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
  (dual-orbit escape geometry; chaotic scattering and finite-size Lyapunov literature)
- [Fractal software and prior art](../../../Resources-Bibliography.md#fractal-software-and-prior-art)
  (Fractint's Julibrot type)
