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
                 chaos indicators; not available yet (they need the
                 variational equations, #2149)
```

Time to fate, Steps and Energy drift use the active colour theme;
Palette scale sets how fast they cycle it (palette units per unit of
the channel, × 24).

Batch: `--param UserSysColourBy=...`, `UserSysShadeByTime`,
`UserSysChannelScale`.

See also: [Physics Lab](../physics-lab.md#badges-and-render-states-2258)
(the Drift badge reads the same drift).
