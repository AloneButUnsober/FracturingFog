---
id: authoring/physics-lab/colouring
title: Physics Lab - Colouring
aliases: [User System colouring]
category: authoring
contexts: [physics.section.colouring]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [UserSystemBasins, UserSystemVolume]
order: 4
---

# Physics Lab - Colouring

What each pixel's colour shows.

Pick one by its name; the line under the names says what the chosen
one shows, which colours it uses and whether it takes longer. Hover a
name to read about another one (#2486).

```text
  Fate           which exit or attractor the launch reached
                 (Shade by time: how much darker the latest
                 outcomes are; 0 = flat fate colours)
  Time to fate   how long it took; basin boundaries take longest
  Steps          integrator steps used: shows where the system is
                 stiff
  Energy drift   how far the declared energy moved over the launch:
                 a trust map for the integrator. It needs an energy
                 line, and is not a check for a system that is
                 meant to lose energy (damping) or gain it (a drive)
  FTLE, FLI, MEGNO
                 how fast launches next to each other part (#2149):
                 regular motion against chaos. FTLE is growth per
                 unit of time, FLI the largest growth reached, MEGNO
                 a mean that settles at 2 on regular motion (pale)
                 and rises on chaotic motion (amber to brown)
  FTLE, launch plane; Lyapunov exponent
                 growth over every direction in the picture, and one
                 exponent of the Lyapunov spectrum or their sum
                 (#2234); pick it under Exponent
  Invariant drift
                 how far the declared invariants moved, the worst of
                 them: the same trust map for any quantity the system
                 should keep. It needs an invariant line (#2234)
  Path length; Path length, after; Path length, before
                 how much ground the orbit covers within Window, both
                 ways, after the launch or before it (#2263). Creases
                 mark the borders between kinds of motion
```

Time to fate, Steps, Energy drift and Invariant drift use the active colour theme;
Palette scale sets how fast they cycle it (palette units per unit of
the channel, × 24). Path length uses the theme too, ten times as densely.

```text
  Final angle    where an angle variable points at the end of the
                 launch (a pendulum's theta), one turn on the
                 blue-amber Phase Wheel whatever the theme; Angle
                 variable picks the state variable (one of the first
                 eight). Launches with no fate are coloured too
```

Hue = fate, brightness = this channel keeps each fate's colour and
draws the picked channel as brightness stripes on it: one dark-light-dark
cycle per unit of the channel at Palette scale 1. The User System Volume
keeps only each cell's fate and time, so there Steps, Energy drift,
Final angle, Invariant drift, FTLE, FLI, MEGNO and the exponents have
nothing to show.

FTLE, FLI and MEGNO have a fixed scale each, whatever the theme; a higher
Palette scale reaches its end sooner. With Hue = fate they run each fate's
colour from dark to bright. FF derives the extra equations from the text. If
they pass the size limit, the section says so and the fates keep their
colours. More: [Chaos indicators](../../guide/chaos-indicators.md).

Path length has three settings of its own: **Window** (how far to follow each
orbit), **Adds up** (arc length, or a p-norm with sharper creases) and **p**. It works for
systems with no exit or attractor at all, and needs no derivatives. More:
[Path length](../../guide/lagrangian-descriptors.md).

The status bar's Drift badge and *Chaos at the view centre* under the
parameters read the invariants too: the badge the whole frame, the panel the
launch in the middle of the view.

Batch: `--param UserSysColourBy=...`, `UserSysShadeByTime`,
`UserSysChannelScale`, `PhysicsShadeFates`, `PhysicsAngleState`
(counted from 0), `PhysicsLyapunovIndex` (0 = the sum), `PhysicsLagrangianWindow`,
`PhysicsLagrangianNorm`, `PhysicsLagrangianPower`.

See also: [Physics Lab](../physics-lab.md#badges-and-render-states-2258)
(the Drift badge reads the same drift).
