---
id: library/2d-escape-time/halley
title: Halley
aliases: [MathHalleyText, Halley]
category: library/2d-escape-time
contexts: [type.Halley]
related: []
types: [Halley]
order: 12
---

# Halley

## Halley Basins

Edmond Halley (1694).  A root-finding iteration with CUBIC
convergence — one power higher than Newton's quadratic
convergence — at the cost of one extra derivative per step:

```text
        zₙ₊₁ = zₙ − R · 2·f(zₙ)·f'(zₙ) /
                       ( 2·f'(zₙ)² − f(zₙ)·f''(zₙ) )
```

Fracturing Fog uses the standard f(z) = z^d − 1, the same
polynomial Newton ships with, so all d-th roots of unity are
the attractors and basin colouring is reused without change.

## Newton vs Halley

- Newton:  z := z − R · f / f' ─ quadratic convergence ─ basins meet with the Wada-lakes property
- Halley:  z := z − R · 2 f f' / (2 f'² − f f'') ─ cubic convergence ─ basins meet with the same topology, but the boundary has finer filament detail because each iteration step is more accurate.

Halley typically converges in roughly 2/3 the iterations
Newton needs for the same epsilon, so the iteration-shaded
colouring lands in an outer band — the picture often looks
"crisper" than Newton at the same MaxIterations.

## Parameters

```text
  NewtonExponent   : int      Polynomial degree d.  Default 3.
                              Shared with the Newton dialog.
  NewtonRelaxation : double   Relaxation factor R.  Default 1.0.
                              R = 1 is canonical Halley; R ≠ 1
                              speeds up or slows convergence.
```

## As a User Equation

```text
  --- Halley (z³ − 1) ---
  // basins: set z₀ seed = c
  var f   = z^3 - 1;
  var fp  = 3*z^2;
  var fpp = 6*z;
  z - 2*f*fp / (2*fp*fp - f*fpp)
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)

Each root's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
