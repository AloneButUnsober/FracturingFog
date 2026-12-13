---
id: library/double-slit/slit-cascade
title: Slit Cascade
aliases: [MathSlitCascadeText, Slit Cascade]
category: library/double-slit
contexts: [type.SlitCascade]
related: [User/DoubleSlit-Guide.md]
types: [SlitCascade]
order: 2
---

# Slit Cascade

## Slit Cascade

A recursive aperture: every slit becomes N smaller slits, and
each lets through the share of light the parent's two-slit
fringes put at its place. A slit on a dark fringe drops out.
The image is the far-field diffraction pattern, computed
exactly level by level (Bak et al. 1998; Allain & Cloitre 1986).

```text
  Children / ratio / depth   the shape of the cascade.
  Separation d, width w, wavelength   the fringe that sets
                   the shares. Animate the wavelength.
  Show: Intensity, Phase, Aperture, HolderAlpha, Spectrum,
        Domain (colour = phase, brightness = intensity).
  Contour lines   Domain only: a line every 1/n turn of phase
                   and/or where the amplitude doubles. n|l|
                   phase lines meet at a vortex of charge l.
  White light     Intensity only: sum over many wavelengths;
                   TrueSpectrum (real colours) or BlueAmber
                   (blue = short, amber = long: red/green safe).
  Which-path      watch which slit at chosen levels: eta 0 = off,
                   1 = those levels add as intensities, so their
                   fringes wash out and the others keep theirs.
                   Levels: Constant, Ramp, DeepOnly / ShallowOnly
                   (cut level L), Chosen (mask: 1 = level 0, 2 =
                   level 1, 4 = level 2 ...). Level 0 = the finest
                   fringes. Phase shows the part that interferes.
  Detections      particle build-up: dots land with probability
                   proportional to the intensity and pile up into
                   the fringes (Tonomura et al. 1989). Raising the
                   count only adds dots; animate it.
```

Probability sets the dimension: the status bar shows the
generalized dimensions D0, D1, D2 and Dq of the light shares
(Hentschel & Procaccia 1983; Halsey et al. 1986). HolderAlpha
colours each point by how concentrated the light is there,
Spectrum by how many slits share that concentration.

Angular momentum sets the filament: on a Ring, Vortex charge l
twists each slit by its angle. With equal shares the levels
stack into one dark core; otherwise the vortices spread out.
A ring of N slits carries l wrapped into -N/2..N/2. Closest
prior art: the devil's vortex lens (Furlan et al. 2009).

```text
Demos:
  Slit Cascade - Ring Diffraction
  Slit Cascade - Probability Sets Dimension
  Slit Cascade - Vortex Core
  Slit Cascade - Particle Build-Up
  Slit Cascade - Vortex Wells
  Slit Cascade - Vortex Constellation
  Slit Cascade - Music Breathing (audio: the bass sets the
            wavelength, 0.4..1.4)
```

## See also

- [DoubleSlit Guide](../../../User/DoubleSlit-Guide.md)

## Sources

The works this page draws on are credited in the bibliography:

- [Double-slit fractals: interference, fractal optics, multifractal measures](../../../Resources-Bibliography.md#double-slit-fractals)
