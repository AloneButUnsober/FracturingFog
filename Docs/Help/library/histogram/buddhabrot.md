---
id: library/histogram/buddhabrot
title: Buddhabrot
aliases: [MathBuddhabrotText, Buddhabrot]
category: library/histogram
contexts: [type.BuddhaBrot, type.Nebulabrot, type.AntiBuddhabrot, type.AntiNebulabrot]
related: []
types: [BuddhaBrot, Nebulabrot, AntiBuddhabrot, AntiNebulabrot]
order: 1
---

# Buddhabrot

## The Buddhabrot

Melinda Green (1993).  A density plot of the MANDELBROT orbits —
not the set itself.  For each randomly sampled c whose orbit
escapes within a chosen iteration band, the entire orbit
(z₀, z₁, z₂, …) is replayed and each visited pixel gets a +1
increment.  The accumulated density buffer is then tone-mapped
through the active color map.

Mathematical definition:

```text
        ρ(z) = Σ_{c escaping}  Σ_{n ≥ 0}  𝟙[ zₙ(c) ≈ z ]
```

## Nebulabrot

Three iteration bands feed R, G, B channels separately:
short orbits → red, mid orbits → green, long orbits → blue.
The result has a luminous, nebula-like appearance — hence
"Nebulabrot".

## Rotation

Conventionally displayed rotated 90° so the cardioid is vertical
and the structure resembles a seated Buddha figure (Daniel Green
2003, the namesake).

## Parameters

```text
  BuddhaSamples   : int   Number of c samples for a 640x480 frame.
                          Default 500 000.
  BuddhaScaleSamplesWithWindow : bool  Larger frames sample
                          proportionally more (same density).  Default on.
  BuddhaIterLow   : int   Low band cutoff iters.  Default 500.
  BuddhaIterMid   : int   Mid band cutoff iters.  Default 5 000.
  BuddhaIterHigh  : int   High band cutoff iters.  Default 50 000.
  BuddhaMinIter   : int   Shortest escape that is drawn.  Default 12.
                          Faster escapers wash the |c| <= 2 disc with haze;
                          0 draws every orbit.  Anti types ignore it.
```

More samples → smoother density and brighter output.  Render time
scales linearly with samples and roughly linearly with band size.

## Stochastic — Not Deterministic

Two runs at the same view produce slightly different images
because samples are random.  Higher sample counts converge toward
the underlying density distribution.

## As a User Equation

Buddhabrot is a HISTOGRAM render, not an escape-time recurrence —
it can't be expressed in the User Equation kernel.  Choose
FractalType = BuddhaBrot for the real thing.

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
