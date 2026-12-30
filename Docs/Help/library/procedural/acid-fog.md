---
id: library/procedural/acid-fog
title: Acid Fog
aliases: [Acid Fog]
category: library/procedural
contexts: [type.AcidWarp]
related: []
types: [AcidWarp]
order: 8
---

# Acid Fog
## Overview

Acid Fog (the *Acid Warp* type) draws psychedelic procedural patterns made to be
animated by **palette cycling**: rotating the colour palette makes the still
pattern flow. It is a homage to Noah Spurrier's 1992 DOS program *Acid Warp*. The
patterns are a clean-room reimplementation from the mathematics: no code, lookup
tables or palette data from Acid Warp are used.

It is not a fractal. Each pattern is a closed-form function from a pixel to a
repeating value v; the colour index is the fractional part of v, so the field
tiles seamlessly as the palette turns. Pan and zoom don't apply: the generated
field is the image.

## Parameters

```text
  AcidWarpPattern       Which pattern (any number; taken modulo the count).
  AcidWarpFrequency     Pattern scale.            Default 1.0.
  AcidWarpCenterX / Y   Pattern centre.           Default 0, 0.
  AcidWarpSeed          Seed for the random patterns; the same seed gives
                        the same field.
  AcidWarpWarpStrength  Domain warp that folds rings and waves into swirls.
                        Default 0; about 0.1 to 0.5 looks good.
  AcidWarpMorph         Blend smoothly between patterns instead of cutting.
  AcidWarpFlow          With Morph on, the position in the pattern list:
                        animate it to melt from one pattern into the next.
```

Palette cycling is what makes it move: the toolbar's **Warp** button (or a
region's own palette-cycling setting). The **Auto-VJ** toggle, on the toolbar and in
Control Center → This fractal, holds each pattern while the palette cycles, then
fades and moves to the next; its beat-lock option follows the music.

Warp works with every colour theme, on every type: see
[Warp](../../guide/toolbar.md#warp-moving-colours).

## Sources

- [Noah Spurrier, *Acid Warp*, 1992](../../../Resources-Bibliography.md#fractal-software-and-prior-art); see also
  `THIRD-PARTY-NOTICES.md` for the clean-room note
