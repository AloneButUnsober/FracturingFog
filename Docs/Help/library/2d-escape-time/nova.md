---
id: library/2d-escape-time/nova
title: Nova
aliases: [MathNovaText, Nova]
category: library/2d-escape-time
contexts: [type.Nova]
related: []
types: [Nova]
order: 8
---

# Nova

## Nova Fractal

Variant of the Newton fractal — Paul Derbyshire (1990s).  Adds a
constant offset c to the Newton iteration so the parameter c can
be varied per pixel (parameter-plane Newton):

```text
        zₙ₊₁ = zₙ − R · f(zₙ) / f'(zₙ) + c
```

For f(z) = z^d − 1 this gives a Mandelbrot-flavoured Newton:
roots, basins, and a Mandelbrot-style boundary all in one image.
Setting c = 0 collapses Nova back to the pure Newton fractal.

## Properties

- Combines basin colouring (root convergence) with escape-time colouring (when iteration fails to converge).
- Tends to produce intricate "embedded Mandelbrot" copies on the basin boundaries.
- Heavily dependent on the start point convention.  Two common choices: z₀ = 1 (yields the canonical Nova) and z₀ = c (parameter-plane variant).

## Parameters

```text
  NewtonExponent   : int      Polynomial degree d.  Default 3.
                              Shared with Newton / Halley.
  NewtonRelaxation : double   Relaxation factor R.  Default 1.0.
  NovaJuliaMode    : bool     Off (default): parameter plane, c is
                              the pixel and every orbit starts at
                              NovaZ0.  On: Julia plane, z₀ is the
                              pixel and c is NovaJuliaC.
  NovaZ0           : Complex  Parameter-plane start.  Default 1
                              (the canonical Nova).
  NovaJuliaC       : Complex  Julia-plane constant.  Default −0.5.
  ChaosEarlyOut    : bool     Off (default).  On: a pixel that has
                              not converged stops once its orbit's
                              multiplier |Π f′(z)| passes
                              10^ChaosEarlyOutLog10, and colours as
                              not converged.  Faster only where
                              orbits are chaotic; a pixel that would
                              converge after a chaotic stretch is
                              stopped too.  Also plain Newton.
  ChaosEarlyOutLog10 : double The threshold's power of ten.  Default
                              200.

  Batch: --param NovaJuliaMode=true, NovaZ0Re / NovaZ0Im,
  NovaJuliaCRe / NovaJuliaCIm, ChaosEarlyOut=true,
  ChaosEarlyOutLog10.

  Periodicity: an orbit caught in an attracting cycle never
  converges.  Brent's check notices when z repeats exactly and
  stops the pixel early, with the same colour as running to the
  iteration cap (always on; the frame does not change).  Both
  early-outs follow ideas posted by pauldelbrot on fractalforums.org.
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

## Colouring

With + c the orbit no longer lands on a root, so a pixel counts
as converged when the step size falls below 1e-6.  Converged
pixels are shaded by a smooth convergence count through the
active palette (like Magnet); a Newton theme instead colours by
the root sector the final z lies in.  Pixels that never settle
(attracting cycles, chaos) are the interior: the embedded
Mandelbrot copies.

## As a User Equation

```text
  --- Nova (z³ − 1, c offset) ---
  // start from z = 1 (or set z₀ seed = 1)
  if (n == 0) z = 1;
  z - (z^3 - 1) / (3*z^2) + c
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)

Each sector's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
