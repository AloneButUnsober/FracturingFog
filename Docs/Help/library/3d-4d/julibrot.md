---
id: library/3d-4d/julibrot
title: Julibrot
aliases: [Julibrot]
category: library/3d-4d
contexts: [type.Julibrot]
related: [Help/library/2d-escape-time/julibrot-pair.md]
types: [Julibrot]
order: 10
---

# Julibrot
## Overview

A 3D slice of the 4D Julibrot space of quadratic dynamics: all pairs (z₀, s) under
u → u² + s. Fracturing Fog fixes the imaginary part of s, sweeps its real part up
the vertical axis, and lets the seed c = (x, y) span the horizontal plane:

```text
    X = c.x,   Z = c.y,   Y (up) = s.x − centre,   s = s.x + i · SY
```

The solid is the set of (c, s.x) whose orbit from c stays bounded. Every horizontal
layer is a filled Julia set K_s; the vertical line c = 0 is the Mandelbrot set along
Im s = SY. Stacked Julia layers like this are the classic Julibrot (Fractint's
julibrot type); Fracturing Fog's own part is the colouring.

## Colouring

The critical orbit (seed 0) is the same across a whole layer, so it tells you
whether that layer's Julia set is connected; the c-orbit shapes the surface.
**Colour** picks: *External angle* (default), *Critical layer*, *Steps*,
*Secant Lyapunov*, *Phase lag* or *Pair winding*.

Why the complex map and not a quaternion one: q² + C is rotation-symmetric, so
every quaternion object is a surface of revolution, and the component-wise map
gives box-like products. The complex map couples c.x and c.y, which is what gives
real 3D structure.

## Parameters

```text
  DualOrbitVolumeSY          Fixed Im s.                Default 0.15.
  DualOrbitVolumeSXCenter    Centre of the s.x sweep.   Default −0.75.
  DualOrbitVolumeHalfHeight  Half-height of the sweep.  Default 1.4.
  DualOrbitVolumeIterations  Default 48.
  DualOrbitVolumeBailout     Default 64.
  DualOrbitVolumeColor       See Colouring.
  DualOrbitVolumeCameraDistance / Theta / Phi, DualOrbitVolumeLightTheta / Phi
  DualOrbitVolumeMaxSteps    Default 220.
  DualOrbitVolumeEpsilon     Default 0.001.
```

## Sources

- [Fractal software and prior art](../../../Resources-Bibliography.md#fractal-software-and-prior-art)
  (Fractint's Julibrot type; Jos Leys' Julibrot gallery)
- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
  (dual-orbit escape geometry)
