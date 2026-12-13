---
id: library/double-slit/path-interference
title: Path interference
aliases: [MathDoubleSlitText, Double Slit, Path interference]
category: library/double-slit
contexts: [double-slit]
related: [User/DoubleSlit-Guide.md]
types: []
order: 1
---

# Path interference

## Double slit: path interference

The idea behind this family: amplitudes add, then square.
Two paths give complex amplitudes a and b; what you see is
|a + b|^2, and the fringes are the cross term (Feynman,
Leighton & Sands, Lectures Vol. III ch. 1).

Julibrot Pair, field PathInterference / PathInterferencePhase /
PathInterferenceDomain (brightness and phase together):
each escaping orbit is a path with phase G + 2 pi i theta, and
the two orbits interfere.

```text
  Interference k   how fast the phase turns (more fringes).
  Angle damping    fringes fade where the angles differ.
  Which-path eta   0 = no detector, full fringes; 1 = watched,
                   the fringes vanish. Animate it.
  Angular momentum l  each path twists by its external angle,
                   like light with orbital angular momentum
                   (Allen et al. 1992): rings become l-armed
                   spirals; the sign sets the handedness.
  Winding direction  Opposite twists fan the fringes into rays.
  Paths (N)        more paths, like a grating with more slits:
                   the bright fringes get thinner (about 1/N),
                   with faint ones between (Feynman Lectures
                   Vol. I ch. 30). Shown as I/N.
  Path layout      Grating = ideal grating from the two orbits
                   (no cost); Ray = real orbits from 2c, 3c, ...
                   (rippled); Segment = orbits between 0 and c
                   (a broad lobe). Ray / Segment cost more.
```

Close to the set the angles have branch cuts, so l other than
0 can show seams there.

```text
Demos:
  Double Slit - Which-Path Collapse
  Double Slit - Angular Momentum Spirals
  Double Slit - Opposite Winding Rays
  Double Slit - Orbit Grating
  Double Slit - Beat Collapse   (audio: the beat switches
                   the which-path detector on)
  Double Slit - Spiral Beat     (audio: the beat sets l, 2..5)

Own colourings: a ColorGen theme can read waveIntensity,
wavePhase, waveDeltaG (kappa x dG), waveWhichPath and more
(ColorGen help; Docs\User\DoubleSlit-Guide.md 5).
```

## See also

- [DoubleSlit Guide](../../../User/DoubleSlit-Guide.md)

## Sources

The works this page draws on are credited in the bibliography:

- [Double-slit fractals: interference, fractal optics, multifractal measures](../../../Resources-Bibliography.md#double-slit-fractals)
