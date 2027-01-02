---
id: library/scattering/black-hole-shadows
title: Black Hole Shadows
aliases: [MathBlackHoleShadowText, Black Hole Shadows]
category: library/scattering
contexts: [type.BlackHoleShadow]
related: []
types: [BlackHoleShadow]
order: 1
---

# Black Hole Shadows

## Black Hole Shadows

Two or more black holes held still, side by side, and the shadow
they cast on the sky behind them. Each hole is extremally charged
(its charge balances its mass), so their pull and push cancel and
the holes can stand still. This is the Majumdar-Papapetrou
spacetime (Majumdar 1947, Papapetrou 1947). It is static, so
there are no orbits, mergers or gravitational waves, only light.

A single hole casts a round shadow. A pair casts two main shadows
plus thin 'eyebrows' beside them. Each eyebrow holds smaller copies
of the pair, and those hold smaller ones: a Cantor-set structure
(Shipley & Dolan 2016; eyebrows first reported by Nitta, Chiba &
Sugiyama 2011).

## What a pixel shows

Each pixel follows one ray of light backwards from the camera
until it falls into a hole or escapes to the distant sky.

```text
  Fall in   The pixel takes that hole's colour.
  Escape    The pixel is coloured by the palette (how long the
            light was delayed), or by the sky behind.
  Cap       Rays still going at the step cap take the
            theme's in-set colour.
```

A ray that grazes the gap between the holes can circle one, then
the other, many times before it decides, and a tiny change of aim
changes where it ends. That is chaotic scattering, and it is why
the shadow edges are fractal.

## Camera

```text
  Projection  Parallel (default, as in Shipley & Dolan): every
              ray starts on a flat plane far away, so the view
              is the plane of impact parameters. Pinhole: rays
              leave one point, like a real camera.
  Distance    How far away the camera is (in units of mass).
  Inclination Angle from the holes' axis. 90 = side on (the
              eyebrows); near 0 or 180 = end on (nested rings).
  Azimuth     Turns the camera round the axis.
```

## Layouts

```text
  Binary    Two holes on the axis, masses M1 and M2, a apart.
  Single    One hole (a round shadow, edge at 4 M).
  Triangle  Three equal holes, side a.
  Square    Four equal holes, side a.
  Custom    Up to four holes as x,y,z,m;x,y,z,m;...
  UserLens  Your own field U(x, y, z) (below).
```

## User Lens

Write U(x, y, z) in the equation language (as User Equations). The
rays follow U and its exact gradient (derived from the formula),
so everything above works: fates, colourings, skies, cameras, AA.
Very large formulas are refused with the reason in the status
bar: more than 1000 levels of nesting (group long sums in
parentheses, or name parts with let) or more than 20000 distinct
operations once repeated parts are merged. Repeated parts are
computed once per step, so naming them with let is free.
The Holes box lists capture spheres (x,y,z,m: a ray is caught
inside capture fraction x m); they also set the step size and the
winding / closest-approach channels. 'Capture when U >' also
catches rays where U passes a value (0 = off). A user lens traces
on the CPU, without the double-double edge pass.

Honesty: only a HARMONIC U (lap U = 0 away from its sources, with
U -> 1 far away), such as 1 + a sum of m / distance, is a
Majumdar-Papapetrou black hole spacetime. Any other U is still a
well-defined lens for the rays (an optical medium with refractive
index U squared, the picture Trettel 2025 uses), but it is not a
solution of Einstein's equations. The panel checks lap U from the
formula and says which.

## Colouring

```text
  Fate              Hole colours plus the escape palette.
  Winding           Turns round the holes (stripes at the nested
                    eyebrow levels).
  Delay             How long the light took.
  Steps             Integrator effort (where the work goes).
  Closest approach  How near the ray came to a hole.
  Deflection        How far the light was bent.
  Sky               Off, Environment (the Lighting & FX sky or
                    HDRI), Checker, Grid or Stars, seen bent
                    round the holes. Use Pinhole for true parallax.
```

## Cost

There is no formula for a pixel: each ray is integrated step by
step (Dormand-Prince 5(4), adaptive), a few hundred steps per ray,
more near the edges. Expect seconds per frame, not milliseconds.
Solid blocks skips the inside of big shadows. The GPU can trace
in double or in single precision (much faster on most cards,
slightly moves pixels on the edges), on ILGPU (CUDA / OpenCL)
when a device is there, else on D3D11, else on Vulkan (the Linux
path). FF_GPU_BLACK_HOLE_BACKEND=ilgpu / d3d11 / vulkan picks one;
the status bar names the backend that traced the frame.

In the live view the GPU is used when GPU compute is on (Ctrl+G).
Exports, posters and --batch keep the earlier rule: the GPU only
with GPU render on (Lighting & FX), and never with --gpu off.

Live frames (#2197): while you drag, zoom, change a parameter or
play an animation, a family in double precision can trace in single
precision (fp32) on the GPU, then renders one more frame in double
once the view is still. Control Center > Performance > Physics live
precision: Auto (fp32 when faster than the CPU), fp32 always, or
Double (no fp32). The status bar shows [GPU fp32 live: card] on such a
frame. Export, video, posters and --batch always render final.

Anti-aliasing: one ray per pixel aliases the lensed sky into
moire near the shadows. The High / Ultra / Extreme quality presets
trace 2x2 or 4x4 rays per pixel. Tick Adaptive anti-aliasing to
re-trace only pixels that differ from a neighbour (edges and the
lensed sky): about 7x faster than every pixel on a starfield,
2.5x on a checker sky, at 640x360.

Deep zoom: past about 10^10 beyond the default view, double
precision cannot place the edges any more. Exact edges past double
(on by default, Fate colouring) retraces just the edge pixels in
double-double; the status bar shows how many. Those rays are slow.

## Presets

```text
  Black Hole Shadow - Equal-Mass Pair      Shipley & Dolan's setup.
  Black Hole Shadow - Eyebrow Hierarchy    Nested eyebrows, a = 1.
  Black Hole Shadow - Unequal Masses
  Black Hole Shadow - Triangle of Three
  Black Hole Shadow - Inclined Camera
  Black Hole Shadow - Lensed Starfield     Pinhole camera, stars.
  Black Hole Shadow - User Lens Pair       The pair written as U.
  Black Hole Shadow - User Lens Ring       Eight holes on a circle.
  Black Hole Shadow - Smooth Lens          No horizon: caustics only.

Bound animations:
  'Black hole: closing pair'   separation
  'Black hole: camera swing'   inclination
  'Black hole: turning sky'    sky rotation
```

## Batch

```text
Every setting is a --param key, e.g.
  --fractal BlackHoleShadow --x 0 --y 0 --zoom 0.14
  --param BlackHoleSeparation=1 --param BlackHoleInclination=60
and --animation "Black hole: closing pair" animates a video.
```

### Relief 3D: time as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). Choose **Time** as the field: the ground is the delay of the escaping light (colouring Fate or Delay). There
is no potential field for this family, so **Potential** says so and the usual height is used. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

## Sources and prior art

FF follows Shipley & Dolan (2016) for the physics, the camera and
the pictures. Other work on the same light: Alonso, Ruiz &
Sanchez-Hernandez (2007) on photon escape from two such holes;
Yumoto et al. (2012) on multi-hole shadows (FF's checks use their
results); Kluitenberg, Roest & Seri (2022) on proving the chaos;
and Trettel (Bridges 2025), who renders several charged holes
in real time by treating space as a glass of varying refractive
index. Full references: Docs/Resources-Bibliography.md.

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
- [Gravitational & relativistic scattering](../../../Resources-Bibliography.md#gravitational-scattering)

Each hole's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
