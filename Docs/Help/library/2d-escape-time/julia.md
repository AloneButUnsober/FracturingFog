---
id: library/2d-escape-time/julia
title: Julia
aliases: [MathJuliaText, Julia]
category: library/2d-escape-time
contexts: [type.Julia]
related: []
types: [Julia]
order: 2
---

# Julia

## The Julia Set

Fix c ∈ ℂ. The filled Julia set K(c) is the set of z₀ ∈ ℂ whose
orbits under

```text
        zₙ₊₁ = zₙ² + c
```

remain bounded. Unlike the Mandelbrot set (parameter plane), the
Julia set lives in the dynamical plane: every point on screen is
treated as a candidate z₀ with the SAME c.

## Connection to the Mandelbrot Set

Fatou: K(c) is connected ⇔ 0 ∈ K(c) ⇔ c ∈ M. Pick c inside the
Mandelbrot set: you get a connected, often dendritic, Julia set.
Pick c outside: you get a totally disconnected Cantor dust
("Fatou dust"). Mandelbrot's set is therefore a topological
catalogue of all quadratic Julia sets.

## Notable c Values

```text
  c =  0           Unit disk (the trivial Julia set)
  c = −1           San Marco fractal (period-2 fixed cycle)
  c = −0.7 + 0.27i Dragon-like dendrite (Fracturing Fog default)
  c = −0.835−0.232i Spiraling dendrite
  c =  0.285+0.01i Cauliflower / mini-Mandelbrot lookalike
  c = −0.4+0.6i    Douady's rabbit
  c = i            Dendrite of Misiurewicz type
```

## Escape-Time Algorithm

```text
  function julia(z, c, maxIter):
      for n in 0 … maxIter:
          if |z| > 2: return n
          z = z * z + c
      return maxIter
```

Only the initial condition changes: z₀ = pixel coordinate, c =
the dialog-supplied constant.

## Symmetry

J(c) is symmetric under z → −z (rotation by π). Many Julia sets
exhibit additional discrete rotational symmetries when c lies on
the boundary of a bulb.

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
