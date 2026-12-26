---
id: library/billiards/billiard-rays
title: Billiard Rays
aliases: [Billiard Rays]
category: library/billiards
contexts: [type.BilliardRays]
related: [User/Billiard-Guide.md, Help/library/billiards/chaotic-billiard.md]
types: [BilliardRays]
order: 2
---

# Billiard Rays
## Overview

The chaotic billiard seen from above. Where [Chaotic Billiard](chaotic-billiard.md)
makes each pixel one whole ray, Billiard Rays draws the rays themselves: a sweep
sends many rays into the same mirror layout, each path is traced, and every
segment adds its length in each pixel to a density grid. The log density is the
brightness; disks are drawn on top. See the [Billiard guide](../../../User/Billiard-Guide.md)
for a tour.

Rays don't interact, so a still image doesn't depend on their order, and the
picture is the same live, in batch and in export whatever the thread count.

## Modes

- **Paths** (default): the density of the rays.
- **Crossings**: where each ray crosses the rays drawn just before it (and,
  separately, itself), with a value per crossing: difference in bounces, angle or
  path length. **Both** draws crossings over paths.
- **Divergence**: each ray against its neighbour in the sweep; also over paths.
- **Escaped**: colour by where rays leave.

In Escaped mode **Counts as crossing** sets which crossings stop a ray from
counting as escaped: `All`, `AwayFromMirrors` (not the ones within **Mirror
distance** of a mirror) or `NonAdjacentLegs` (not the ones between a ray going to a
mirror and a ray coming from the same mirror). With `All` almost no ray escapes,
because rays that hit a mirror side by side cross right at its surface. More in the
[Billiard guide](../../../User/Billiard-Guide.md#what-to-draw).

**Colour source** sets the hue: density, exit gate, bounces, path length, entry or
exit angle, gate distance, or self-intersection.

A ColorGen theme that reads the `ray…` inputs or `fate` takes the place of the
colour source ([ColorGen guide, section 2.3](../../../User/ColorGen-UserGuide.md#23-inputs-read-only-built-ins)).

## Mirrors as solid shapes

**Raise disks in Relief 3D** writes the mirrors into the height field, as domes,
cylinders or rounded blocks standing in the ray terrain. **Disk height** is a multiple
of the highest ray. The colours of the picture do not change. Details and limits are in
the [Billiard guide](../../../User/Billiard-Guide.md#what-to-draw).

## Watch the rays arrive

Choose **Sweep** as the motion in Video Zoom or a video slideshow: the mirrors stand
alone first, then the rays arrive in the order they are emitted. In batch:
`--mode video --video-motion sweep`.

## Edit the mirrors

Drag, resize, add and remove disks in the diagram on the **Table** page or in **Ray
paths**. **Undo** / **Redo** (Ctrl+Z / Ctrl+Y after a click on the drawing), **Snap to
grid** and the typed **Disk positions** table are there too. Details are in the
[Billiard guide](../../../User/Billiard-Guide.md).

## Which rays made this spot?

Open **Ray paths** (the button in the parameters, or Control Center -> Windows) and
hover the picture. The window shows the rays that pass through the pixel under the
pointer: how many, by exit gate, with up to 24 paths drawn and six listed.
**Ctrl+click** pins the set, so you can compare two spots.

## Parameters

```text
  BilliardRaysSweep          How the rays are launched (default b sweep).
  BilliardRaysCount          Default 20 000.
  BilliardRaysAngle, BilliardRaysAngleCount, BilliardRaysSpread
  BilliardRaysSourceX / Y    Source point.
  BilliardRaysMinBounces     Skip rays with fewer bounces. Default 2.
  BilliardRaysMode, BilliardRaysColorSource
  BilliardRaysCrossingWindow Rays compared per crossing.   Default 100.
  BilliardRaysEscapeRule     0 All, 1 AwayFromMirrors, 2 NonAdjacentLegs.
  BilliardRaysEscapeDistance In mirror radii, for rule 1.  Default 0.3.
  BilliardRaysDiskRelief     Raise the disks in Relief 3D. Default off.
  BilliardRaysDiskHeight     Times the highest ray.        Default 3.
  BilliardRaysDiskProfile    0 Dome, 1 Cylinder, 2 Rounded.
  BilliardRaysProgress       Draw this fraction of the sweep (for animation).
  BilliardRaysShowDisks      Default on.
```

The mirror layout comes from the Chaotic Billiard parameters.

## Sources

- [Ott & Tél; Sweet, Ott & Yorke](../../../Resources-Bibliography.md#sweet-ott-yorke-1999)
- [Paul Bourke, *Wada basins*](../../../Resources-Bibliography.md#bourke-wada)

Each gate's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).
