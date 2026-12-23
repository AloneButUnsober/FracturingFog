---
id: guide/solid-blocks
title: Solid blocks (faster basin pictures)
aliases: [Solid blocks, PhysicsSolidBlocks, HenonHeilesSolidBlocks, Mariani-Silver, Successive refinement, Tile filling, Flat colours]
category: guide/using
contexts: [params.solid-blocks]
related: [Help/guide/basin-measures.md, Help/guide/category-colours.md, Technical/Physics-DSL-DesignPlan.md]
types: [HenonHeilesBasins, ThreeBodyBasins, SpinningBinaryBasins, MixmasterBasins, MagnetisedBlackHole, BlackHoleRingOrbits, UserPotentialBasins, UserHamiltonianBasins, UserSystemBasins, BlackHoleShadow]
---

# Solid blocks (faster basin pictures)

A basin picture has large areas where every pixel ends the same way. **Solid
blocks** (Params, off by default) skips the inside of them. FF traces the ring
of each 16 x 16 tile first. When the whole ring has one outcome, the tile is
filled with it; every other tile is traced in full. This is the idea of the
Mariani-Silver algorithm for the Mandelbrot set, used on fixed tiles.

## What it needs

One flat colour per outcome, because a filled pixel has no escape time of its
own:

| Family | Set |
|---|---|
| Hénon–Heiles | Colour by Exit, *Shade exits by escape time* off |
| User System | Colour by Fate, *Shade by time* 0 |
| The others | Colour by Fate, *Shading* 0 in the colour legend |

With the box ticked and one of these missing, Params says which one, and the
frame is traced in full. The same happens with Relief 3D (its height is the
escape time), with a theme that colours by more than the outcome, and in the
views that do not draw fates (Black Hole + Ring's Section view).

## What it can miss

An island of another outcome that lies wholly inside a tile, without touching
its ring, is painted over. At 320 x 200 that happened on 4 of the 40 built-in
views measured: Black Hole + Ring *Fates* (80 of 64,000 pixels) and *Heavy
Ring* (37), Spinning Binary *Levin Conservative* (12) and Mixmaster *Kasner
Basins* (1). The other 36 came out pixel for pixel the same. Zooming in shows
such an island, since the tiles stay 16 pixels wide. Turn Solid blocks off for
a picture whose smallest islands matter, or for boundary figures
([Basin boundaries](basin-measures.md)).

## How much it saves

On the CPU, 320 x 200 frames took between the same time and 4.7 times less,
about half on a typical view. It helps most where the solid areas hold the
long orbits (User Potential, Black Hole + Ring, the bound regions of
Three-Body) and hardly at all in Mixmaster, whose basins are thin.

It works on the GPU too, with the rings as one batch and the tiles left over
as a second one. A GPU frame is often short enough that the second batch costs
what the first one saved: on a small card most views gained nothing, and
Spinning Binary up to 4 times.

Two things change while it is on: adaptive anti-aliasing samples whole frames
instead of only the boundary pixels, and a cluster does not split the image
into tiles.

## Batch

```text
--param PhysicsSolidBlocks=true       the families of this page
--param HenonHeilesSolidBlocks=true   Hénon–Heiles
--param BlackHoleSolidBlocks=true     Black Hole Shadows (see its page)
```

Add the flat colours too: `--param CategoryShade=0`, for Hénon–Heiles
`--param HenonHeilesShadeExits=false`, for User System
`--param UserSysShadeByTime=0`.

## Sources

- The Mariani-Silver algorithm (Rico Mariani, Robert Silver): see
  *Mariani–Silver subdivision* in the
  [bibliography](../../Resources-Bibliography.md).
