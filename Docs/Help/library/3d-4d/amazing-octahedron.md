---
id: library/3d-4d/amazing-octahedron
title: Amazing Octahedron
aliases: [AmazingOctahedron, Pupukuusikko]
category: library/3d-4d
contexts: [type.AmazingOctahedron]
related: [Help/library/3d-4d/mandelbox.md, Help/library/authoring/user-bulb-3d.md, User/UserBulb-Guide.md]
types: [AmazingOctahedron]
order: 11
---

# Amazing Octahedron
## Overview

A variant of Tom Lowe's Amazing Box, published by Pupukuusikko on fractalforums.org
in December 2026. Two things differ from the [Mandelbox](mandelbox.md):

- The sphere inversion comes **before** the box fold, and it is a plain inversion of
  every point, not the Mandelbox's sphere fold with its fixed shell.
- There is no escape test in the distance. The surface is a small **sphere seen through
  every iterate**: a ray stops where any iterate lands on that sphere.

The default settings draw an octahedron covered in ever smaller domes.

## Iteration

```text
  k  = MaxR² / max(|z|², MinR²)     z ← k z          sphere inversion
  z ← 2 clamp(z, −Fold, Fold) − z                    box fold
  z ← Scale z + c                                    c = the start point, or C in Julia mode
  distance = the smallest of | |z| − Shell | / dr over the iterates
```

`dr` is the running derivative: times k, then times |Scale|, then plus 1 (plus 0 in
Julia mode). The map, this distance and the default values are the author's.

## Parameters

```text
  AmazingOctaScale             Default 1. Any sign. Larger: smaller, busier domes.
  AmazingOctaFold              Fold limit. Default 0.56. Near 0.4 the faces close up and
                               the edges grow spines; above 0.7 the body falls apart.
  AmazingOctaInversionRadius   MaxR. Default 1. Scales the whole set.
  AmazingOctaInnerRadius       MinR. Default 1e-10: a pure inversion. Inside it the
                               inversion is a constant zoom.
  AmazingOctaShellRadius       The sphere behind the surface. Default 0.32. At 0.6 you
                               see the spheres themselves; near 0 only thin threads.
  AmazingOctaIterations        Default 30.
  AmazingOctaBailout           Stop once |z| is this large. Default 1000.
  AmazingOctaJulia, JuliaX/Y/Z Add the constant C instead of the start point.
                               Default C (0.8, 0.2, 0.2).
  AmazingOctaDeMultiplier      Step factor. Default 0.5, the author's value.
  AmazingOctaStepRule          0 Auto, 1 Published, 2 Bound (see below).
  AmazingOctaMaxSteps          Ray-march step cap. Default 256.
  AmazingOctaEpsilon           Surface hit distance. Default 0.001.
  AmazingOctaColorSource       0 radius, 1 nearest, 2 x, 3 y, 4 z, 5 steps + depth.
  AmazingOctaColorIterations   How many iterates the trap looks at. Default 3.
```

(The Julia keys are written out in full on the command line, for example
`--param AmazingOctaJuliaX=0.35`.)

## Step rule

The author's distance leaves out that the inversion bends space, so a step can be too
long and pass through the surface. The picture then has holes or speckles, or the body
looks thinner than it is.

- **Published** is the author's distance. At the default shape and step factor 0.5 about
  one ray in 250 passes the surface. At Fold 0.35 it is one in eleven: lower the step
  factor to 0.25. In Julia mode it is more than half.
- **Bound** adds the bend. With B growing by dr / |z| before each inversion, the distance
  is d / (dr + B d), where d = | |z| − Shell |. No point of the surface is nearer than
  that, so no step passes it and a step factor of 1 is safe. Outside Julia mode it takes
  four to nine times as many steps as Published at 0.5. In Julia mode it takes fewer than
  Published at 0.25. This rule is an FF addition, not part of the author's script.
- **Auto** (the default) uses Bound in Julia mode and Published otherwise.

**March relaxation** (**Quality** tab) gives no gain on this shape. Leave it at 1.

## Colour

The surface is coloured by an **orbit trap**: the smallest value the first few iterates
reach. *Trap radius* uses |z|. *Trap x*, *y* and *z* use one coordinate, which draws
stripes. *Trap nearest* is the smallest of the three coordinates and |z|². *Step + depth*
is the colouring of the other 3D families. More colour iterations give finer colour
detail; past about 6 it turns to noise.

## Good to know

- **Julia mode reaches far out** when C lies near the set itself, up to a view radius of
  20. Move C away from the set to bring the body back into one piece.
- **A negative Scale with Julia mode** can give a set without an end. The camera is then
  inside it and the frame is one flat colour. Use a positive Scale.
- **GPU render** draws the same picture through CUDA or OpenCL, like the other 3D
  families.
- **Mesh export** measures how far the surface reaches and samples only that cube.
- The [User Bulb](../authoring/user-bulb-3d.md) preset *Amazing Octahedron (running shell
  DE)* is the same map as an editable equation. It runs on the CPU and is slower; use it to
  change the formula, and this type to explore it.

## Built-in regions

*Canonical* has the author's default numbers. *Spined Edges*, *Pearls*, *Julia Coral* and
*Julia Cube* are FF's own settings. The presets that come with the author's script are not
included.

## Sources

- [Pupukuusikko, *Amazing Octahedron*, fractalforums.org, 2026](../../../Resources-Bibliography.md#pupukuusikko-amazing-octahedron)
- [Tom Lowe, *The Mandelbox*, fractalforums.com, 2010](../../../Resources-Bibliography.md#specific-fractal-families)
