---
id: library/scattering/henon-heiles-basins
title: Henon-Heiles Basins
aliases: [MathHenonHeilesText, Henon-Heiles Basins]
category: library/scattering
contexts: [type.HenonHeilesBasins]
related: []
types: [HenonHeilesBasins]
order: 2
---

# Henon-Heiles Basins

## Henon-Heiles Basins

A particle sliding in a smooth, triangular well with three low
passes. The well is the Henon-Heiles potential

```text
    V(x, y) = (x^2 + y^2)/2 + x^2 y - y^3/3
```

from galactic dynamics (Henon & Heiles 1964). Its three saddle
points sit one unit from the centre, 120 degrees apart, all at
height 1/6. With more energy than that (the escape energy) a
particle can leave through any of the three passes.

Each pixel is one launch. The colour is the pass the particle
leaves by: up, lower left or lower right. The three basins wind
into each other at every scale, and every boundary point touches
all three basins at once: they are Wada basins, as Aguirre,
Vallejo & Sanjuan showed numerically in 2001.

### Views

```text
Plane (default): the pixel is the start position (x, y), y up.
The speed comes from the energy; the direction from 'Launch
direction':
  Tangential - perpendicular to the position, anticlockwise.
  Radial     - straight out from the centre.
  FixedAngle - the same direction everywhere ('Launch angle',
               degrees from +x).
Tangential and Radial keep the well's threefold symmetry.
Dark grey is the potential wall: no launch has that much energy
there.
```

Section: the pixel is (y, py) on the line x = 0, horizontal y,
vertical py, with px >= 0 from the energy. This is the launch
space of the 2001 paper.

### Settings

Energy: the main dial. Below 1/6 the passes are closed: nothing
launched inside the well escapes (it is undecided); only launches
already down a channel, past a saddle, roll away. Just above it, near 0.17-0.2, the passes are
narrow, particles wander for a long time and the basins break
into fine grain, with dark islands of regular orbits that never
leave. At higher energies the passes widen, most particles leave
quickly and the boundaries thin to ribbons.

Time limit: a particle still in the well then is undecided
(the theme's interior colour). Raise it near the escape energy.
Tolerance: integrator accuracy per step (smaller = slower, more
exact boundaries).

A particle has left once it is two units from the centre, past
the saddles, where the pass is a narrow wedge and the potential
falls away outward.

### Colouring

Exit (default): each pass its own colour (Okabe-Ito, colour-blind
safe), darker for particles that stayed longer. A Billiard theme
colours the passes directly (turning points as its bounce count).
EscapeTime: log of the time spent in the well, through the
palette. The long stays line the boundaries.
TurningPoints: how often the particle turned back (radial
velocity changed sign).
SaddleDistance: how close it came to a saddle point.
'Channel scale' sets the palette density of the last three.
Relief 3D uses the log escape time as height.

FinalAngle (#2262): the direction of the final position, one turn on
the blue-amber Phase Wheel, drawn for particles still inside too.
Hue = exit, brightness = this channel (batch key PhysicsShadeFates)
keeps each exit's colour and draws the channel as brightness stripes
on it.

Megno, Fli and Ftle under Colour by (#2149) show how fast launches next to
each other part: regular motion against chaos, each on its own fixed
scale ([Chaos indicators](../../guide/chaos-indicators.md)).

FtleMax and Lyapunov (#2234) do the same over every direction: the
fastest growth over the directions in the picture, and one exponent of
the Lyapunov spectrum (batch: HenonHeilesChannel, PhysicsLyapunovIndex). Both run
on the CPU. Chaos at the view centre, under the parameters, lists every
exponent of the launch in the middle of the view.

LagrangianForward, LagrangianBackward and LagrangianSum (#2263) show how much ground
the orbit covers after the launch, before it, or both, within a window of time.
Creases mark the borders between kinds of motion
([Path length](../../guide/lagrangian-descriptors.md); batch: HenonHeilesChannel,
PhysicsLagrangianWindow, PhysicsLagrangianNorm, PhysicsLagrangianPower).

Shade exits by escape time: on by default; off gives one flat colour
per exit, which allows Solid blocks: each 16 x 16 tile's ring is
traced and a tile whose ring has a single outcome is filled
(about 2.6x faster on the Exit Basins view, the same picture there;
an island of another exit smaller than a tile could be missed).

### GPU

With the GPU allowed (see below) the trajectories run on the GPU
(D3D11, else Vulkan; FF_GPU_ODE_BACKEND picks one) with
the same integrator, step for step, and the same colouring. Double
precision gives every pixel inside a basin the CPU's exit; a few
boundary pixels, where the motion is chaotic, can differ. Single
precision is much faster on GPUs with slow doubles (most consumer
cards) and moves more boundary pixels. Auto (FF_GPU_HENON_HEILES
unset) measures the first GPU frame against the CPU and keeps the
faster; set it to gpu or cpu to force one.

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

### Presets

Henon-Heiles - Exit Basins
Henon-Heiles - Poincare Section
Henon-Heiles - Near Escape Energy
Henon-Heiles - High Energy
Henon-Heiles - Escape Time
Henon-Heiles - Parallel Launch
Henon-Heiles - MEGNO Section
Henon-Heiles - Path Length Section

Bound animations:
Henon-Heiles: rising energy
Henon-Heiles: turning launch

### Cost and anti-aliasing

Every pixel integrates one trajectory (Dormand-Prince 5(4),
the same integrator as Black Hole Shadows). The default view
renders 640x360 in well under a second on a desktop CPU; near
the escape energy, with a long time limit, it is much slower.
With a High / Ultra / Extreme quality preset, 'Adaptive
anti-aliasing' re-traces only the boundary pixels.

### Batch

```text
Every setting is a --param key:
  --fractal HenonHeilesBasins --x 0 --y -0.25 --zoom 0.85
  --param HenonHeilesEnergy=0.25 --param HenonHeilesView=Section
Keys: HenonHeilesEnergy, HenonHeilesView, HenonHeilesLaunch,
HenonHeilesLaunchAngle, HenonHeilesChannel,
HenonHeilesChannelScale, HenonHeilesMaxTime, HenonHeilesTolerance.
Built-in presets render headless with --region "name".
```

### Relief 3D: the potential as terrain

In Relief 3D, set **Height from** to **Physical** (#2282). **Potential** makes the ground
V(x, y): a bowl with three passes, all at 1/6, and an exit channel behind each. In the Section view
it is V(0, y) + py^2/2. **Time** makes the ground the escape time. More: [Relief 3D guide, Physical height](../../../User/Relief3D-Guide.md#physical-height-2282).

### Sources and prior art

M. Henon & C. Heiles, 'The applicability of the third integral
of motion: some numerical experiments', Astronomical Journal 69,
73 (1964): the potential.
J. Aguirre, J. C. Vallejo & M. A. F. Sanjuan, 'Wada basins and
chaotic invariant sets in the Henon-Heiles system', Physical
Review E 64, 066208 (2001): the exit basins and their Wada
property.
Exit-basin pictures of this system are standard in the
chaotic-scattering literature; Fracturing Fog adds an
interactive and batch explorer, not the phenomenon.
Full entries: Docs/Resources-Bibliography.md.

## Sources

The works this page draws on are credited in the bibliography:

- [Frontier & theoretical fractal R&D](../../../Resources-Bibliography.md#frontier--theoretical-fractal-rd)
- [Michel Hénon, Carl Heiles](../../../Resources-Bibliography.md#henon-heiles-1964)

Each exit's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).

Much of the frame one flat colour? Params, *Solid blocks*, skips tracing the inside of it ([Solid blocks](../../guide/solid-blocks.md)).
