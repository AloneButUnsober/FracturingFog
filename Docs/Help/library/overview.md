---
id: library/overview
title: Overview
aliases: [MathOverviewText, Overview]
category: library
contexts: []
related: []
types: []
---

# Overview

## Fractals in Fracturing Fog

The Mathematics tab groups every fractal family the renderer can
produce.  Each subtab covers one family:

```text
  • Mandelbrot    Escape-time z² + c on the parameter plane
  • Julia         Escape-time z² + c with c fixed (dynamical plane)
  • Burning Ship  z → (|Re z| + i|Im z|)² + c
  • Tricorn       z → conj(z)² + c
  • Multibrot     z → z^d + c, integer d ≥ 2
  • Phoenix       z → z² + c + p·z_(n−1)  (two-step memory)
  • Newton        Root-finding basins of f(z) = z^d − 1
  • Nova          Newton-style with c offset (relaxation map)
  • Buddhabrot    Density plot of escaping Mandelbrot orbits
  • IFS           Affine contractions via chaos game
  • L-System      String-rewriting + turtle graphics
  • Attractor     Strange attractors (Clifford, De Jong, Lorenz)
  • Mandelbulb    3D triplex-power distance-estimation render
  • User Equation Your own escape-time map in the equation language
```

## Categories

```text
Escape-time          Mandelbrot, Julia, Burning Ship, Tricorn,
                     Multibrot, Phoenix, User Equation
Root-finding         Newton, Nova
Density / point      Buddhabrot, IFS, Attractor
Geometric rewrite    L-System
3D distance estimate Mandelbulb
```

## The whole library

Every built-in type has a page (#2094). The groups follow the Help Centre tree:

- **2D escape-time:** [Mandelbrot](2d-escape-time/mandelbrot.md), [Julia](2d-escape-time/julia.md), [Burning Ship](2d-escape-time/burning-ship.md), [Tricorn](2d-escape-time/tricorn.md), [Multibrot](2d-escape-time/multibrot.md), [Phoenix](2d-escape-time/phoenix.md), [Newton](2d-escape-time/newton.md), [Nova](2d-escape-time/nova.md), [Magnet 1](2d-escape-time/magnet-1.md), [Magnet 2](2d-escape-time/magnet-2.md), [Glynn](2d-escape-time/glynn.md), [Halley](2d-escape-time/halley.md), [Secant](2d-escape-time/secant.md), [Spider](2d-escape-time/spider.md), [Tear Drop](2d-escape-time/tear-drop.md), [Transcendental Julia](2d-escape-time/transcendental-julia.md), [Precision Field](2d-escape-time/precision-field.md), [Julibrot Pair](2d-escape-time/julibrot-pair.md)
- **Histogram:** [Buddhabrot](histogram/buddhabrot.md), [Logistic](histogram/logistic.md), [Lyapunov](histogram/lyapunov.md), [Dual Buddhabrot](histogram/dual-buddhabrot.md)
- **Procedural:** [IFS](procedural/ifs.md), [L-System](procedural/l-system.md), [Attractor](procedural/attractor.md), [Plasma](procedural/plasma.md), [Flame](procedural/flame.md), [Apollonian](procedural/apollonian.md), [DLA](procedural/dla.md), [Acid Fog](procedural/acid-fog.md), [Random Tiling](procedural/random-tiling.md), [Indra's Pearls](procedural/indras-pearls.md)
- **3D + 4D:** [Mandelbulb](3d-4d/mandelbulb.md), [Mandelbox](3d-4d/mandelbox.md), [KIFS](3d-4d/kifs.md), [Quaternion Julia](3d-4d/quaternion-julia.md), [Quaternion Mandelbrot](3d-4d/quaternion-mandelbrot.md), [Bicomplex Mandelbrot](3d-4d/bicomplex-mandelbrot.md), [Kleinian](3d-4d/kleinian.md), [Wada Mirror Spheres](3d-4d/wada-mirror-spheres.md), [Coquaternion](3d-4d/coquaternion.md), [Julibrot](3d-4d/julibrot.md), [Amazing Octahedron](3d-4d/amazing-octahedron.md)
- **Scattering:** [Black Hole Shadows](scattering/black-hole-shadows.md), [Henon-Heiles Basins](scattering/henon-heiles-basins.md), [Three-Body Basins](scattering/three-body-basins.md), [Magnetised Black Hole](scattering/magnetised-black-hole.md), [Spinning Binaries](scattering/spinning-binaries.md), [Mixmaster Universe](scattering/mixmaster-universe.md), [Black Hole + Ring](scattering/black-hole-and-ring.md), [User Potential](scattering/user-potential.md), [User Hamiltonian](scattering/user-hamiltonian.md), [User System](scattering/user-system.md), [User System Volume](scattering/user-system-volume.md), [Microlensing Map](scattering/microlensing-map.md), [Cosmic Web](scattering/cosmic-web.md)
- **Billiards:** [Chaotic Billiard](billiards/chaotic-billiard.md), [Billiard Rays](billiards/billiard-rays.md)
- **Double slit:** [Path interference](double-slit/path-interference.md), [Slit Cascade](double-slit/slit-cascade.md), [Talbot Carpet](double-slit/talbot-carpet.md)
- **Math Plane:** [Math Plane](math-plane/math-plane.md), [Math Plane 3D](math-plane/math-plane-3d.md)
- **Authoring your own:** [User Equation](authoring/user-equation.md), [Sandbox](authoring/sandbox.md), [User Bulb 3D](authoring/user-bulb-3d.md)
- **Generated:** [Mandelbrot Z² (Generated)](generated/mandelbrot-z2-generated.md)

## Common Render Pipeline

For escape-time families the renderer:

```text
  1. Maps each pixel to a complex c via
       cx = CenterX + (x − W/2)·scale
       cy = CenterY + (y − H/2)·scale
       scale = (3.5 / max(W,H)) / Zoom
  2. Iterates the family's recurrence with z₀ = 0 (or z₀ = c).
  3. Stops at |z|² ≥ bailout² or iter ≥ MaxIterations.
  4. Smooths the iteration count:
       smooth = n + 1 − log₂(log₂(|z|))
  5. Feeds smooth (and derivative-derived distance / normal data)
     into the active IColorMap to produce the pixel ARGB.
```

For non-escape families the rendering pipeline differs — see the
individual subtabs.

## Why Each Family Looks Different

Tiny algebraic tweaks to a single recurrence produce wildly
different geometry.  Changing z² → conj(z)² gives Tricorn;
absolute-value the components and you get Burning Ship; raise the
power d to get Multibrot.  All share the same skeleton; the
difference is one or two lines of arithmetic inside Step().

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../Resources-Bibliography.md#specific-fractal-families)
