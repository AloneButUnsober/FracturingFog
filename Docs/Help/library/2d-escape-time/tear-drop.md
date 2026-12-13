---
id: library/2d-escape-time/tear-drop
title: Tear Drop
aliases: [Tear Drop]
category: library/2d-escape-time
contexts: [type.TearDrop]
related: []
types: [TearDrop]
order: 15
---

# Tear Drop
## Overview

An escape-time map with a rational term in c:

```text
    z₀ = 0
    zₙ₊₁ = (zₙ³ / c³) · (−i) + c
```

Each pixel is a value of c. Because c also divides the cubic term, the picture is
not a power of the Mandelbrot set: the 1 / c³ factor folds the plane around the
origin and gives the drop-shaped body the type is named after.

The map began as a Sandbox equation, `z^3 / (c^3)*-i + c`, and was promoted to a
built-in calculator so it could have a hand-written inner loop, distance and
normal output, and deep zoom. No outside source is recorded for the formula; if
you know where it first appeared, please say so on the issue tracker so it can
be credited.

## Algorithm

- **Escape test:** the usual |z|² bailout, with a smooth (continuous) iteration
  count for colouring.
- **Derivative:** the closed form dₙ₊₁ = −3i · z² · dₙ / c³ + 3i · z³ / c⁴ + 1 is
  carried on every path. It gives dz/dc for the distance estimate and the normal
  used by Relief 3D and the 3D themes.
- **Deep zoom:** past about 1e12 the shared perturbation engine takes over
  (a high-precision reference orbit, double-precision deltas, bilinear
  approximation and rebasing), to about 1e290. The 1 / c³ term is handled
  algebraically so the deltas stay small.

## Parameters

Tear Drop uses the common escape-time controls only: **Max iterations**, the
bailout, colouring and the deep-zoom options on the Params form's common panel.
It has no parameters of its own.

## As a User Equation

```text
    z^3 / (c^3) * -i + c
```

entered in the Sandbox or the User Equation editor draws the same set. The
built-in type is faster and keeps working at deep zoom.

## Sources

- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
- [Deep zoom: perturbation, approximation, extended precision](../../../Resources-Bibliography.md#deep-zoom-perturbation-approximation-extended-precision)
