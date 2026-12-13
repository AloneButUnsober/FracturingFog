---
id: library/2d-escape-time/glynn
title: Glynn
aliases: [MathGlynnText, Glynn]
category: library/2d-escape-time
contexts: [type.Glynn]
related: []
types: [Glynn]
order: 11
---

# Glynn

## Glynn Fractal

Earl Glynn (1990s).  Julia set of the fractional-power map

```text
        zₙ₊₁ = zₙ^1.5 + c           c ≈ −0.2
```

The canonical view (c = −0.2 + 0i) produces a single connected
dendrite often shown as the namesake "Glynn" image — a black
tree-like silhouette against the escape gradient.

## Fractional Power

z^1.5 is multi-valued for complex z; the principal branch is
evaluated through polar form:

```text
        r     = |z|
        θ     = arg(z)
        z^1.5 = r^1.5 · ( cos(1.5θ) + i·sin(1.5θ) )
```

At the origin (r = 0) the kernel reseeds z to c so the orbit
does not divide by zero or evaluate log(0).  The branch-cut
along the negative real axis is therefore preserved on the
principal sheet — sufficient for this canonical c.

## Geometry

- Default frame: centre (−0.2, 0), Zoom 0.7.  The dendrite fits inside |z| < 1.5.
- Boundary has fractal dimension > 1; tree-like filaments branch off the central trunk at every scale.
- Off the canonical c the family generalises continuously into a smooth zoo of Julia variants — Fracturing Fog currently hardcodes c = −0.2.  A user-tunable c slider is planned.

## Parameters

```text
  GlynnC : Complex   Constant c.  Default (−0.2, 0).  Real-part
                     drag tilts the dendrite; small imaginary
                     tweaks deform it asymmetrically.  Clamped
                     to |Re|, |Im| ≤ 2 in the Params dialog.
```

## As a User Equation

```text
  --- Glynn ---
  z^1.5 + c
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
