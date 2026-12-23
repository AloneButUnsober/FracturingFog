---
id: library/billiards/chaotic-billiard
title: Chaotic Billiard
aliases: [Chaotic Billiard]
category: library/billiards
contexts: [type.ChaoticBilliard]
related: [User/Billiard-Guide.md, Help/library/billiards/billiard-rays.md]
types: [ChaoticBilliard]
order: 1
---

# Chaotic Billiard
## Overview

Chaotic scattering drawn as a fractal. A ray enters a field of circular mirrors
and reflects until it leaves through a large bounding circle, or until the bounce
cap. Each pixel is one launch: the impact parameter b along x and the incoming
angle φ along y. The map from launch to outcome is fractal, so zooming any slice
of launch space keeps revealing structure. The full user guide is the
[Billiard guide](../../../User/Billiard-Guide.md).

## What is recorded

- **Exit gate**: which angular sector the ray left through, or trapped. This is
  the colour (a billiard theme, or a built-in colour-blind-safe set).
- **Bounce count**: the Relief 3D height; chaotic boundaries rise into ridges.
- **Path length**, for colouring.

In the far-field view most of the picture is each disk's first-hit shadow, a sine
band in φ; the fractal lives where the bands nearly meet. **Exit gap** gates (one
per gap between ring disks, the Wada exit basins) and the **Phase space** launch
(a Birkhoff section off disk 0) fill the frame with the chaotic set.

## Parameters

```text
  BilliardGeometry     ThreeDisk (default), NDisk, Ring, Custom, Polygon,
                       SquareLattice, HexLattice.
  BilliardDiskCount, BilliardDiskRadius, BilliardSeparation
  BilliardMaxBounces   Default 256.
  BilliardGateCount    Default 6.     BilliardGateMode  Sector or ExitGap.
  BilliardLaunchMode   FarField or PhaseSpace.
  BilliardMuteMisses   Dim rays that miss every disk.
  BilliardCustomDisks  Disk list for Custom layouts.
```

The ray-path inset traces single launches from the pixel under the pointer.

## Sources

- [Ott & Tél, *Chaotic scattering: an introduction*; Sweet, Ott & Yorke](../../../Resources-Bibliography.md#sweet-ott-yorke-1999)
- [Paul Bourke, *Wada basins: rendering chaotic scattering*](../../../Resources-Bibliography.md#bourke-wada)

Each gate's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
