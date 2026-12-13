---
id: library/2d-escape-time/precision-field
title: Precision Field
aliases: [Precision Field]
category: library/2d-escape-time
contexts: [type.PrecisionField]
related: []
types: [PrecisionField]
order: 17
---

# Precision Field
## Overview

A diagnostic picture of the Mandelbrot set: where is it numerically fragile?
Every pixel runs z² + c twice, at two arithmetic precisions, and is coloured by
how far the two results disagree. Interior points and deep basins agree and stay
dark; the boundary filaments, where the lower precision loses digits, light up.
It is an empirical map of sensitivity, related in spirit to a Lyapunov image but
measured by numerical divergence instead of computed analytically.

## Algorithm

For each tier the outcome is the smooth iteration count and the escape angle
arg(z), with a bailout of 128 (a larger radius gives a smoother count and a
sharper difference). The two outcomes are combined into one value per pixel by
**Difference metric** and written to the same buffer the escape-time themes read,
so every 2D theme, ColorGen theme and Relief 3D works on it. Relief 3D raises the
fragile filaments and leaves the agreeing interior flat.

## Parameters

```text
  PrecisionLowTier     Float (default), Double, DoubleDouble or QuadDouble.
  PrecisionHighTier    Double (default), DoubleDouble or QuadDouble.
  PrecisionDiffMetric  L2 (iteration and angle combined, default),
                       IterationOnly or AngleOnly.
```

Comparing Double with DoubleDouble shows where double precision runs out; zoom in
on the boundary and the bright band widens as the view approaches the limits of
the lower tier.

## As a User Equation

Not expressible: the type runs one equation at two precisions.

## Sources

- [Deep zoom: perturbation, approximation, extended precision](../../../Resources-Bibliography.md#deep-zoom-perturbation-approximation-extended-precision)
  (the double-double and quad-double arithmetic behind the higher tiers)
- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
