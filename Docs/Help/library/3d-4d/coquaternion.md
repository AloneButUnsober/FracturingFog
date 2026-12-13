---
id: library/3d-4d/coquaternion
title: Coquaternion
aliases: [Coquaternion]
category: library/3d-4d
contexts: [type.Coquaternion]
related: [Help/library/3d-4d/quaternion-mandelbrot.md, Help/library/3d-4d/bicomplex-mandelbrot.md]
types: [Coquaternion]
order: 9
---

# Coquaternion
## Overview

A 3D slice of the Mandelbrot set built on the coquaternions (split-quaternions),
drawn by distance-estimated ray marching. The iteration is t ← t² + c in the 4D
algebra spanned by 1, i, j, k with

```text
    i² = −1,   j² = +1,   k² = +1
    ij = k = −ji,   jk = −i = −kj,   ki = j = −ik
```

It is the sibling of the [quaternion](quaternion-mandelbrot.md) set (all three
units square to −1) and the [bicomplex](bicomplex-mandelbrot.md) set (commutative).
The coquaternions are not commutative, and two of the units square to +1, which
gives an indefinite metric and a silhouette of its own.

## Iteration

Squaring cancels every cross term against its anti-commuting partner, leaving

```text
    t²_R = t₁² − t₂² + t₃² + t₄²
    t²_i = 2 t₁t₂      t²_j = 2 t₁t₃      t²_k = 2 t₁t₄
```

The derivative of a non-commutative square is d(t²) = t·dt + dt·t; its cross terms
cancel the same way, which gives the Hubbard–Douady style derivative used for the
distance estimate.

The 2D split-complex Mandelbrot set (j² = +1 alone) collapses to a filled square,
so it isn't offered; the coquaternion is the member of this family with real
structure.

## Parameters

```text
  CoquaternionSliceW       The fourth coordinate of the 3D slice. Default 0.
  CoquaternionIterations   Default 11.
  CoquaternionBailout      Default 16.
  CoquaternionCameraDistance / Theta / Phi, CoquaternionLightTheta / Phi
  CoquaternionMaxSteps     Ray-march step cap.      Default 160.
  CoquaternionEpsilon      Surface hit distance.    Default 0.0012.
```

## Sources

- [Rochon, *A generalized Mandelbrot set for bicomplex numbers*, 2000](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
  (hypercomplex and split-algebra iteration)
- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
