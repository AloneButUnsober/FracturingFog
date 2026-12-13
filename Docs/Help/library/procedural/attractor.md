---
id: library/procedural/attractor
title: Attractor
aliases: [MathAttractorText, Attractor]
category: library/procedural
contexts: [type.StrangeAttractor]
related: []
types: [StrangeAttractor]
order: 3
---

# Attractor

## Strange Attractors

A 2D / 3D non-linear discrete dynamical system

```text
        (xₙ₊₁, yₙ₊₁) = F(xₙ, yₙ; a, b, c, d)
```

whose orbits, after a brief transient, settle onto a set of
fractional (non-integer) Hausdorff dimension — a STRANGE
ATTRACTOR.  Rendered by iterating millions of points and
accumulating a per-pixel hit density.

## Built-in Attractors

```text
  Clifford    xₙ₊₁ = sin(a·yₙ) + c·cos(a·xₙ)
              yₙ₊₁ = sin(b·xₙ) + d·cos(b·yₙ)
              Defaults: (a, b, c, d) = (−1.4, 1.6, 1.0, 0.7)
              Smooth, butterfly-shaped.

  De Jong     xₙ₊₁ = sin(a·yₙ) − cos(b·xₙ)
              yₙ₊₁ = sin(c·xₙ) − cos(d·yₙ)
              Defaults: (1.4, −2.3, 2.4, −2.1).
              Wispy filaments with delicate symmetry.

  Hopalong    Barry Martin (1986).  Iterates an absolute-value
              and sign-of-x formula; produces concentric arcs.
              Defaults: (2.0, 1.0, 0.0, 0.0).

  Lorenz      3D continuous system (a = σ, b = ρ, c = β):
                ẋ = σ(y − x)
                ẏ = x(ρ − z) − y
                ż = xy − βz
              Projected to 2D via (x, z) for display.
              Defaults: σ=10, ρ=28, β=8/3.  The canonical
              "butterfly" attractor.
```

## Mathematical Properties

- Sensitive dependence on initial conditions: nearby orbits diverge exponentially (positive Lyapunov exponent).
- Bounded yet unstable — orbits stay within a finite region.
- Hausdorff dimension fractional and typically irrational.

## Parameters

```text
  AttractorPresetName  : string  "Clifford", "De Jong", "Hopalong",
                                 "Lorenz".
  AttractorIterations  : int     Points to plot.  Default 2 000 000.
  AttractorA/B/C/D     : double  Per-attractor parameters.
```

## As a User Equation

Strange attractors are point-density renders, not per-pixel
escape time — they cannot be expressed through User Equation.

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
