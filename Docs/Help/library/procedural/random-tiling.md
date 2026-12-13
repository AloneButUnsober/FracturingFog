---
id: library/procedural/random-tiling
title: Random Tiling
aliases: [Random Tiling]
category: library/procedural
contexts: [type.RandomTile]
related: []
types: [RandomTile]
order: 9
---

# Random Tiling
## Overview

Paul Bourke's random space filling of the plane. Shapes of steadily shrinking
size are dropped at random positions, each placed only where it doesn't overlap
any earlier one, until the plane is full. The i-th shape's radius follows a power
law:

```text
    rᵢ = r_max / (i + 1)^(1/α)
```

A larger α gives a few big shapes and a long tail of tiny ones, which fill the
gaps between the big ones: the fractal, gasket-like look.

## Algorithm

One seeded random generator draws every candidate position in a fixed order. A
candidate is kept when it clears all earlier shapes by **Gap**; after a fixed
number of misses that index is skipped and the next, smaller shape tries. A
size-tiered spatial grid keeps the overlap test fast at high counts. The same
settings always give the same picture. Each shape is drawn as a raised dome, so
Relief 3D and the 3D themes give the packing depth. Pan and zoom don't apply.

## Parameters

```text
  RandomTileCount           Number of shapes.             Default 4000.
  RandomTileSizeExponent    α, the size fall-off.          Default 1.6.
  RandomTileSeed            Random seed.                   Default 1.
  RandomTileGap             Minimum spacing.               Default 0.
  RandomTileMinPixelRadius  Stop below this radius.        Default 0.75 px.
  RandomTileShape           Circle, Square or Triangle.
  RandomTileColorByIndex    Colour by placement order.     Default on.
  RandomTileRelief          Dome height for Relief 3D.     Default 1.
```

## Sources

- [Paul Bourke, *Random space filling of the plane*](../../../Resources-Bibliography.md#bourke-random-tile)
