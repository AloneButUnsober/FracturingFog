---
id: library/2d-escape-time/newton
title: Newton
aliases: [MathNewtonText, Newton]
category: library/2d-escape-time
contexts: [type.Newton]
related: []
types: [Newton]
order: 7
---

# Newton

## Newton Fractal

Newton's root-finding iteration applied as a dynamical system on ℂ.
For polynomial f(z) the iteration

```text
        zₙ₊₁ = zₙ − R · f(zₙ) / f'(zₙ)
```

converges quadratically (for R = 1) to a root once near enough.
The Newton fractal colors each pixel by WHICH root the iteration
converged to, optionally shaded by speed of convergence.

```text
Default polynomial:  f(z) = z^d − 1     (roots = d-th roots of 1)

        f'(z) = d · z^(d−1)
        z   ← z − R · (z^d − 1) / (d · z^(d−1))
```

## Geometry

- d basins, one per root of unity, each meeting EVERY OTHER basin at every boundary point. This is Wada's lakes property: no boundary pixel borders fewer than d basins.
- Boundary has fractal dimension > 1.
- Hausdorff dimension increases with d.
- Relaxation parameter R ≠ 1 ("generalized Newton") slows or accelerates convergence; R = 2 produces the "Halley method"- flavoured shape.

## Historical Notes

- Cayley (1879) studied the d = 2 case. Cayley conjectured — incorrectly — that the d = 3 case would behave just as cleanly, but boundary basins are dense.
- The intricate boundary was first drawn by Peitgen, Saupe & Jürgens (1980s).

## Parameters

```text
  NewtonExponent   : int      Polynomial degree d. Default 3.
                              Clamped to [2, 8].
  NewtonRelaxation : double   Relaxation factor R. Default 1.0.
  NewtonPolyCoeffs : Complex[]?  Optional custom polynomial
                                 coefficients (currently unused
                                 by the default kernel; reserved
                                 for future custom-polynomial
                                 path).
```

## Rotation-domain colouring

```text
  RotationDomainColoring : bool   Off (default).  On: every pixel
                              that neither escapes nor converges
                              is re-iterated with its derivatives
                              and classified by its orbit's
                              Lyapunov exponent λ = ln|Π f′(z)| / N:
                              • |λ| below max(ε, K / N): a rotation
                                domain (Siegel disk, Herman ring),
                                shaded from the edge colour at its
                                boundary to the centre colour by
                                the distance estimate |f′| / |f″|;
                              • λ above it: chaotic, chaos colour;
                              • below: an attracting cycle, which
                                keeps its colour.
  RotationDomainEpsilon  : ε, default 1e-5.
  RotationDomainBound    : K in nats, default 16.  In a rotation
                              domain ln|Π f′| stays bounded, so a
                              finite orbit has |λ| ≈ K / N, not 0.
  RotationDomainShadeWidth : pixels of distance from edge to
                              centre colour, default 24.
  RotationDomainColor / RotationDomainEdgeColor /
  RotationDomainChaosColor : ARGB colours.

  Families: Julia, Phoenix (largest exponent; flat shade),
  Magnet 1 / 2, Newton, Nova and holomorphic User Equations
  (f′ exact, f″ by difference; an equation reading prev
  uses its largest exponent, flat shade), in the double tier only.
  Batch: --param RotationDomainColoring=true (and the fields above).
  Idea: pauldelbrot on fractalforums.org.
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)

Each root's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
