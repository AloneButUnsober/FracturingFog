---
id: library/2d-escape-time/magnet-2
title: Magnet 2
aliases: [MathMagnetTwoText, Magnet 2]
category: library/2d-escape-time
contexts: [type.Magnet2]
related: []
types: [Magnet2]
order: 10
---

# Magnet 2

## Magnet 2

Pickover's cubic Magnet variant.  A higher-degree rational map
that resolves the Magnet 1 attractor into a richer multi-basin
structure:

```text
        num  = zₙ³ + 3(c−1)zₙ + (c−1)(c−2)
        den  = 3zₙ² + 3(c−2)zₙ + c² − 3c + 3
        zₙ₊₁ = (num / den)²
```

z₀ = 0, c = pixel.  As with Magnet 1, the kernel uses a denom-
magnitude floor (1e-12) to keep iterations bounded near the
pole curve.

## Bailout

10² for the same growth-rate reason given for Magnet 1.

## Geometry

Three-lobed main body around c ≈ (1.5, 0) with finer filament
detail than Magnet 1.  The convergence-to-z=1 basin is split
into several disconnected components, giving the structure a
"shattered" feel.

## Parameters

None beyond the pixel coordinate.

## As a User Equation

```text
  --- Magnet 2 ---
  var cm1 = c - 1;
  var cm2 = c - 2;
  var num = z^3 + 3*cm1*z + cm1*cm2;
  var den = 3*z^2 + 3*cm2*z + c*c - 3*c + 3;
  (num / den)^2
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
