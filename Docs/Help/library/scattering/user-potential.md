---
id: library/scattering/user-potential
title: User Potential
aliases: [MathUserPotentialText, User Potential]
category: library/scattering
contexts: [type.UserPotentialBasins]
related: []
types: [UserPotentialBasins]
order: 8
---

# User Potential

## User Potential

Write a potential V(x, y) and see where particles leave it. Each
pixel is one launch at energy E; FF works out the forces
-dV/dx, -dV/dy from your formula (exact symbolic derivatives, not
finite differences) and traces the motion with the same integrator
as the Henon-Heiles family, until the particle leaves.

```text
V is written in the equation language (as User Equations): + - * /
^, sin cos tan exp log sqrt abs atan2 min max ..., let names, and
if / ?: conditions. It reads x and y. A formula that does not parse
turns the frame yellow and the status bar says why.
Very large formulas are refused with the reason in the status
bar: more than 1000 levels of nesting (group long sums in
parentheses, or name parts with let) or more than 20000 distinct
operations once repeated parts are merged. Repeated parts are
computed once per step, so naming them with let is free.

Launch (as Henon-Heiles):
  Plane    the pixel is the start (x, y); speed from E - V; direction
           Tangential (anticlockwise), Radial or a fixed angle.
  Section  the pixel is (y, vy) on the line x = 0, vx >= 0.
  Points where V > E are not reachable (dark).

Exits:
  Exit radius + sectors: past the radius the particle leaves through
  one of N equal angular sectors; sector 0 is centred on the offset
  angle and they count anticlockwise (N = 3 at 90 degrees is the
  Henon-Heiles numbering).
  Exit if: an optional formula in x, y, vx, vy, t. A value >= 0 stops
  the trace with that gate number; negative keeps going. Use it for
  crashes, e.g. sqrt((x - 0.5)^2 + y^2) < 0.01 ? 1 : -1.
  Time limit: still inside = undecided (interior colour).
```

Rotating frame adds the Coriolis force 2 (vy, -vx) (unit angular
velocity), so the restricted three-body problem is V = -Omega with
E = -C/2; see the Copenhagen preset.

Colours: one colour per gate (Okabe-Ito, or a billiard theme),
darker for late exits.

Colour by (#2262, View tab; batch key PhysicsColourBy) shows
something other than the fate: Time, ln(1 + time), and Steps, ln(1 +
integrator steps), go through the active palette; FinalAngle is the
direction of the final position, one turn on the blue-amber Phase
Wheel, drawn for trajectories with no fate too. Channel scale
(PhysicsChannelScale, animatable) sets how fast the palette cycles.
Hue = fate, brightness = this channel (PhysicsShadeFates) keeps each
fate's colour and draws the channel as brightness stripes on it.

Megno, Fli and Ftle under Colour by (#2149) show how fast launches next to
each other part: regular motion against chaos, each on its own fixed
scale ([Chaos indicators](../../guide/chaos-indicators.md)).

FtleMax and Lyapunov (#2234) do the same over every direction: the
fastest growth over the directions in the picture, and one exponent of
the Lyapunov spectrum (batch: PhysicsColourBy, PhysicsLyapunovIndex). Both run
on the CPU. Chaos at the view centre, under the parameters, lists every
exponent of the launch in the middle of the view.

LagrangianForward, LagrangianBackward and LagrangianSum (#2263) show how much ground
the orbit covers after the launch, before it, or both, within a window of time.
Creases mark the borders between kinds of motion
([Path length](../../guide/lagrangian-descriptors.md); batch: PhysicsColourBy,
PhysicsLagrangianWindow, PhysicsLagrangianNorm, PhysicsLagrangianPower).

```text
Presets:
  User Potential - Henon-Heiles        the default V: the same
                                       picture as the built-in family
  User Potential - Four Exits          FF's own four-fold well
  User Potential - Copenhagen Problem  rotating frame, three-body
Animation: User potential: energy (sweeps E).

Batch: every setting is a --param key, e.g.
  --param "UserPotentialSource=(x^2 + y^2)/2 - (x^4 + y^4)/4"
  --param UserPotentialSectors=4 --param UserPotentialEnergy=0.3
Sources: Henon & Heiles 1964 (the default V); see
Docs/Resources-Bibliography.md.
```

### Relief 3D: the potential as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). **Potential** makes the ground your
V(x, y), or V(0, y) + py^2/2 in the Section view. Its limits come from the values in view; switch
**Automatic limits** off to set them. **Time** makes the ground the escape time. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)

Each exit's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
