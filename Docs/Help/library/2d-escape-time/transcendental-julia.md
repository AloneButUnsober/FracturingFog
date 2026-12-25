---
id: library/2d-escape-time/transcendental-julia
title: Transcendental Julia
aliases: [Transcendental Julia]
category: library/2d-escape-time
contexts: [type.TranscendentalJulia]
related: []
types: [TranscendentalJulia]
order: 16
---

# Transcendental Julia
## Overview

Julia sets of entire transcendental maps:

```text
    zₙ₊₁ = λ · f(zₙ)        f ∈ { sin, cos, exp }
```

z₀ is the pixel and λ is a fixed complex constant. These maps have an essential
singularity at infinity, so their Julia sets look nothing like polynomial ones:
for λ·exp z they are "Cantor bouquets" of hairs, and as λ crosses a bifurcation
value the Julia set can suddenly fill the plane (Devaney's exploding Julia sets).

## Why there is no escape radius

For a polynomial, once |z| is large the orbit escapes for good. For sin, cos and
exp that is false: |z| can be huge while the orbit comes back. So Fracturing Fog
tests one axis, not the modulus:

```text
    sin, cos :   |Im z| > R      (sin and cos grow like e^|y| / 2)
    exp      :    Re z  > R      (|exp(x + iy)| = e^x)
```

R is **Bailout** (default 50). The escape count is made continuous from the log of
the axis crossing, and the chain-rule derivative gives an approximate distance
estimate, so 2D themes, Relief 3D and the 3D themes all work.

## Parameters

```text
  TranscendentalMap      Sine (default), Cosine or Exp.
  TranscendentalLambdaRe λ, real part.       Default 1.0.
  TranscendentalLambdaIm λ, imaginary part.  Default 0.0.
  TranscendentalBailout  Axis bailout R.      Default 50.
```

Each is also a batch `--param Key=Value`. Try `Exp` with λ = 0.3 (a bouquet of
hairs), then raise λ past 1 / e ≈ 0.368 and watch the set explode.

## Deep zoom

Past 1e11 the shared perturbation engine draws these maps (a high-precision
reference orbit with double-precision offsets), down to the same depth as the
other 2D families. The reference is kept modulo 2π along the axis on which the
map repeats, so a view far out on that axis (Re z around 10¹⁵, say) is exact too.

- Give the centre with enough digits: a zoom of 1e40 needs a centre with more
  than 40. Saved regions and `--x` / `--y` carry them.
- An orbit that settles on an exact cycle is recognised, so black areas stay fast
  at a high iteration cap.
- Good places are repelling fixed points, where λ · f(z) = z: the picture around
  one repeats itself at every depth. For sin z with λ = 1, one is near
  7.4977 + 2.7687i.

## As a User Equation

The axis bailout is the part a plain |z| test can't express, so the built-in type
is the reliable way to draw these sets.

## Sources

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
  (Devaney's work on entire transcendental dynamics)
- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
