---
id: library/2d-escape-time/tricorn
title: Tricorn
aliases: [MathTricornText, Tricorn]
category: library/2d-escape-time
contexts: [type.Tricorn]
related: []
types: [Tricorn]
order: 4
---

# Tricorn

## The Tricorn / Mandelbar

Studied by Crowe, Hasson, Rippon & Strain-Clark (1989).  Replace
z² with its complex CONJUGATE squared:

```text
        zₙ₊₁ = conj(zₙ)² + c
```

In component form (zr + i·zi):

```text
        zr' =  zr² − zi² + cx
        zi' = −2·zr·zi + cy        ← sign flip vs Mandelbrot
```

The conjugation makes the map ANTI-holomorphic; its even-order
iterate conj(conj(z)²)² = (z̄²)̄² = (z²)² is holomorphic, so
period-2 dynamics behave like a Multibrot of degree 4.

## Geometry

Threefold symmetric: the set looks like a three-cornered
"Mandelbar" with three large lobes meeting at the origin.  Mini
Mandelbrot-like islands appear in the antenna.  Boundary has
fractal dimension 2 (Inou 2000).

## Connection to Bicomplex Dynamics

The Tricorn is the connectedness locus of the family
fc(z) = conj(z)² + c, and is the parameter plane of the
"anti-quadratic" maps.  Period-2 bulbs are PARABOLIC (semi-stable),
giving sharp cusp boundaries instead of smooth bulbs.

## As a User Equation

```text
  --- Tricorn ---
  // conjugate before squaring
  conj(z)^2 + c
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
