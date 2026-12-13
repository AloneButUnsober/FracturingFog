---
id: library/double-slit/talbot-carpet
title: Talbot Carpet
aliases: [MathTalbotCarpetText, Talbot Carpet]
category: library/double-slit
contexts: [type.TalbotCarpet]
related: [User/DoubleSlit-Guide.md]
types: [TalbotCarpet]
order: 3
---

# Talbot Carpet

## Talbot Carpet

The light just past a periodic grating. Across: position in
grating periods. Down: distance in Talbot distances. The
grating images itself at every whole distance, shifted by half
a period at every half, as copies at simple fractions, and as
a fractal at irrational distances (Berry & Klein 1996; Berry,
Marzoli & Schleich 2001).

```text
  Grating   Ronchi (open fraction), DeltaComb (thin slits,
            the sharpest carpet) or SlitCascade (one period of
            the Slit Cascade aperture).
  Fourier modes M   sharper grating, finer carpet. Values far
            above the screen resolution just alias.
  Show      intensity (log scale about the mean), phase, or
            Domain (colour = phase, brightness = intensity).
  Contour lines   Domain only: phase and/or modulus lines.
            Zoom in to follow them: the phase is a fractal.
  White light  Intensity only: each colour images itself at a
            different depth, so the carpet breaks into colour.
            TrueSpectrum or BlueAmber (red/green safe).
  Detections   particle build-up: dots land where the light is,
            with the matching probability.
  Profile overlay   the brightness across the grating at one
            distance, as a white curve. Steps at 0, 1/2, 1;
            shifted copies at simple fractions; a fractal at
            irrational distances. The status bar shows its
            box-counting dimension (theory: 3/2 for Ronchi at
            irrational distances; lower with few modes).
            Animate Profile distance to walk it down.
```

Looks best with few iterations (16) and a plain theme such as
Greyscale: FF themes repeat over the iteration scale.

```text
Demos:
  Talbot Carpet - Ronchi Grating
  Talbot Carpet - Fractal Comb
  Talbot Carpet - Cascade Grating
  Talbot Carpet - Profile Walk
  Talbot Carpet - Relief
```

## See also

- [DoubleSlit Guide](../../../User/DoubleSlit-Guide.md)

## Sources

The works this page draws on are credited in the bibliography:

- [Double-slit fractals: interference, fractal optics, multifractal measures](../../../Resources-Bibliography.md#double-slit-fractals)
- [Bernd Packross, Reiner Eschbach, Olof Bryngdahl](../../../Resources-Bibliography.md#polychromatic-self-imaging)
