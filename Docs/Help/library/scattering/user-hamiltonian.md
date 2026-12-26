---
id: library/scattering/user-hamiltonian
title: User Hamiltonian
aliases: [MathUserHamiltonianText, User Hamiltonian]
category: library/scattering
contexts: [type.UserHamiltonianBasins]
related: []
types: [UserHamiltonianBasins]
order: 9
---

# User Hamiltonian

## User Hamiltonian

Write a Hamiltonian H(q, p) and see where its motion goes. FF
derives Hamilton's equations from your formula (exact symbolic
derivatives): dq/dt = dH/dp, dp/dt = -dH/dq, and traces each
pixel's launch with the same integrator as the scattering families.

Variables: N = 1 to 4 degrees of freedom; coordinates x, y, z, w
and momenta px, py, pz, pw (the first N of each). H is written in
the equation language (as User Equations).
Very large formulas are refused with the reason in the status
bar: more than 1000 levels of nesting (group long sums in
parentheses, or name parts with let) or more than 20000 distinct
operations once repeated parts are merged. Repeated parts are
computed once per step, so naming them with let is free.

```text
Launch (each pixel is one launch):
  Axis A / Axis B   the variables across and up the view
  Fixed             others, as name=expression; ... set in order,
                    reading the pixel values and earlier ones, e.g.
                    x=0; px=-y. Unset variables are 0.
  Solve for         one variable found from H = h0 (Energy): the
                    first root searched from 0 upward (sign +1) or
                    downward (-1). No root: not a launch (dark).
For H = p^2/2 + V this is the usual 'speed from the energy'.
```

Exits (as User Potential): past the exit radius on the coordinates
the particle leaves through one of N angular sectors of (x, y);
'Exit if' (a formula in the variables and t, >= 0 = that gate)
catches crashes and custom exits; the time limit leaves the rest
undecided.

Constraint projection: every K steps (0 = off) the solved variable
is nudged so H returns to h0, the method the Mixmaster family uses
for its constraint. Useful when H must stay exactly on a value
(null rays, H = 0 constraints).

Colour by (#2262, View tab; batch key PhysicsColourBy) shows
something other than the fate: Time, ln(1 + time), and Steps, ln(1 +
integrator steps), go through the active palette; FinalAngle is one
variable read as an angle in radians, such as a pendulum's position,
one turn on the blue-amber Phase Wheel, drawn for trajectories with
no fate too. Angle variable (PhysicsAngleState) picks it, counted
from 0: the positions, then the momenta. Channel scale
(PhysicsChannelScale, animatable) sets how fast the palette cycles.
Hue = fate, brightness = this channel (PhysicsShadeFates) keeps each
fate's colour and draws the channel as brightness stripes on it.

Megno, Fli and Ftle under Colour by (#2149) show how fast launches next to
each other part: regular motion against chaos, each on its own fixed
scale ([Chaos indicators](../../guide/chaos-indicators.md)). They
follow the equations of H without the small correction that keeps H at
its value during the run.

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
  User Hamiltonian - Henon-Heiles Section   the default H: the same
                                            picture as the built-in
                                            Henon-Heiles Section view
  User Hamiltonian - Three Degrees of Freedom   FF's own z coupling
  User Hamiltonian - Copenhagen Canonical   rotating-frame canonical
                                            variables, FF's launch
Animation: User Hamiltonian: energy.

Batch: every setting is a --param UserHam* key, e.g.
  --param "UserHamSource=(px^2 + py^2)/2 + (x^2 + y^2)/2"
  --param "UserHamFixed=x=0" --param UserHamSolveFor=px
Sources: Henon & Heiles 1964 (the default H); see
Docs/Resources-Bibliography.md.
```

### Relief 3D: time as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). Choose **Time** as the field: the ground is the time to the outcome. There
is no potential field for this family, so **Potential** says so and the usual height is used. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)

Each exit's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
