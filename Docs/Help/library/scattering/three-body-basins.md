---
id: library/scattering/three-body-basins
title: Three-Body Basins
aliases: [MathThreeBodyText, Three-Body Basins]
category: library/scattering
contexts: [type.ThreeBodyBasins]
related: []
types: [ThreeBodyBasins]
order: 3
---

# Three-Body Basins

## Three-Body Basins

Two heavy bodies (the primaries) circle each other; a third,
light enough not to disturb them, moves in their field. This is
the planar circular restricted three-body problem. Everything is
drawn in the frame that turns with the primaries, so they stand
still: the heavier one (mass 1 - mu) at x = -mu, the lighter one
(mass mu) at x = 1 - mu, one unit apart, the centre of mass at
the origin. With mu = 1/2 (two equal masses) it is the Copenhagen
problem.

In this frame the particle feels gravity, the centrifugal push
and the Coriolis force. They combine into the effective potential

```text
    Omega = (x^2 + y^2)/2 + (1 - mu)/r1 + mu/r2
```

and the Jacobi constant C = 2 Omega - v^2 stays fixed along every
path. A particle can only go where 2 Omega >= C: the boundary is
the zero-velocity curve, and the region beyond it (grey) is
forbidden. Omega has five equilibria, the Lagrange points: L1
between the primaries, L2 and L3 outside them on the axis, L4 and
L5 at the tips of the equilateral triangles.

### Fates view (default)

```text
Each pixel is a launch position. The speed comes from C, the
direction from 'Launch direction' (about the centre of mass):
Prograde (the way the primaries turn), Retrograde, Radial or
FixedAngle. The path is followed until the particle
  crashes into the heavier primary   (comes within the crash
                                      radius of it),
  crashes into the lighter primary,
  escapes                            (passes the escape radius),
or is still bounded at the time limit (the theme's interior
colour). Nagler called this the crash test and mapped these
fates for the Copenhagen problem (2004) and for any mass ratio
(2005). Where the fates meet, they mix at every scale.
```

The Jacobi constant is the main dial. Lower C means more energy.
For two equal masses: above C = 4 (the value at L1) each primary
has its own closed region; between 4 and about 3.457 (L2 / L3)
the neck between the primaries opens but nothing can get out;
below 3.457 the way out opens past L2 and L3; below 2.75 (L4 /
L5) nothing is forbidden.

### Lagrange basins view

Each pixel starts Newton-Raphson on grad Omega = 0 (the same
method as the Newton fractals, on a real 2D system) and is
coloured by which of L1-L5 it reaches. Zotos (2016) mapped these
basins, with an oblate, radiating primary added (Fracturing Fog
has neither term). Starts that do not converge within 'Newton
iterations' take the interior colour. This view is fast.

The Jacobi constant does nothing in this view: the Lagrange points
solve grad Omega = 0, which has no C in it, so neither the points
nor their basins move. The C bar on the System tab is greyed here
and the number box is disabled, with a tooltip saying why (#2281).

### Colouring

Each fate or Lagrange point gets its own Okabe-Ito colour
(colour-blind safe), darker for longer times / more iterations.
A Billiard theme colours them directly; in the Lagrange view a
Newton theme works as it does for the Newton fractal. Relief 3D
uses log time (Fates) or the iteration count (Lagrange).

Colour by (#2262, View tab; batch key PhysicsColourBy) shows
something other than the fate: Time, ln(1 + time), and Steps, ln(1 +
integrator steps), go through the active palette; FinalAngle is the
direction of the final position from the centre of mass, one turn on
the blue-amber Phase Wheel, drawn for trajectories with no fate too.
Channel scale (PhysicsChannelScale, animatable) sets how fast the
palette cycles. Hue = fate, brightness = this channel
(PhysicsShadeFates) keeps each fate's colour and draws the channel
as brightness stripes on it.

Megno, Fli and Ftle under Colour by (#2149) show how fast launches next to
each other part: regular motion against chaos, each on its own fixed
scale (Fates view only; [Chaos indicators](../../guide/chaos-indicators.md)).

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

### Settings

Mass ratio mu (0 < mu <= 0.5), Jacobi constant, launch direction
and angle, crash radius, escape radius, time limit (one turn of
the primaries is 2 pi), integrator tolerance (close passes need
it small), Newton iterations.

### Presets

Three-Body - Copenhagen Fates
Three-Body - Copenhagen Trapped Zone
Three-Body - Retrograde Launch
Three-Body - Unequal Masses
Three-Body - Lagrange Basins
Three-Body - Lagrange Basins, Unequal

Bound animations:
Three-body: falling Jacobi
Three-body: mass ratio sweep

### Cost and anti-aliasing

The Fates view integrates one path per pixel with the
Dormand-Prince integrator shared with Black Hole Shadows; paths
that pass close to a primary take small steps, so it is the
slowest view (seconds for a small frame). With a High / Ultra /
Extreme quality preset, 'Adaptive anti-aliasing' re-traces only
the boundary pixels.

With the GPU allowed (see below) the Fates view runs on the GPU
(D3D11, else Vulkan) with the same integrator, step for
step, and the same colouring; the Lagrange view stays on the CPU.
Double precision gives every pixel inside a basin the CPU's fate (a
few boundary pixels can differ, as the CPU's own do when its
tolerance moves by an ulp); Single precision, with its tolerance
floored at 2e-5, is several times faster than the CPU on most cards
and moves more boundary pixels. FF_GPU_ODE picks gpu / cpu / auto
(auto measures the first GPU frame and keeps the faster).

In the live view the GPU is used when GPU compute is on (Ctrl+G).
Exports, posters and --batch keep the earlier rule: the GPU only
with GPU render on (Lighting & FX), and never with --gpu off.

Live frames (#2197): while you drag, zoom, change a parameter or
play an animation, a family in double precision can trace in single
precision (fp32) on the GPU, then renders one more frame in double
once the view is still. Control Center > Performance > Physics live
precision: Auto (fp32 when faster than the CPU), fp32 always, or
Double (no fp32). The status bar shows [GPU fp32 live: card] on such a
frame. Export, video, posters and --batch always render final.

### Batch

```text
Every setting is a --param key:
  --fractal ThreeBodyBasins --x 0 --y 0 --zoom 1
  --param ThreeBodyJacobi=3.2 --param ThreeBodyMassRatio=0.1
  --param ThreeBodyView=LagrangeBasins
Keys: ThreeBodyView, ThreeBodyMassRatio, ThreeBodyJacobi,
ThreeBodyLaunch, ThreeBodyLaunchAngle, ThreeBodyCrashRadius,
ThreeBodyEscapeRadius, ThreeBodyMaxTime, ThreeBodyTolerance,
ThreeBodyNewtonIterations.
Built-in presets render headless with --region "name".
```

### More points: a Manev-type term

The Lagrange view always has five points. With an extra 1/r^2 term in each body's pull there can be 7, 9, 11 or 13:
see the 'User Equation - Manev Copenhagen' presets (#2284) and
[User Equation](../authoring/user-equation.md#real-2d-newton-basins-newton-φ). They run the same Newton solver on that
potential. The term is a model, not established physics.

### Relief 3D: the potential as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). **Potential** makes the
ground -Omega(x, y), the energy a body at rest needs to be there: L4 and L5 are the two hilltops,
L1, L2 and L3 are passes, the primaries are wells and the far field slopes away. The basins are
painted on it, so you can see which passes a trajectory went through. **Time** makes the ground
the time to the fate, or the Newton iterations in the Lagrange view. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

### Sources and prior art

J. Nagler, 'Crash test for the Copenhagen problem', Physical
Review E 69, 066218 (2004).
J. Nagler, 'Crash test for the restricted three-body problem',
Physical Review E 71, 026227 (2005).
E. E. Zotos, 'Fractal basins of attraction in the planar circular
restricted three-body problem with oblateness and radiation
pressure', Astrophysics and Space Science 361, 181 (2016).
Both views are well studied; Fracturing Fog adds an interactive
and batch explorer, not the phenomena.
Full entries: Docs/Resources-Bibliography.md.

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)

Each fate's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
