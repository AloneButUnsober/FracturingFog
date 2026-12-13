---
id: library/histogram/dual-buddhabrot
title: Dual Buddhabrot
aliases: [Dual Buddhabrot]
category: library/histogram
contexts: [type.DualBuddhabrot]
related: [Help/library/histogram/buddhabrot.md]
types: [DualBuddhabrot]
order: 4
---

# Dual Buddhabrot
## Overview

The Buddhabrot of the dual-orbit construction. Parameters s are sampled exactly
as for the classic [Buddhabrot](buddhabrot.md), and two orbits of u → u² + s are
iterated: the critical orbit (seed 0) and the c-orbit (a fixed seed c). Their
paths are deposited into three channels by joint outcome:

```text
  Z   the z-orbit, when z escapes        (the classic Buddhabrot)
  CB  the c-orbit, when c escapes and z stays bounded
  CE  the c-orbit, when both escape
```

CB is the new structure: parameters inside the Mandelbrot set but outside the set
seen from seed c. "z escapes, c bounded" is counted but never drawn, because it
can't happen except through rounding.

## Variants

- **Deposit**: *Orbits* (the default), *Midpoint* (the c channels get the midpoint
  of the two orbits), *Pair chord* (one point at a random place on the chord
  between them, a string-art density) or *Escape location* (only the first point
  past the bailout).
- **Nebula**: draw one outcome only, split into low / mid / high escape-count
  bands as a Nebulabrot.
- **Anti**: draw bounded orbits instead.

## Parameters

```text
  DualBuddhaCSeedX / Y   The second seed c.            Default 0.5 + 0i.
  DualBuddhaMinIter      Drop orbits escaping sooner.  Default 12.
  DualBuddhaComposite    Channels (three colours, default) or Theme.
  DualBuddhaColorZ / CB / CE, DualBuddhaGainZ / CB / CE
                         Colour and gain of each channel.
  DualBuddhaDeposit      Orbits, Midpoint, PairChord, EscapeLocation.
  DualBuddhaNebula       Off, Z, CB, CE.
  DualBuddhaAnti         Bounded orbits instead.
```

Sampling, sample count, Metropolis–Hastings mutation and progressive passes are
the Buddhabrot family's own controls.

## As a User Equation

Not expressible: it is a histogram of orbits, not an escape-time recurrence.

## Sources

- [Melinda Green's Buddhabrot technique](../../../Resources-Bibliography.md#specific-fractal-families)
- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
  (dual-orbit escape geometry)
